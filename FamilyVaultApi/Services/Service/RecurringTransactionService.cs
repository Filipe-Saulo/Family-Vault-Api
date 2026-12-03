using FamilyVaultApi.Common;
using FamilyVaultApi.Exceptions;
using FamilyVaultApi.Models.Dto.Requests.RecurringTransaction;
using FamilyVaultApi.Models.Dto.Responses.RecurringTransactionResponse;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Resources;
using FamilyVaultApi.Services.IService;
using System.Security;
using System.Security.Claims;

namespace FamilyVaultApi.Services.Service
{
    public class RecurringTransactionService : IRecurringTransactionService
    {
        private readonly IRecurringTransactionRepository _repository;
        private readonly ICategoryRepository _categoryRepository;
        private readonly ITransactionTypeRepository _transactionTypeRepository;
        private readonly TimeProvider _timeProvider;
        private readonly RecurringTransactionProcessor _processor;

        public RecurringTransactionService(IRecurringTransactionRepository repository, ICategoryRepository categoryRepository,
            ITransactionTypeRepository transactionTypeRepository, TimeProvider timeProvider, RecurringTransactionProcessor processor)
        {
            _processor = processor;
            _repository = repository;
            _categoryRepository = categoryRepository;
            _transactionTypeRepository = transactionTypeRepository;
            _timeProvider = timeProvider;
        }

        public async Task<RecurringTransactionResponseDto> CreateAsync(CreateRecurringTransactionDto dto, ClaimsPrincipal userClaims)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            var isAdmin = userClaims.IsInRole("Administrator");

            if (!isAdmin)
            {
                dto.UserId = userClaims.FindFirst("uid")?.Value;
            }
            else if (string.IsNullOrEmpty(dto.UserId))
            {
                throw new BadRequestException(Messages.ProvideTransactionUserId);
            }
            else if (!await _repository.UserExistsAsync(dto.UserId))
            {
                throw new NotFoundException(Messages.EntityUser, dto.UserId);
            }

            EnsureScheduleIsValid(dto.DayRule, dto.DayValue, dto.StartDate, dto.EndDate);
            EnsureStartDateNotTooOld(dto.StartDate);
            await EnsureCategoryAllowsTransactionTypeAsync(dto.CategoryId, dto.TransactionTypeId);
            await EnsureCategoryAvailableToUserAsync(dto.CategoryId, dto.UserId);

            // Toda recorrência nasce na moeda atual do dono, venha ou não moeda no corpo
            var currency = await _repository.GetUserCurrencyAsync(dto.UserId!);
            if (!Currencies.HasValidDecimals(dto.Amount, currency))
                throw new BadRequestException(Messages.AmountDecimalsForCurrency(currency, Currencies.Decimals(currency)));

            // Início no passado (até 12 meses) gera os meses desde o início: o processador recupera os atrasados
            var next = RecurringDateCalculator.NextOccurrence(dto.DayRule, dto.DayValue, dto.StartDate, dto.EndDate);

            var created = await _repository.AddAsync(dto, currency, next.HasValue ? RecurringStatus.Active : RecurringStatus.Ended, next);
            return await GenerateDueNowAsync(created, next);
        }

        public async Task<PagedResult<RecurringTransactionResponseDto>> GetAllAsync(RecurringTransactionQueryRequestDto query, ClaimsPrincipal userClaims)
        {
            query ??= new RecurringTransactionQueryRequestDto();

            if (query.PageNumber <= 0) query.PageNumber = 1;
            if (query.PageSize <= 0) query.PageSize = 20;
            else if (query.PageSize > 100) query.PageSize = 100;

            // A conta demo é Administrator, mas só enxerga os usuários da demo
            query.DemoOnly = userClaims.IsDemo();

            var isAdmin = userClaims.IsInRole("Administrator");
            var hasManagePermission = userClaims.HasClaim(AppClaimTypes.Permission, nameof(PermissionCode.ManageTransactions));

            if (!isAdmin && !hasManagePermission)
            {
                var callerId = userClaims.FindFirst("uid")?.Value;
                if (string.IsNullOrEmpty(callerId))
                    throw new SecurityException(Messages.NoPermissionListRecurringTransactions);

                query.UserId = callerId;
            }

            return await _repository.GetAllAsync(query);
        }

        public async Task<RecurringTransactionResponseDto> GetByIdAsync(int id, ClaimsPrincipal userClaims)
        {
            await EnsureCanAccessAsync(id, userClaims);
            return await _repository.GetByIdAsync(id);
        }

        public async Task<RecurringTransactionResponseDto> UpdateAsync(int id, UpdateRecurringTransactionDto dto, ClaimsPrincipal userClaims)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            var owner = await EnsureCanAccessAsync(id, userClaims);

            EnsureScheduleIsValid(dto.DayRule, dto.DayValue, dto.StartDate, dto.EndDate);
            await EnsureCategoryAllowsTransactionTypeAsync(dto.CategoryId, dto.TransactionTypeId);
            await EnsureCategoryAvailableToUserAsync(dto.CategoryId, owner.UserId);

            var current = await _repository.GetScheduleAsync(id);
            if (current == null)
                throw new NotFoundException(Messages.EntityRecurringTransaction, id);

            // O limite de 12 meses só vale quando o início muda
            var startChanged = current.StartDate != dto.StartDate;
            if (startChanged)
                EnsureStartDateNotTooOld(dto.StartDate);

            var status = current.Status;
            var next = current.NextOccurrenceDate;

            // Ativa ou encerrada recalcula se a agenda mudou (a encerrada volta a Active quando o novo fim deixa data livre);
            // a pausada espera o resume. O mês que já tem ocorrência não é gerado de novo
            var scheduleChanged = current.DayRule != dto.DayRule || current.DayValue != dto.DayValue
                || current.StartDate != dto.StartDate || current.EndDate != dto.EndDate;
            if (current.Status != RecurringStatus.Paused && scheduleChanged)
            {
                next = await NextFreeOccurrenceAsync(id, dto.DayRule, dto.DayValue, dto.StartDate, dto.EndDate, startChanged);
                status = next.HasValue ? RecurringStatus.Active : RecurringStatus.Ended;
            }

            var updated = await _repository.UpdateAsync(id, dto, status, next);
            return await GenerateDueNowAsync(updated, next);
        }

        // Atualização de valor a partir de effectiveDate: depois do início divide a recorrente, até o início corrige a própria
        public async Task<ReplaceRecurringTransactionResponseDto> ReplaceAsync(int id, ReplaceRecurringTransactionDto dto, ClaimsPrincipal userClaims)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            var owner = await EnsureCanAccessAsync(id, userClaims);

            var current = await _repository.GetScheduleAsync(id);
            if (current == null)
                throw new NotFoundException(Messages.EntityRecurringTransaction, id);

            if (current.Status != RecurringStatus.Active)
                throw new ConflictException(Messages.RecurringNotActive);
            if (current.EndDate.HasValue && dto.EffectiveDate > current.EndDate.Value)
                throw new BadRequestException(Messages.RecurringEffectiveDateAfterEnd);

            var divide = dto.EffectiveDate > current.StartDate;
            if (divide)
                EnsureStartDateNotTooOld(dto.EffectiveDate);

            // O que não vier é copiado da antiga
            var rule = dto.DayRule ?? current.DayRule;
            var dayValue = dto.DayValue ?? current.DayValue;
            var endDate = dto.EndDate ?? current.EndDate;
            EnsureScheduleIsValid(rule, dayValue, divide ? dto.EffectiveDate : current.StartDate, endDate);

            var currency = await _repository.GetUserCurrencyAsync(owner.UserId);
            if (!Currencies.HasValidDecimals(dto.Amount, currency))
                throw new BadRequestException(Messages.AmountDecimalsForCurrency(currency, Currencies.Decimals(currency)));

            var plan = new RecurringReplacePlan
            {
                Divide = divide,
                EffectiveDate = dto.EffectiveDate,
                Amount = dto.Amount,
                Currency = currency,
                Description = string.IsNullOrWhiteSpace(dto.Description) ? current.Description : dto.Description.Trim(),
                DayRule = rule,
                DayValue = dayValue,
                EndDate = endDate
            };

            // Ao dividir, o estado da antiga é decidido no repository, com a linha travada
            if (!divide)
            {
                // Corrige a própria como o PUT: recalcula a próxima só se a agenda mudou, sem mexer no início
                plan.Status = current.Status;
                plan.NextOccurrenceDate = current.NextOccurrenceDate;
                if (current.DayRule != rule || current.DayValue != dayValue || current.EndDate != endDate)
                {
                    plan.NextOccurrenceDate = await NextFreeOccurrenceAsync(id, rule, dayValue, current.StartDate, endDate);
                    plan.Status = plan.NextOccurrenceDate.HasValue ? RecurringStatus.Active : RecurringStatus.Ended;
                }
            }

            var result = await _repository.ReplaceAsync(id, plan);

            // Meses devidos saem na hora, como no POST
            var currentDto = await GenerateDueNowAsync(result.Current, result.Current.NextOccurrenceDate);
            var endedDto = result.Ended == null ? null : await GenerateDueNowAsync(result.Ended, result.Ended.NextOccurrenceDate);

            return new ReplaceRecurringTransactionResponseDto { Ended = endedDto, Current = currentDto, CorrectedCount = result.CorrectedCount };
        }

        // Meses já vencidos (início no passado) saem na hora, e a resposta traz a próxima data depois deles
        private async Task<RecurringTransactionResponseDto> GenerateDueNowAsync(RecurringTransactionResponseDto saved, DateOnly? next)
        {
            if (!next.HasValue || next.Value > RecurringDateCalculator.Today(_timeProvider))
                return saved;

            // Relida sempre: mesmo sem gerar, o processador pode ter avançado a data, encerrado ou pausado
            await _processor.ProcessNowAsync(saved.RecurringTransactionId);
            return await _repository.GetByIdAsync(saved.RecurringTransactionId);
        }

        public async Task<RecurringTransactionResponseDto> PauseAsync(int id, ClaimsPrincipal userClaims)
        {
            await EnsureCanAccessAsync(id, userClaims);

            var current = await _repository.GetScheduleAsync(id);
            if (current == null)
                throw new NotFoundException(Messages.EntityRecurringTransaction, id);

            if (current.Status == RecurringStatus.Ended)
                throw new ConflictException(Messages.RecurringEnded);
            if (current.Status == RecurringStatus.Paused)
                throw new ConflictException(Messages.RecurringAlreadyPaused);

            return await _repository.SetStateAsync(id, RecurringStatus.Paused, null);
        }

        public async Task<RecurringTransactionResponseDto> ResumeAsync(int id, ClaimsPrincipal userClaims)
        {
            await EnsureCanAccessAsync(id, userClaims);

            var current = await _repository.GetScheduleAsync(id);
            if (current == null)
                throw new NotFoundException(Messages.EntityRecurringTransaction, id);

            if (current.Status == RecurringStatus.Ended)
                throw new ConflictException(Messages.RecurringEnded);
            if (current.Status == RecurringStatus.Active)
                throw new ConflictException(Messages.RecurringAlreadyActive);

            // Os meses pausados não são gerados: a próxima data é a de hoje em diante
            var next = await NextFreeOccurrenceAsync(id, current.DayRule, current.DayValue, current.StartDate, current.EndDate);

            return await _repository.SetStateAsync(id, next.HasValue ? RecurringStatus.Active : RecurringStatus.Ended, next);
        }

        public async Task DeleteAsync(int id, ClaimsPrincipal userClaims)
        {
            await EnsureCanAccessAsync(id, userClaims);
            await _repository.DeleteAsync(id);
        }

        // Hoje (São Paulo) ou o início, o que vier depois
        private DateOnly FirstCandidate(DateOnly startDate)
        {
            var today = RecurringDateCalculator.Today(_timeProvider);
            return startDate > today ? startDate : today;
        }

        // fromStart: parte do início (gera os meses desde ele); senão, de hoje em diante
        private async Task<DateOnly?> NextFreeOccurrenceAsync(int id, DayRule rule, int dayValue, DateOnly startDate, DateOnly? endDate, bool fromStart = false)
        {
            var taken = await _repository.GetOccurrencePeriodsAsync(id);
            return RecurringDateCalculator.NextOccurrence(rule, dayValue, fromStart ? startDate : FirstCandidate(startDate), endDate, taken.Contains);
        }

        private void EnsureStartDateNotTooOld(DateOnly startDate)
        {
            if (startDate < RecurringDateCalculator.Today(_timeProvider).AddMonths(-12))
                throw new BadRequestException(Messages.RecurringStartDateTooOld);
        }

        private static void EnsureScheduleIsValid(DayRule rule, int dayValue, DateOnly startDate, DateOnly? endDate)
        {
            if (!Enum.IsDefined(rule))
                throw new BadRequestException(Messages.RecurringDayRuleInvalid);

            if (!RecurringDateCalculator.IsValidDayValue(rule, dayValue))
                throw new BadRequestException(Messages.RecurringDayValueInvalid);

            if (endDate.HasValue && endDate.Value < startDate)
                throw new BadRequestException(Messages.RecurringEndDateBeforeStartDate);
        }

        // Administrator e ManageTransactions mexem em qualquer uma; o User, só nas próprias (outro dono: 403).
        // A conta demo só enxerga as recorrências dos usuários da demo.
        private async Task<RecurringOwnerInfo> EnsureCanAccessAsync(int id, ClaimsPrincipal userClaims)
        {
            var owner = await _repository.GetOwnerAsync(id);
            if (owner == null || (userClaims.IsDemo() && !owner.IsDemo))
                throw new NotFoundException(Messages.EntityRecurringTransaction, id);

            var isAdmin = userClaims.IsInRole("Administrator");
            var hasManagePermission = userClaims.HasClaim(AppClaimTypes.Permission, nameof(PermissionCode.ManageTransactions));

            if (isAdmin || hasManagePermission)
                return owner;

            var callerId = userClaims.FindFirst("uid")?.Value;
            if (callerId != owner.UserId)
                throw new SecurityException(Messages.NoPermissionEditRecurringTransaction);

            return owner;
        }

        // A categoria tem de ser global ou do usuário dono da recorrência
        private async Task EnsureCategoryAvailableToUserAsync(int categoryId, string? ownerUserId)
        {
            if (string.IsNullOrEmpty(ownerUserId) || !await _categoryRepository.IsAvailableToUserAsync(categoryId, ownerUserId))
                throw new BadRequestException(Messages.CategoryNotAvailable);
        }

        private async Task EnsureCategoryAllowsTransactionTypeAsync(int categoryId, int transactionTypeId)
        {
            var purpose = await _categoryRepository.GetPurposeCodeAsync(categoryId);
            if (purpose == null)
                throw new NotFoundException(Messages.EntityCategory, categoryId);

            var type = await _transactionTypeRepository.GetCodeAsync(transactionTypeId);
            if (type == null)
                throw new NotFoundException(Messages.EntityTransactionType, transactionTypeId);

            if (purpose.Value.ToString() != type.Value.ToString())
                throw new BadRequestException(Messages.TransactionTypePurposeMismatch);
        }
    }
}
