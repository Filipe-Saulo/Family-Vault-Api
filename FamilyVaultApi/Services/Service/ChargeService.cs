using FamilyVaultApi.Common;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Exceptions;
using FamilyVaultApi.Models.Dto;
using FamilyVaultApi.Models.Dto.Requests.Charge;
using FamilyVaultApi.Models.Dto.Requests.Transaction;
using FamilyVaultApi.Models.Dto.Responses.Charge;
using FamilyVaultApi.Models.Dto.Responses.TransactionResponse;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Services.IService;
using FamilyVaultApi.Resources;
using Microsoft.Extensions.Options;
using System.Security;
using System.Security.Claims;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FamilyVaultApi.Services.Service
{
    public class ChargeService : IChargeService
    {
        private readonly IChargeRepository _repository;
        private readonly IGmailRepository _gmailRepository;
        private readonly ITransactionService _transactionService;
        private readonly IExchangeRateService _exchangeRateService;
        private readonly ChargeProcessingOptions _options;
        private readonly TimeProvider _timeProvider;
        // Nulos sem o Gmail configurado: documento do Gmail não recebe senha e nenhuma senha é lembrada
        private readonly GmailDocumentFetcher? _gmailFetcher;
        private readonly GmailTokenProtector? _protector;

        public ChargeService(IChargeRepository repository, IGmailRepository gmailRepository, ITransactionService transactionService, IExchangeRateService exchangeRateService, IOptions<ChargeProcessingOptions> options, TimeProvider timeProvider,
            GmailDocumentFetcher? gmailFetcher = null, GmailTokenProtector? protector = null)
        {
            _repository = repository;
            _gmailRepository = gmailRepository;
            _transactionService = transactionService;
            _exchangeRateService = exchangeRateService;
            _options = options.Value;
            _timeProvider = timeProvider;
            _gmailFetcher = gmailFetcher;
            _protector = protector;
        }

        public async Task<ChargeUploadResponseDto> UploadAsync(byte[] content, ClaimsPrincipal userClaims)
        {
            var userId = GetCallerId(userClaims);

            if (content == null || content.Length == 0)
                throw new BadRequestException(Messages.SendAFile);

            if (content.Length > _options.MaxUploadBytes)
                throw new BadRequestException(Messages.FileTooLarge(_options.MaxUploadBytes / (1024 * 1024)));

            // O tipo vem dos bytes iniciais, não do header enviado pelo cliente
            var contentType = DetectContentType(content)
                ?? throw new BadRequestException(Messages.UnsupportedFileType);

            var externalId = "upload:" + Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

            var existing = await _repository.FindDocumentByExternalIdAsync(userId, externalId);
            if (existing != null)
            {
                // Mesmo arquivo de um documento que falhou: tenta de novo em vez de devolver a falha
                if (existing.Status == InboundDocumentStatus.Failed)
                    await _repository.TryRequeueFailedDocumentAsync(existing.InboundDocumentId, content, contentType);

                return new ChargeUploadResponseDto { DocumentId = existing.InboundDocumentId };
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var dayStart = new DateTime(now.Year, now.Month, now.Day, 0, 0, 0, DateTimeKind.Utc);

            if (await _repository.CountDocumentsCreatedSinceAsync(userId, dayStart) >= _options.DailyLimits.PerUser)
                throw new TooManyRequestsException(Messages.DailyDocumentLimitReached);

            var document = await _repository.AddDocumentAsync(new InboundDocument
            {
                UserId = userId,
                Source = InboundDocumentSource.Upload,
                ExternalId = externalId,
                ReceivedAt = now,
                Status = InboundDocumentStatus.Pending,
                TemporaryContent = content,
                ContentType = contentType,
                CreatedAt = now
            });

            return new ChargeUploadResponseDto { DocumentId = document.InboundDocumentId };
        }

        public async Task<PagedResult<ChargeResponseDto>> GetAllAsync(ChargeQueryRequestDto query, ClaimsPrincipal userClaims)
        {
            var userId = GetCallerId(userClaims);

            query ??= new ChargeQueryRequestDto();
            NormalizePaging(query);

            var page = await _repository.GetAllAsync(userId, query);
            await FillConvertedAmountsAsync(page.Items, userId);
            return page;
        }

        public async Task<ChargeResponseDto> GetByIdAsync(int id, ClaimsPrincipal userClaims)
        {
            await EnsureOwnerAsync(id, userClaims);

            var charge = await _repository.GetResponseByIdAsync(id)
                ?? throw new NotFoundException(Messages.EntityCharge, id);

            await FillConvertedAmountsAsync(new[] { charge }, GetCallerId(userClaims));
            return charge;
        }

        // Conta em moeda diferente da do usuário: valor convertido pela cotação do vencimento (a mais recente se futuro ou sem vencimento)
        private async Task FillConvertedAmountsAsync(IEnumerable<ChargeResponseDto> charges, string userId)
        {
            var list = charges?.ToList();
            if (list == null || list.Count == 0)
                return;

            var userCurrency = await _repository.GetUserCurrencyAsync(userId) ?? Currencies.Default;
            var today = _timeProvider.GetUtcNow().UtcDateTime.Date;
            var rates = new Dictionary<(string Currency, DateTime Date), ExchangeRateResult?>();

            foreach (var charge in list.Where(c => c.Currency != userCurrency))
            {
                charge.UserCurrency = userCurrency;
                if (charge.Amount is not decimal amount)
                    continue;

                var date = charge.DueDate?.Date ?? today;
                if (!rates.TryGetValue((charge.Currency, date), out var rate))
                    rates[(charge.Currency, date)] = rate = await _exchangeRateService.GetRateAsync(charge.Currency, userCurrency, date, CancellationToken.None);

                if (rate != null)
                    charge.ConvertedAmount = Currencies.Round(amount * rate.Rate, userCurrency);
            }
        }

        public async Task<PagedResult<ChargeFailureResponseDto>> GetFailuresAsync(PagedFilterDto query, ClaimsPrincipal userClaims)
        {
            var userId = GetCallerId(userClaims);

            query ??= new PagedFilterDto();
            NormalizePaging(query);

            return await _repository.GetFailuresAsync(userId, query, _options.PasswordRequired.MaxAttempts);
        }

        // Estado do documento enviado: em andamento, virou conta, não era conta, repetido, falhou ou espera a senha
        public async Task<ChargeDocumentStatusResponseDto> GetDocumentStatusAsync(int documentId, ClaimsPrincipal userClaims)
        {
            var callerId = GetCallerId(userClaims);

            var document = await _repository.GetDocumentAsync(documentId)
                ?? throw new NotFoundException(Messages.EntityDocument, documentId);

            if (document.UserId != callerId)
                throw new SecurityException(Messages.NoPermissionDocument);

            var dto = new ChargeDocumentStatusResponseDto
            {
                DocumentId = document.InboundDocumentId,
                Source = document.Source.ToString(),
                Sender = document.Sender,
                ReceivedAt = document.ReceivedAt
            };

            switch (document.Status)
            {
                case InboundDocumentStatus.Failed:
                    dto.State = "Failed";
                    dto.FailureReason = FailureReasons.Localize(document.FailureReason);
                    break;
                case InboundDocumentStatus.PasswordRequired:
                    dto.State = "PasswordRequired";
                    dto.FailureReason = FailureReasons.Localize(document.FailureReason);
                    dto.PasswordAttemptsRemaining = Math.Max(0, _options.PasswordRequired.MaxAttempts - document.PasswordAttempts);
                    break;
                case InboundDocumentStatus.Done:
                    var charge = await _repository.GetChargeOfDocumentAsync(documentId);
                    if (charge != null)
                    {
                        dto.State = "Charge";
                        dto.ChargeId = charge.Value.ChargeId;
                        dto.ChargeStatus = charge.Value.Status.ToString();
                    }
                    else
                    {
                        // Sem motivo gravado (documento antigo) conta como não sendo uma conta
                        dto.State = document.CompletionReason == InboundDocumentCompletionReason.DuplicateBarcode ? "Duplicate" : "NotACharge";
                    }
                    break;
                default:
                    dto.State = "Processing";
                    break;
            }

            return dto;
        }

        public async Task<TransactionResponseDto> ConfirmAsync(int id, ConfirmChargeDto dto, ClaimsPrincipal userClaims)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            // Exatamente um: a categoria existente ou o nome de uma nova
            var hasNewName = !string.IsNullOrWhiteSpace(dto.NewCategoryName);
            if (dto.CategoryId.HasValue == hasNewName)
                throw new BadRequestException(Messages.CategoryIdOrNewNameRequired);

            var ownerUserId = await EnsureOwnerAsync(id, userClaims);
            var charge = await EnsurePendingReviewAsync(id);
            var (amount, originalAmount, originalCurrency) = await ResolveAmountAsync(charge, ownerUserId, dto.Amount, dto.Currency);

            TransactionResponseDto? transaction = null;

            // Categoria nova (se houver), despesa e charge Confirmed na mesma transação de banco; se outro confirmou antes, desfaz tudo
            await _repository.ExecuteInTransactionAsync(async () =>
            {
                transaction = await CreateExpenseAsync(ownerUserId, dto.Description, amount, dto.DueDate!.Value, dto.CategoryId, dto.NewCategoryName, userClaims, originalAmount, originalCurrency);

                if (!await _repository.TryConfirmAsync(id, transaction.TransactionId))
                    throw new ConflictException(Messages.ChargeAlreadyHandled);
            });

            return transaction!;
        }

        // Despesas e contas pendentes parecidas com esta (mesmo valor, mês de vencimento e nome), para avisar antes de aprovar
        public async Task<ChargeDuplicateCheckResponseDto> CheckDuplicateAsync(int id, ClaimsPrincipal userClaims)
        {
            var ownerUserId = await EnsureOwnerAsync(id, userClaims);

            var charge = await _repository.GetResponseByIdAsync(id)
                ?? throw new NotFoundException(Messages.EntityCharge, id);

            var response = new ChargeDuplicateCheckResponseDto();
            if (charge.Amount is not decimal amount || charge.DueDate is not DateTime dueDate)
                return response;

            var names = new[] { charge.Description, charge.Issuer }.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).ToList();
            if (names.Count == 0)
                return response;

            var candidates = await _repository.GetDuplicateCandidatesAsync(ownerUserId, id, amount, dueDate, charge.Currency);

            response.Matches = candidates
                .Where(c => new[] { c.Description, c.Issuer }
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Any(other => names.Any(own => NamesSimilar(own, other!))))
                .OrderBy(c => Math.Abs((c.Date.Date - dueDate.Date).TotalDays))
                .ThenBy(c => c.Kind)
                .ThenBy(c => c.Id)
                .Select(c => new ChargeDuplicateMatchDto
                {
                    Kind = c.Kind,
                    Id = c.Id,
                    Description = c.Description ?? c.Issuer,
                    Amount = c.Amount,
                    Currency = c.Currency,
                    Date = c.Date
                })
                .ToList();

            return response;
        }

        // Aprovar usando uma despesa existente (sem criar outra) ou confirmando a outra conta pendente, que dá a despesa a esta também
        public async Task<TransactionResponseDto> UseExistingAsync(int id, UseExistingChargeDto dto, ClaimsPrincipal userClaims)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            if (dto.TransactionId.HasValue == dto.ChargeId.HasValue)
                throw new BadRequestException(Messages.UseExistingTargetRequired);

            var ownerUserId = await EnsureOwnerAsync(id, userClaims);
            await EnsurePendingReviewAsync(id);

            TransactionResponseDto? transaction = null;

            if (dto.TransactionId.HasValue)
            {
                var existing = await _repository.GetExpenseTransactionAsync(dto.TransactionId.Value)
                    ?? throw new NotFoundException(Messages.EntityTransaction, dto.TransactionId.Value);

                if (existing.UserId != ownerUserId)
                    throw new SecurityException(Messages.NoPermissionCharge);

                if (!await _repository.TryConfirmAsync(id, existing.TransactionId))
                    throw new ConflictException(Messages.ChargeAlreadyHandled);

                return existing;
            }

            var otherId = dto.ChargeId!.Value;
            if (otherId == id)
                throw new BadRequestException(Messages.CannotUseSameCharge);

            await EnsureOwnerAsync(otherId, userClaims);
            var other = await _repository.GetResponseByIdAsync(otherId)
                ?? throw new NotFoundException(Messages.EntityCharge, otherId);

            if (other.Status != nameof(ChargeStatus.PendingReview))
                throw new ConflictException(Messages.ChargeAlreadyHandled);

            if (string.IsNullOrWhiteSpace(other.Description) || other.Amount is not > 0 || other.DueDate == null
                || (other.SuggestedCategoryId == null && string.IsNullOrWhiteSpace(other.SuggestedNewCategoryName)))
                throw new BadRequestException(Messages.ChargeNotUsableAsExisting);

            var (otherAmount, otherOriginalAmount, otherOriginalCurrency) = await ResolveAmountAsync(other, ownerUserId, other.Amount.Value);

            await _repository.ExecuteInTransactionAsync(async () =>
            {
                transaction = await CreateExpenseAsync(ownerUserId, other.Description!, otherAmount, other.DueDate.Value,
                    other.SuggestedCategoryId, other.SuggestedCategoryId == null ? other.SuggestedNewCategoryName : null, userClaims,
                    otherOriginalAmount, otherOriginalCurrency);

                if (!await _repository.TryConfirmAsync(otherId, transaction.TransactionId)
                    || !await _repository.TryConfirmAsync(id, transaction.TransactionId))
                    throw new ConflictException(Messages.ChargeAlreadyHandled);
            });

            return transaction!;
        }

        // Dentro de ExecuteInTransactionAsync: com nome novo, cria (ou reaproveita) a categoria de despesa do usuário antes da despesa
        private async Task<TransactionResponseDto> CreateExpenseAsync(string ownerUserId, string description, decimal amount, DateTime dueDate,
            int? categoryId, string? newCategoryName, ClaimsPrincipal userClaims, decimal? originalAmount = null, string? originalCurrency = null)
        {
            var resolvedCategoryId = categoryId ?? await _repository.GetOrCreateExpenseCategoryAsync(ownerUserId, newCategoryName!);

            return await _transactionService.CreateAsync(new CreateTransactionDto
            {
                UserId = ownerUserId,
                CategoryId = resolvedCategoryId,
                TransactionTypeId = (int)TransactionTypeCode.Expense,
                Description = description,
                Amount = amount,
                TransactionDate = dueDate,
                OriginalAmount = originalAmount,
                OriginalCurrency = originalCurrency
            }, userClaims);
        }

        // Conta na moeda do usuário: o valor segue como veio. Em outra moeda a despesa nasce na moeda do usuário e guarda o
        // original. `currency` é a moeda do valor enviado: a do usuário = já convertido (o original é o da conta); ausente ou a
        // da conta = valor original, convertido aqui pela cotação de hoje (sem cotação nenhuma: 400); outra = 400
        private async Task<(decimal Amount, decimal? OriginalAmount, string? OriginalCurrency)> ResolveAmountAsync(ChargeResponseDto charge, string ownerUserId, decimal amount, string? currency = null)
        {
            string? sentCurrency = null;
            if (currency != null)
            {
                if (!Currencies.TryNormalize(currency, out var normalized))
                    throw new BadRequestException(Messages.UnsupportedCurrency);
                sentCurrency = normalized;
            }

            var userCurrency = await _repository.GetUserCurrencyAsync(ownerUserId) ?? Currencies.Default;
            if (sentCurrency != null && sentCurrency != userCurrency && sentCurrency != charge.Currency)
                throw new BadRequestException(Messages.UnsupportedCurrency);

            if (charge.Currency == userCurrency || charge.Amount is not decimal chargeAmount)
                return (amount, null, null);

            if (sentCurrency == userCurrency)
                return (amount, chargeAmount, charge.Currency);

            var today = _timeProvider.GetUtcNow().UtcDateTime.Date;
            var rate = await _exchangeRateService.GetRateAsync(charge.Currency, userCurrency, today, CancellationToken.None)
                ?? throw new BadRequestException(Messages.NoExchangeRateAvailable);

            return (Currencies.Round(amount * rate.Rate, userCurrency), amount, charge.Currency);
        }

        // Um nome contém o outro, sem diferenciar maiúsculas nem acentos
        private static bool NamesSimilar(string a, string b)
        {
            var left = Normalize(a);
            var right = Normalize(b);
            return left.Length > 0 && right.Length > 0 && (left.Contains(right) || right.Contains(left));
        }

        private static string Normalize(string text)
        {
            var builder = new StringBuilder();
            foreach (var ch in text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                    builder.Append(ch);
            return builder.ToString().Normalize(NormalizationForm.FormC);
        }

        public async Task DismissAsync(int id, DismissChargeDto? dto, ClaimsPrincipal userClaims)
        {
            var ownerUserId = await EnsureOwnerAsync(id, userClaims);

            if (!await _repository.TryDismissAsync(id))
                throw new ConflictException(Messages.ChargeAlreadyHandled);

            // Só e-mail tem remetente; no upload, ignoreSender não tem efeito
            if (dto?.IgnoreSender == true)
            {
                var document = await _repository.GetDocumentSenderAsync(id);
                if (document is { Source: InboundDocumentSource.Gmail, Sender: { Length: > 0 and <= GmailIgnoredSender.MaxSenderLength } })
                    await _gmailRepository.AddIgnoredSenderAsync(ownerUserId, document.Value.Sender!, _timeProvider.GetUtcNow().UtcDateTime);
            }
        }

        // Informar a senha: abre o PDF na hora; certa, o documento volta à fila com o PDF já aberto
        public async Task<ChargeUploadResponseDto> SubmitDocumentPasswordAsync(int documentId, SubmitDocumentPasswordDto dto, ClaimsPrincipal userClaims, CancellationToken cancellationToken)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            var document = await GetWaitingPasswordDocumentAsync(documentId, userClaims);
            var maxAttempts = _options.PasswordRequired.MaxAttempts;

            // Conferido antes de baixar do Gmail; a reserva abaixo decide de verdade
            if (document.PasswordAttempts >= maxAttempts)
                throw new TooManyRequestsException(Messages.PasswordAttemptsExhausted);

            var locked = await GetLockedContentAsync(document, cancellationToken);

            if (!await _repository.TryReservePasswordAttemptAsync(documentId, maxAttempts))
            {
                await GetWaitingPasswordDocumentAsync(documentId, userClaims);
                throw new TooManyRequestsException(Messages.PasswordAttemptsExhausted);
            }

            var unlocked = PdfUnlocker.TryUnlock(locked, dto.Password);
            if (unlocked == null)
            {
                // Relido depois da reserva: com pedidos em paralelo, o número lido antes estaria velho
                var attempts = (await _repository.GetDocumentAsync(documentId))?.PasswordAttempts ?? maxAttempts;
                var remaining = Math.Max(0, maxAttempts - attempts);
                throw new BadRequestException(remaining > 0
                    ? Messages.WrongPasswordAttemptsLeft(remaining)
                    : Messages.WrongPasswordAttemptsExhausted);
            }

            // Antes de devolver à fila: se gravar falhar, o documento continua esperando a senha e a pessoa tenta de novo.
            // Só e-mail tem remetente; no upload, rememberForSender não tem efeito
            if (dto.RememberForSender && _protector != null
                && document is { Source: InboundDocumentSource.Gmail, Sender: { Length: > 0 and <= GmailIgnoredSender.MaxSenderLength } })
            {
                await _repository.SaveSenderPasswordAsync(document.UserId, document.Sender, _protector.Protect(dto.Password), _timeProvider.GetUtcNow().UtcDateTime);
            }

            if (!await _repository.TryRequeueUnlockedDocumentAsync(documentId, unlocked))
                throw new ConflictException(Messages.DocumentNotWaitingPassword);

            return new ChargeUploadResponseDto { DocumentId = documentId };
        }

        // Informar o valor: despesa e charge já confirmada na mesma transação de banco; o documento termina Done
        public async Task<TransactionResponseDto> CreateManualChargeAsync(int documentId, ManualChargeDto dto, ClaimsPrincipal userClaims)
        {
            if (dto == null)
                throw new ArgumentNullException(nameof(dto));

            // O manual segue exigindo a categoria existente (o nome novo é só do confirmar)
            if (dto.CategoryId is not int categoryId)
                throw new BadRequestException(Messages.CategoryRequired);

            var document = await GetWaitingPasswordDocumentAsync(documentId, userClaims);
            var now = _timeProvider.GetUtcNow().UtcDateTime;

            TransactionResponseDto? transaction = null;

            await _repository.ExecuteInTransactionAsync(async () =>
            {
                transaction = await _transactionService.CreateAsync(new CreateTransactionDto
                {
                    UserId = document.UserId,
                    CategoryId = categoryId,
                    TransactionTypeId = (int)TransactionTypeCode.Expense,
                    Description = dto.Description,
                    Amount = dto.Amount,
                    TransactionDate = dto.DueDate!.Value
                }, userClaims);

                var charge = new Charge
                {
                    UserId = document.UserId,
                    Issuer = ChargeValidator.NormalizeText(string.IsNullOrWhiteSpace(dto.Issuer) ? document.Sender : dto.Issuer, 200),
                    Description = ChargeValidator.NormalizeText(dto.Description, 500),
                    Amount = dto.Amount,
                    Currency = transaction.Currency,
                    DueDate = dto.DueDate.Value,
                    SuggestedCategoryId = categoryId,
                    Status = ChargeStatus.Confirmed,
                    ExtractionSource = ChargeExtractionSource.Manual,
                    TransactionId = transaction.TransactionId,
                    CreatedAt = now
                };

                if (!await _repository.TryCompleteManuallyAsync(documentId, charge))
                    throw new ConflictException(Messages.DocumentNotWaitingPassword);
            });

            return transaction!;
        }

        private const string EmailGoneReason = FailureReasons.EmailGone;

        // Documento é pessoal como a charge: nem o Administrator mexe no de outra pessoa
        private async Task<InboundDocument> GetWaitingPasswordDocumentAsync(int documentId, ClaimsPrincipal userClaims)
        {
            var callerId = GetCallerId(userClaims);

            var document = await _repository.GetDocumentAsync(documentId)
                ?? throw new NotFoundException(Messages.EntityDocument, documentId);

            if (document.UserId != callerId)
                throw new SecurityException(Messages.NoPermissionDocument);

            if (document.Status != InboundDocumentStatus.PasswordRequired)
                throw new ConflictException(Messages.DocumentNotWaitingPassword);

            return document;
        }

        // O PDF ainda trancado: o arquivo guardado do upload ou o anexo baixado de novo do Gmail
        private async Task<byte[]> GetLockedContentAsync(InboundDocument document, CancellationToken cancellationToken)
        {
            if (document.Source == InboundDocumentSource.Upload)
                return document.TemporaryContent is { Length: > 0 } content
                    ? content
                    : throw new ConflictException(Messages.FileNoLongerAvailable);

            if (_gmailFetcher == null)
                throw new BadRequestException(Messages.GmailNotConfigured);

            try
            {
                return await _gmailFetcher.FetchAsync(document, cancellationToken);
            }
            catch (GmailAccessRevokedException)
            {
                throw new BadRequestException(Messages.ReconnectGmailForPassword);
            }
            catch (GmailMessageNotFoundException)
            {
                await _repository.CompleteDocumentAsync(document.InboundDocumentId, InboundDocumentStatus.Failed, EmailGoneReason, null, null);
                throw new ConflictException(Messages.EmailNoLongerAvailable);
            }
        }

        // Charge é pessoal: nem o Administrator mexe na de outro usuário
        private async Task<string> EnsureOwnerAsync(int chargeId, ClaimsPrincipal userClaims)
        {
            var callerId = GetCallerId(userClaims);

            var ownerUserId = await _repository.GetOwnerUserIdAsync(chargeId);
            if (ownerUserId == null)
                throw new NotFoundException(Messages.EntityCharge, chargeId);

            if (ownerUserId != callerId)
                throw new SecurityException(Messages.NoPermissionCharge);

            return ownerUserId;
        }

        private async Task<ChargeResponseDto> EnsurePendingReviewAsync(int chargeId)
        {
            var charge = await _repository.GetResponseByIdAsync(chargeId)
                ?? throw new NotFoundException(Messages.EntityCharge, chargeId);

            if (charge.Status != nameof(ChargeStatus.PendingReview))
                throw new ConflictException(Messages.ChargeAlreadyHandled);

            return charge;
        }

        private static string GetCallerId(ClaimsPrincipal userClaims)
        {
            var callerId = userClaims.FindFirst("uid")?.Value;
            if (string.IsNullOrEmpty(callerId))
                throw new SecurityException(Messages.NoPermissionCharges);

            return callerId;
        }

        private static void NormalizePaging(PagedFilterDto query)
        {
            if (query.PageNumber <= 0) query.PageNumber = 1;
            if (query.PageSize <= 0) query.PageSize = 20;
            else if (query.PageSize > 100) query.PageSize = 100;
        }

        // %PDF, FF D8 FF (JPEG) e 89 50 4E 47 (PNG)
        private static string? DetectContentType(byte[] content)
        {
            if (content.AsSpan().StartsWith("%PDF"u8))
                return "application/pdf";
            if (content.AsSpan().StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }))
                return "image/jpeg";
            if (content.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47 }))
                return "image/png";

            return null;
        }
    }
}
