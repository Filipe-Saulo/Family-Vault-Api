using FamilyVaultApi.Common;
using FamilyVaultApi.Exceptions;
using FamilyVaultApi.Models.Dto.Requests.Assistant;
using FamilyVaultApi.Models.Dto.Responses.Assistant;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Resources;
using FamilyVaultApi.Services.IService;
using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;

namespace FamilyVaultApi.Services.Service
{
    // Cadastro por voz, só a interpretação: a IA propõe, este service valida o que ela devolveu e nada é gravado
    // além da linha que conta o limite diário. Log sem o texto e sem valores.
    public class AssistantService : IAssistantService
    {
        public const int DailyLimit = 30;
        public const int MaxItems = 10;
        private const int MaxUnrecognizedLength = 500;

        private readonly IAssistantRepository _repository;
        private readonly IExchangeRateService _exchangeRateService;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<AssistantService> _logger;
        private readonly IAssistantInterpreter? _interpreter;

        // O intérprete só existe com Ai:ApiKey; sem ele a rota responde 503 e a API sobe normalmente
        public AssistantService(IAssistantRepository repository, IExchangeRateService exchangeRateService, TimeProvider timeProvider,
            ILogger<AssistantService> logger, IAssistantInterpreter? interpreter = null)
        {
            _repository = repository;
            _exchangeRateService = exchangeRateService;
            _timeProvider = timeProvider;
            _logger = logger;
            _interpreter = interpreter;
        }

        public async Task<AssistantInterpretResponseDto> InterpretAsync(AssistantInterpretRequestDto dto, ClaimsPrincipal userClaims, CancellationToken cancellationToken)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            var userId = userClaims.FindFirst("uid")?.Value;
            if (string.IsNullOrEmpty(userId))
                throw new UnauthorizedAccessException();

            var text = dto.Text.Trim();
            if (text.Length == 0)
                throw new BadRequestException(Messages.AssistantTextRequired);
            if (text.Length > 500)
                throw new BadRequestException(Messages.AssistantTextMax500);

            // Sem IA configurada não consome o limite
            if (_interpreter == null)
                throw new ServiceUnavailableException(Messages.AssistantUnavailable);

            // O limite é contado antes de chamar a IA: passou do teto, 429 sem custo e sem linha nova
            var today = RecurringDateCalculator.Today(_timeProvider);
            var dayStart = RecurringDateCalculator.StartOfDayUtc(today);
            var dayEnd = RecurringDateCalculator.StartOfDayUtc(today.AddDays(1));
            var used = await _repository.CountAsync(userId, dayStart, dayEnd);
            if (used >= DailyLimit)
                throw new TooManyRequestsException(Messages.AssistantDailyLimit(DailyLimit));

            // Grava e reconta: falas simultâneas passam juntas pela contagem acima, e só a reconta fecha o teto.
            // Quem passou tira a própria linha (só a chamada aceita fica gravada)
            var requestId = await _repository.AddAsync(userId, _timeProvider.GetUtcNow().UtcDateTime);
            if (await _repository.CountAsync(userId, dayStart, dayEnd) > DailyLimit)
            {
                await _repository.RemoveAsync(requestId);
                throw new TooManyRequestsException(Messages.AssistantDailyLimit(DailyLimit));
            }

            var currency = await _repository.GetUserCurrencyAsync(userId);
            var categories = await _repository.GetCategoriesAsync(userId);
            var input = new AssistantInterpretationInput
            {
                Text = text,
                Categories = categories,
                Today = today,
                Currency = currency,
                Language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "pt-BR"
            };

            var stopwatch = Stopwatch.StartNew();
            AssistantInterpretation interpretation;
            try
            {
                interpretation = await _interpreter.InterpretAsync(input, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Só o tipo: a mensagem de um erro da IA pode trazer parte do texto
                _logger.LogWarning("Interpretação por voz falhou para o usuário {UserId} após {ElapsedMs} ms ({ErrorType}).",
                    userId, stopwatch.ElapsedMilliseconds, ex.GetType().Name);
                throw new ServiceUnavailableException(Messages.AssistantUnavailable);
            }

            var response = await ValidateAsync(interpretation, input, userId, cancellationToken);
            if (response.Items.Count == 0 && response.Unrecognized == null)
                response.Unrecognized = Truncate(text);

            _logger.LogInformation("Interpretação por voz do usuário {UserId}: {ItemCount} item(ns) em {ElapsedMs} ms.",
                userId, response.Items.Count, stopwatch.ElapsedMilliseconds);

            return response;
        }

        private async Task<AssistantInterpretResponseDto> ValidateAsync(AssistantInterpretation interpretation, AssistantInterpretationInput input, string userId, CancellationToken cancellationToken)
        {
            var response = new AssistantInterpretResponseDto();
            var unrecognized = new List<string>();
            if (!string.IsNullOrWhiteSpace(interpretation.Unrecognized))
                unrecognized.Add(interpretation.Unrecognized.Trim());

            var rates = new Dictionary<string, ExchangeRateResult?>();

            foreach (var proposal in interpretation.Items.Take(MaxItems))
            {
                var item = await BuildItemAsync(proposal, input, rates, cancellationToken);
                if (item != null)
                    response.Items.Add(item);
                else if (!string.IsNullOrWhiteSpace(proposal.Description))
                    unrecognized.Add(proposal.Description.Trim());
            }

            await MatchExistingRecurringsAsync(response.Items, userId);

            // O excedente não some calado: as descrições vão para unrecognized
            foreach (var extra in interpretation.Items.Skip(MaxItems))
                if (!string.IsNullOrWhiteSpace(extra.Description))
                    unrecognized.Add(extra.Description.Trim());

            response.Unrecognized = unrecognized.Count == 0 ? null : Truncate(string.Join("; ", unrecognized));
            return response;
        }

        // Uma consulta por fala: a recorrente Active do usuário com o mesmo tipo e categoria (a de início mais recente);
        // item com categoria nova nunca aponta
        private async Task MatchExistingRecurringsAsync(List<AssistantItemResponseDto> items, string userId)
        {
            var candidates = items.Where(i => i.Kind == AssistantItemKind.Recurring && i.CategoryId.HasValue).ToList();
            if (candidates.Count == 0)
                return;

            var recurrings = await _repository.GetActiveRecurringsAsync(userId) ?? [];
            foreach (var item in candidates)
            {
                var match = recurrings
                    .Where(r => r.TransactionTypeId == item.TransactionTypeCode && r.CategoryId == item.CategoryId)
                    .OrderByDescending(r => r.StartDate)
                    .ThenByDescending(r => r.RecurringTransactionId)
                    .FirstOrDefault();
                if (match == null)
                    continue;

                item.ExistingRecurring = new AssistantExistingRecurringDto
                {
                    RecurringTransactionId = match.RecurringTransactionId,
                    Description = match.Description,
                    Amount = match.Amount,
                    Currency = match.Currency,
                    DayRule = match.DayRule,
                    DayValue = match.DayValue,
                    StartDate = match.StartDate,
                    EndDate = match.EndDate,
                    NextOccurrenceDate = match.NextOccurrenceDate
                };
            }
        }

        // Nulo = o item não vira lançamento e vai para unrecognized
        private async Task<AssistantItemResponseDto?> BuildItemAsync(AssistantProposal proposal, AssistantInterpretationInput input,
            Dictionary<string, ExchangeRateResult?> rates, CancellationToken cancellationToken)
        {
            if (proposal.TransactionTypeCode is not (1 or 2))
                return null;
            if (proposal.Amount is not > 0)
                return null;

            var kind = string.Equals(proposal.Kind, nameof(AssistantItemKind.Recurring), StringComparison.OrdinalIgnoreCase)
                ? AssistantItemKind.Recurring
                : AssistantItemKind.Transaction;

            var item = new AssistantItemResponseDto { Kind = kind, TransactionTypeCode = proposal.TransactionTypeCode };

            if (kind == AssistantItemKind.Recurring)
            {
                if (!Enum.TryParse<DayRule>(proposal.DayRule, true, out var rule) || !Enum.IsDefined(rule)
                    || proposal.DayValue is not int dayValue || !RecurringDateCalculator.IsValidDayValue(rule, dayValue))
                    return null;

                item.DayRule = rule;
                item.DayValue = dayValue;
                // Sem início na fala fica null; início além de 12 meses atrás é descartado
                var start = ParseDate(proposal.StartDate);
                item.StartDate = start.HasValue && start.Value >= input.Today.AddMonths(-12) ? start : null;
                var end = ParseDate(proposal.EndDate);
                item.EndDate = end.HasValue && (!item.StartDate.HasValue || end.Value >= item.StartDate.Value) ? end : null;
            }
            else
            {
                item.Date = ParseDate(proposal.Date) ?? input.Today;
            }

            if (!await ApplyAmountAsync(item, proposal, input, rates, cancellationToken))
                return null;

            var purpose = proposal.TransactionTypeCode == (int)TransactionTypeCode.Expense ? "expense" : "income";
            var category = proposal.CategoryId is int id
                ? input.Categories.FirstOrDefault(c => c.Id == id && c.Purpose == purpose)
                : null;
            item.CategoryId = category?.Id;

            var newName = category == null ? proposal.NewCategoryName?.Trim() : null;
            item.NewCategoryName = string.IsNullOrEmpty(newName) ? null : Truncate(newName, 255);

            var description = proposal.Description?.Trim();
            if (string.IsNullOrEmpty(description))
                description = category?.Name ?? item.NewCategoryName ?? string.Empty;
            item.Description = Truncate(description, 500);

            return item;
        }

        // O valor falado vem na moeda citada (ou na do usuário); outra moeda é convertida pela cotação de hoje
        private async Task<bool> ApplyAmountAsync(AssistantItemResponseDto item, AssistantProposal proposal, AssistantInterpretationInput input,
            Dictionary<string, ExchangeRateResult?> rates, CancellationToken cancellationToken)
        {
            var spoken = proposal.Amount!.Value;

            if (string.IsNullOrWhiteSpace(proposal.Currency) || string.Equals(proposal.Currency.Trim(), input.Currency, StringComparison.OrdinalIgnoreCase))
            {
                item.Amount = Currencies.Round(spoken, input.Currency);
                return item.Amount > 0;
            }

            // Moeda que o app não aceita: não há como converter
            if (!Currencies.TryNormalize(proposal.Currency, out var from))
                return false;

            if (!rates.TryGetValue(from, out var rate))
                rates[from] = rate = await _exchangeRateService.GetRateAsync(from, input.Currency, input.Today.ToDateTime(TimeOnly.MinValue), cancellationToken);
            if (rate == null)
                return false;

            item.OriginalAmount = Currencies.Round(spoken, from);
            item.OriginalCurrency = from;
            item.Amount = Currencies.Round(spoken * rate.Rate, input.Currency);
            return item.OriginalAmount > 0 && item.Amount > 0;
        }

        private static DateOnly? ParseDate(string? value) =>
            DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

        private static string Truncate(string value, int max = MaxUnrecognizedLength) =>
            value.Length <= max ? value : value[..max];
    }
}
