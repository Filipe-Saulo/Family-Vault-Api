using AutoMapper;
using AutoMapper.QueryableExtensions;
using FamilyVaultApi.Common;
using FamilyVaultApi.Data;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Models.Dto;
using FamilyVaultApi.Models.Dto.Requests.Charge;
using FamilyVaultApi.Exceptions;
using FamilyVaultApi.Models.Dto.Responses.Charge;
using FamilyVaultApi.Models.Dto.Responses.TransactionResponse;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Resources;
using Microsoft.EntityFrameworkCore;

namespace FamilyVaultApi.Repositories.Repository
{
    public class ChargeRepository : IChargeRepository
    {
        // Janela, em dias, para considerar uma despesa parecida com o vencimento da conta
        private const int DuplicateWindowDays = 3;

        private readonly DatabaseContext _context;
        private readonly IMapper _mapper;

        public ChargeRepository(DatabaseContext context, IMapper mapper)
        {
            _context = context;
            _mapper = mapper;
        }

        public async Task<InboundDocument?> FindDocumentByExternalIdAsync(string userId, string externalId)
        {
            return await _context.InboundDocuments
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.UserId == userId && d.ExternalId == externalId);
        }

        public async Task<int> CountDocumentsCreatedSinceAsync(string userId, DateTime since)
        {
            return await _context.InboundDocuments
                .CountAsync(d => d.UserId == userId && d.CreatedAt >= since);
        }

        public async Task<InboundDocument> AddDocumentAsync(InboundDocument document)
        {
            _context.InboundDocuments.Add(document);

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Outro pedido gravou o mesmo arquivo ao mesmo tempo: devolve o documento que venceu
                _context.Entry(document).State = EntityState.Detached;

                var existing = await FindDocumentByExternalIdAsync(document.UserId, document.ExternalId);
                if (existing == null)
                    throw;

                return existing;
            }

            return document;
        }

        // Reenvio de um documento que falhou: volta para a fila com as tentativas zeradas e o conteúdo de novo
        public async Task<bool> TryRequeueFailedDocumentAsync(int documentId, byte[] content, string contentType)
        {
            var rows = await _context.InboundDocuments
                .Where(d => d.InboundDocumentId == documentId && d.Status == InboundDocumentStatus.Failed)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.Status, InboundDocumentStatus.Pending)
                    .SetProperty(d => d.Attempts, 0)
                    .SetProperty(d => d.FailureReason, (string?)null)
                    .SetProperty(d => d.CompletionReason, (InboundDocumentCompletionReason?)null)
                    .SetProperty(d => d.ProcessingStartedAt, (DateTime?)null)
                    .SetProperty(d => d.TemporaryContent, content)
                    .SetProperty(d => d.ContentType, contentType)
                    .SetProperty(d => d.PasswordAttempts, 0)
                    .SetProperty(d => d.PasswordRequiredAt, (DateTime?)null));

            return rows > 0;
        }

        public async Task<(InboundDocumentSource Source, string? Sender)?> GetDocumentSenderAsync(int chargeId)
        {
            var document = await _context.Charges
                .Where(c => c.ChargeId == chargeId)
                .Select(c => new { c.InboundDocument.Source, c.InboundDocument.Sender })
                .FirstOrDefaultAsync();

            return document == null ? null : (document.Source, document.Sender);
        }

        public async Task<string?> GetOwnerUserIdAsync(int chargeId)
        {
            return await _context.Charges
                .Where(c => c.ChargeId == chargeId)
                .Select(c => c.UserId)
                .FirstOrDefaultAsync();
        }

        public async Task<ChargeResponseDto?> GetResponseByIdAsync(int chargeId)
        {
            var entity = await _context.Charges
                .AsNoTracking()
                .Include(c => c.InboundDocument)
                .FirstOrDefaultAsync(c => c.ChargeId == chargeId);

            return entity == null ? null : _mapper.Map<ChargeResponseDto>(entity);
        }

        public async Task<PagedResult<ChargeResponseDto>> GetAllAsync(string userId, ChargeQueryRequestDto query)
        {
            var q = _context.Charges.AsNoTracking().Where(c => c.UserId == userId);

            if (query.Status.HasValue)
                q = q.Where(c => c.Status == query.Status.Value);

            var total = await q.CountAsync();

            var items = await q
                .Include(c => c.InboundDocument)
                .OrderByDescending(c => c.CreatedAt)
                .ThenByDescending(c => c.ChargeId)
                .Skip((query.PageNumber - 1) * query.PageSize)
                .Take(query.PageSize)
                .ToListAsync();

            return new PagedResult<ChargeResponseDto>
            {
                TotalCount = total,
                PageNumber = query.PageNumber,
                PageSize = query.PageSize,
                Items = _mapper.Map<List<ChargeResponseDto>>(items)
            };
        }

        // Failed e PasswordRequired: os dois aparecem na lista de falhas do app
        public async Task<PagedResult<ChargeFailureResponseDto>> GetFailuresAsync(string userId, PagedFilterDto query, int maxPasswordAttempts)
        {
            var q = _context.InboundDocuments
                .AsNoTracking()
                .Where(d => d.UserId == userId
                    && (d.Status == InboundDocumentStatus.Failed || d.Status == InboundDocumentStatus.PasswordRequired));

            var total = await q.CountAsync();

            var items = await q
                .OrderByDescending(d => d.CreatedAt)
                .ThenByDescending(d => d.InboundDocumentId)
                .Skip((query.PageNumber - 1) * query.PageSize)
                .Take(query.PageSize)
                .ToListAsync();

            var dtos = _mapper.Map<List<ChargeFailureResponseDto>>(items);
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Status == InboundDocumentStatus.PasswordRequired)
                    dtos[i].PasswordAttemptsRemaining = Math.Max(0, maxPasswordAttempts - items[i].PasswordAttempts);
            }

            return new PagedResult<ChargeFailureResponseDto>
            {
                TotalCount = total,
                PageNumber = query.PageNumber,
                PageSize = query.PageSize,
                Items = dtos
            };
        }

        // EnableRetryOnFailure exige que a transação manual rode dentro da execution strategy
        public async Task ExecuteInTransactionAsync(Func<Task> action)
        {
            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                // Numa nova tentativa, descarta as entidades da tentativa desfeita pelo rollback (senão gravam de novo)
                _context.ChangeTracker.Clear();

                await using var transaction = await _context.Database.BeginTransactionAsync();
                await action();
                await transaction.CommitAsync();
            });
        }

        public async Task<bool> TryConfirmAsync(int chargeId, int transactionId)
        {
            var rows = await _context.Charges
                .Where(c => c.ChargeId == chargeId && c.Status == ChargeStatus.PendingReview)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.Status, ChargeStatus.Confirmed)
                    .SetProperty(c => c.TransactionId, transactionId));

            return rows > 0;
        }

        public async Task<bool> TryDismissAsync(int chargeId)
        {
            var rows = await _context.Charges
                .Where(c => c.ChargeId == chargeId && c.Status == ChargeStatus.PendingReview)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, ChargeStatus.Dismissed));

            return rows > 0;
        }

        public async Task<int> GetOrCreateExpenseCategoryAsync(string userId, string name)
        {
            var trimmed = name.Trim();
            var lower = trimmed.ToLower();

            var existing = await _context.Categories
                .Where(c => (c.UserId == null || c.UserId == userId) && c.Description.Trim().ToLower() == lower)
                .Select(c => new { c.CategoryId, PurposeCode = c.Purpose.Code })
                .FirstOrDefaultAsync();

            if (existing != null)
            {
                if (existing.PurposeCode != "expense")
                    throw new ConflictException(Messages.CategoryAlreadyExists(trimmed));

                return existing.CategoryId;
            }

            var purposeId = await _context.CategoryPurposes
                .Where(p => p.Code == "expense")
                .Select(p => p.CategoryPurposeId)
                .FirstAsync();

            var category = new Category
            {
                Description = trimmed,
                CategoryPurposeId = purposeId,
                UserId = userId,
                CreatedAt = DateTime.UtcNow
            };
            _context.Categories.Add(category);
            await _context.SaveChangesAsync();

            // As outras contas do usuário que sugeriam este mesmo nome passam a sugerir a categoria criada
            await _context.Charges
                .Where(c => c.UserId == userId && c.Status == ChargeStatus.PendingReview && c.SuggestedCategoryId == null
                    && ((c.SuggestedNewCategoryNamePt != null && c.SuggestedNewCategoryNamePt.Trim().ToLower() == lower)
                        || (c.SuggestedNewCategoryNameEn != null && c.SuggestedNewCategoryNameEn.Trim().ToLower() == lower)))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.SuggestedCategoryId, (int?)category.CategoryId)
                    .SetProperty(c => c.SuggestedNewCategoryNamePt, (string?)null)
                    .SetProperty(c => c.SuggestedNewCategoryNameEn, (string?)null));

            return category.CategoryId;
        }

        public async Task<TransactionResponseDto?> GetExpenseTransactionAsync(int transactionId)
        {
            return await _context.Transactions
                .AsNoTracking()
                .Where(t => t.TransactionId == transactionId && t.TransactionType.Code == "expense")
                .ProjectTo<TransactionResponseDto>(_mapper.ConfigurationProvider)
                .FirstOrDefaultAsync();
        }

        public async Task<List<ChargeDuplicateCandidate>> GetDuplicateCandidatesAsync(string userId, int chargeId, decimal amount, DateTime dueDate, string currency)
        {
            var from = new DateTime(dueDate.Year, dueDate.Month, 1);
            var to = from.AddMonths(1);

            var transactions = await _context.Transactions
                .AsNoTracking()
                .Where(t => t.UserId == userId
                    && t.TransactionType.Code == "expense"
                    // Mesma moeda: pelo valor original quando a despesa veio de conta em outra moeda
                    && ((t.OriginalCurrency == null && t.Currency == currency && t.Amount == amount)
                        || (t.OriginalCurrency == currency && t.OriginalAmount == amount))
                    && t.TransactionDate >= from
                    && t.TransactionDate < to)
                .Select(t => new { t.TransactionId, t.Description, Amount = t.OriginalCurrency == null ? t.Amount : t.OriginalAmount!.Value, t.TransactionDate })
                .ToListAsync();

            var charges = await _context.Charges
                .AsNoTracking()
                .Where(c => c.UserId == userId
                    && c.ChargeId != chargeId
                    && c.Status == ChargeStatus.PendingReview
                    && c.Currency == currency
                    && c.Amount == amount
                    && c.DueDate >= from
                    && c.DueDate < to)
                .Select(c => new { c.ChargeId, c.Description, c.Issuer, c.Amount, c.DueDate })
                .ToListAsync();

            return transactions
                .Select(t => new ChargeDuplicateCandidate("Transaction", t.TransactionId, t.Description, null, t.Amount, t.TransactionDate, currency))
                .Concat(charges.Select(c => new ChargeDuplicateCandidate("Charge", c.ChargeId, c.Description, c.Issuer, c.Amount!.Value, c.DueDate!.Value, currency)))
                .ToList();
        }

        public async Task<string> GetUserCurrencyAsync(string userId)
        {
            return await _context.Users
                .Where(u => u.Id == userId)
                .Select(u => u.Currency)
                .FirstOrDefaultAsync() ?? Common.Currencies.Default;
        }

        public async Task<int> CountDocumentsStartedSinceAsync(DateTime since)
        {
            return await _context.InboundDocuments.CountAsync(d => d.ProcessingStartedAt >= since);
        }

        // O Pending mais antigo de quem ainda não chegou ao limite do dia; os demais esperam o dia seguinte
        public async Task<List<int>> GetPendingCandidateIdsAsync(DateTime dayStart, DateTime retryReadyBefore, int perUserLimit, int take)
        {
            var startedToday = await _context.InboundDocuments
                .Where(d => d.ProcessingStartedAt >= dayStart)
                .GroupBy(d => d.UserId)
                .Select(g => new { UserId = g.Key, Count = g.Count() })
                .ToListAsync();

            var blockedUsers = startedToday
                .Where(x => x.Count >= perUserLimit)
                .Select(x => x.UserId)
                .ToList();

            return await _context.InboundDocuments
                .Where(d => d.Status == InboundDocumentStatus.Pending && !blockedUsers.Contains(d.UserId))
                // Documento do Gmail só anda com a conexão ativa; desconectado ou revogado, espera a reconexão
                // (o que já tem o PDF aberto pela senha informada não precisa do Gmail)
                .Where(d => d.Source == InboundDocumentSource.Upload
                    || d.TemporaryContent != null
                    || _context.GmailConnections.Any(c => c.UserId == d.UserId && c.Status == GmailConnectionStatus.Active))
                // Quem voltou da tentativa anterior espera o intervalo antes da próxima
                .Where(d => d.ProcessingStartedAt == null || d.ProcessingStartedAt <= retryReadyBefore)
                .OrderBy(d => d.CreatedAt)
                .ThenBy(d => d.InboundDocumentId)
                .Select(d => d.InboundDocumentId)
                .Take(take)
                .ToListAsync();
        }

        public async Task<bool> TryReserveDocumentAsync(int documentId, DateTime now)
        {
            var rows = await _context.InboundDocuments
                .Where(d => d.InboundDocumentId == documentId && d.Status == InboundDocumentStatus.Pending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.Status, InboundDocumentStatus.Processing)
                    .SetProperty(d => d.Attempts, d => d.Attempts + 1)
                    .SetProperty(d => d.ProcessingStartedAt, now));

            return rows > 0;
        }

        public async Task<InboundDocument?> GetDocumentAsync(int documentId)
        {
            return await _context.InboundDocuments
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.InboundDocumentId == documentId);
        }

        public async Task<(int ChargeId, ChargeStatus Status)?> GetChargeOfDocumentAsync(int documentId)
        {
            var charge = await _context.Charges
                .AsNoTracking()
                .Where(c => c.InboundDocumentId == documentId)
                .Select(c => new { c.ChargeId, c.Status })
                .FirstOrDefaultAsync();

            return charge == null ? null : (charge.ChargeId, charge.Status);
        }

        public async Task ReturnDocumentToPendingAsync(int documentId)
        {
            await _context.InboundDocuments
                .Where(d => d.InboundDocumentId == documentId && d.Status == InboundDocumentStatus.Processing)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, InboundDocumentStatus.Pending));
        }

        // Devolve à fila sem gastar a tentativa nem contar no limite do dia (o Gmail ficou indisponível para a pessoa)
        public async Task ReleaseDocumentAsync(int documentId)
        {
            await _context.InboundDocuments
                .Where(d => d.InboundDocumentId == documentId && d.Status == InboundDocumentStatus.Processing)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.Status, InboundDocumentStatus.Pending)
                    .SetProperty(d => d.Attempts, d => d.Attempts > 0 ? d.Attempts - 1 : 0)
                    .SetProperty(d => d.ProcessingStartedAt, (DateTime?)null));
        }

        // Termina o documento, apaga o conteúdo e grava a charge (se houver) no mesmo SaveChanges
        public async Task CompleteDocumentAsync(int documentId, InboundDocumentStatus status, string? failureReason, Charge? charge, InboundDocumentCompletionReason? completionReason)
        {
            var document = await _context.InboundDocuments.FirstAsync(d => d.InboundDocumentId == documentId);

            document.Status = status;
            document.FailureReason = failureReason;
            document.CompletionReason = completionReason;
            document.TemporaryContent = null;

            if (charge != null)
            {
                charge.InboundDocumentId = documentId;
                _context.Charges.Add(charge);

                // Marca a candidata no sentido contrário (se ainda não aponta para outra), na mesma transação
                if (charge.PossibleDuplicateChargeId.HasValue)
                {
                    var other = await _context.Charges.FirstOrDefaultAsync(c => c.ChargeId == charge.PossibleDuplicateChargeId.Value);
                    if (other != null && other.PossibleDuplicateChargeId == null)
                        other.PossibleDuplicateCharge = charge;
                }
            }

            await _context.SaveChangesAsync();

            if (document.GmailScanId.HasValue)
                await UpdateScanProgressAsync(new List<int> { document.GmailScanId.Value });
        }

        // processed da verificação = documentos dela que terminaram (Done, Failed ou à espera da senha); recontado em vez de somado,
        // para um documento terminado por caminhos diferentes não contar duas vezes
        private async Task UpdateScanProgressAsync(List<int> scanIds)
        {
            await _context.GmailScans
                .Where(s => scanIds.Contains(s.GmailScanId))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Processed, x => _context.InboundDocuments.Count(d =>
                    d.GmailScanId == x.GmailScanId
                    && (d.Status == InboundDocumentStatus.Done || d.Status == InboundDocumentStatus.Failed
                        || d.Status == InboundDocumentStatus.PasswordRequired))));
        }

        // O que ficou preso em Processing volta a Pending; sem tentativas sobrando, termina como Failed
        public async Task<int> RequeueStuckDocumentsAsync(DateTime startedBefore, int maxAttempts)
        {
            var failingScanIds = await _context.InboundDocuments
                .Where(d => d.Status == InboundDocumentStatus.Processing
                    && d.ProcessingStartedAt < startedBefore
                    && d.Attempts >= maxAttempts
                    && d.GmailScanId != null)
                .Select(d => d.GmailScanId!.Value)
                .Distinct()
                .ToListAsync();

            await _context.InboundDocuments
                .Where(d => d.Status == InboundDocumentStatus.Processing
                    && d.ProcessingStartedAt < startedBefore
                    && d.Attempts >= maxAttempts)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.Status, InboundDocumentStatus.Failed)
                    .SetProperty(d => d.FailureReason, FailureReasons.GenericFailure)
                    .SetProperty(d => d.TemporaryContent, (byte[]?)null));

            if (failingScanIds.Count > 0)
                await UpdateScanProgressAsync(failingScanIds);

            return await _context.InboundDocuments
                .Where(d => d.Status == InboundDocumentStatus.Processing && d.ProcessingStartedAt < startedBefore)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, InboundDocumentStatus.Pending));
        }

        public async Task<List<ChargeCategoryOption>> GetExpenseCategoriesAsync(string userId)
        {
            var categories = await _context.Categories
                .AsNoTracking()
                .Where(c => c.Purpose.Code == "expense" && (c.UserId == null || c.UserId == userId))
                .OrderBy(c => c.Description)
                .Select(c => new { c.CategoryId, c.Description })
                .ToListAsync();

            return categories.Select(c => new ChargeCategoryOption(c.CategoryId, c.Description)).ToList();
        }

        public async Task<string?> GetNextUserNeedingCategorySuggestionAsync()
        {
            // Mesmo filtro da leitura das contas: uma marca que sobrou em conta já decidida não pode travar a fila
            return await _context.Charges
                .Where(c => c.NeedsCategorySuggestion && c.Status == ChargeStatus.PendingReview && c.SuggestedCategoryId == null
                    && c.SuggestedNewCategoryNamePt == null)
                .OrderBy(c => c.ChargeId)
                .Select(c => c.UserId)
                .FirstOrDefaultAsync();
        }

        public async Task<List<ChargeSuggestionItem>> GetChargesNeedingCategorySuggestionAsync(string userId, int take)
        {
            return await _context.Charges
                .AsNoTracking()
                .Where(c => c.UserId == userId && c.NeedsCategorySuggestion)
                // Confirmada, descartada ou já sugerida depois da marca: não vai à IA (a marca sai no Apply)
                .Where(c => c.Status == ChargeStatus.PendingReview && c.SuggestedCategoryId == null && c.SuggestedNewCategoryNamePt == null)
                .OrderBy(c => c.ChargeId)
                .Take(take)
                .Select(c => new ChargeSuggestionItem(c.ChargeId, c.Issuer, c.Description, c.Amount))
                .ToListAsync();
        }

        public async Task ApplyCategorySuggestionsAsync(IReadOnlyCollection<int> chargeIds, IReadOnlyDictionary<int, ChargeCategorySuggestion> suggestions)
        {
            // A marca sai antes: uma falha ao gravar (ex.: categoria apagada no meio) não pode trazer as contas de volta à IA
            await _context.Charges
                .Where(c => chargeIds.Contains(c.ChargeId))
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.NeedsCategorySuggestion, false));

            foreach (var (chargeId, suggestion) in suggestions)
            {
                var categoryId = suggestion.CategoryId;
                var namePt = suggestion.NewNamePt;
                var nameEn = suggestion.NewNameEn;

                await _context.Charges
                    .Where(c => c.ChargeId == chargeId && c.Status == ChargeStatus.PendingReview
                        && c.SuggestedCategoryId == null && c.SuggestedNewCategoryNamePt == null)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(c => c.SuggestedCategoryId, categoryId)
                        .SetProperty(c => c.SuggestedNewCategoryNamePt, namePt)
                        .SetProperty(c => c.SuggestedNewCategoryNameEn, nameEn));
            }
        }

        public async Task<bool> UserHasChargeWithBarcodeAsync(string userId, string barcode)
        {
            return await _context.Charges.AnyAsync(c => c.UserId == userId && c.Barcode == barcode);
        }

        public async Task<bool> MessageHasChargeAsync(string userId, string messagePrefix)
        {
            return await _context.Charges.AnyAsync(c => c.UserId == userId && c.InboundDocument.ExternalId.StartsWith(messagePrefix));
        }

        // Despesa do usuário com o mesmo valor e data a até 3 dias do vencimento; a de data mais próxima
        public async Task<int?> FindPossibleDuplicateTransactionIdAsync(string userId, decimal amount, DateTime dueDate, string currency)
        {
            var from = dueDate.Date.AddDays(-DuplicateWindowDays);
            var to = dueDate.Date.AddDays(DuplicateWindowDays + 1);

            var candidates = await _context.Transactions
                .AsNoTracking()
                .Where(t => t.UserId == userId
                    && t.TransactionType.Code == "expense"
                    // Mesma moeda: pelo valor original quando a despesa veio de conta em outra moeda
                    && ((t.OriginalCurrency == null && t.Currency == currency && t.Amount == amount)
                        || (t.OriginalCurrency == currency && t.OriginalAmount == amount))
                    && t.TransactionDate >= from
                    && t.TransactionDate < to)
                .Select(t => new { t.TransactionId, t.TransactionDate })
                .ToListAsync();

            return candidates
                .OrderBy(t => Math.Abs((t.TransactionDate.Date - dueDate.Date).TotalDays))
                .ThenBy(t => t.TransactionId)
                .Select(t => (int?)t.TransactionId)
                .FirstOrDefault();
        }

        // Outra charge PendingReview do usuário, mesmo valor, vencimento a até windowDays dias e mesmo remetente: sender igual (os dois
        // preenchidos) ou, se um dos dois não tem sender (upload), emissor igual sem diferenciar maiúsculas. A de vencimento mais próximo
        public async Task<int?> FindPossibleDuplicateChargeIdAsync(string userId, decimal amount, DateTime dueDate, string currency, string? sender, string? issuer, int windowDays)
        {
            var from = dueDate.Date.AddDays(-windowDays);
            var to = dueDate.Date.AddDays(windowDays + 1);
            var issuerLower = string.IsNullOrWhiteSpace(issuer) ? null : issuer.ToLower();

            var candidates = await _context.Charges
                .AsNoTracking()
                .Where(c => c.UserId == userId
                    && c.Status == ChargeStatus.PendingReview
                    && c.Currency == currency
                    && c.Amount == amount
                    && c.DueDate >= from
                    && c.DueDate < to
                    && ((sender != null && c.InboundDocument.Sender == sender)
                        || ((sender == null || c.InboundDocument.Sender == null)
                            && issuerLower != null && c.Issuer != null && c.Issuer.ToLower() == issuerLower)))
                .Select(c => new { c.ChargeId, c.DueDate })
                .ToListAsync();

            return candidates
                .OrderBy(c => Math.Abs((c.DueDate!.Value.Date - dueDate.Date).TotalDays))
                .ThenBy(c => c.ChargeId)
                .Select(c => (int?)c.ChargeId)
                .FirstOrDefault();
        }

        // O documento passa a esperar a senha. O upload mantém o arquivo (é a única cópia); o do Gmail é baixado de novo.
        public async Task MarkPasswordRequiredAsync(int documentId, string reason, DateTime now, bool keepContent)
        {
            var document = await _context.InboundDocuments.FirstAsync(d => d.InboundDocumentId == documentId);

            document.Status = InboundDocumentStatus.PasswordRequired;
            document.FailureReason = reason;
            document.PasswordAttempts = 0;
            document.PasswordRequiredAt = now;
            if (!keepContent)
                document.TemporaryContent = null;

            await _context.SaveChangesAsync();

            if (document.GmailScanId.HasValue)
                await UpdateScanProgressAsync(new List<int> { document.GmailScanId.Value });
        }

        // Gasta uma tentativa antes de testar a senha; false = no limite ou o documento não espera mais senha
        public async Task<bool> TryReservePasswordAttemptAsync(int documentId, int maxAttempts)
        {
            var rows = await _context.InboundDocuments
                .Where(d => d.InboundDocumentId == documentId
                    && d.Status == InboundDocumentStatus.PasswordRequired
                    && d.PasswordAttempts < maxAttempts)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.PasswordAttempts, d => d.PasswordAttempts + 1));

            return rows > 0;
        }

        // Senha certa: o PDF aberto vai para a fila da extração (apagado quando ela terminar)
        public async Task<bool> TryRequeueUnlockedDocumentAsync(int documentId, byte[] unlockedContent)
        {
            var rows = await _context.InboundDocuments
                .Where(d => d.InboundDocumentId == documentId && d.Status == InboundDocumentStatus.PasswordRequired)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.Status, InboundDocumentStatus.Pending)
                    .SetProperty(d => d.Attempts, 0)
                    .SetProperty(d => d.FailureReason, (string?)null)
                    .SetProperty(d => d.ProcessingStartedAt, (DateTime?)null)
                    .SetProperty(d => d.TemporaryContent, unlockedContent)
                    .SetProperty(d => d.ContentType, "application/pdf"));

            return rows > 0;
        }

        // Informar o valor: o documento termina Done com a charge já confirmada. Roda dentro de ExecuteInTransactionAsync;
        // false = o documento não espera mais senha (outro pedido tratou antes)
        public async Task<bool> TryCompleteManuallyAsync(int documentId, Charge charge)
        {
            var rows = await _context.InboundDocuments
                .Where(d => d.InboundDocumentId == documentId && d.Status == InboundDocumentStatus.PasswordRequired)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.Status, InboundDocumentStatus.Done)
                    .SetProperty(d => d.FailureReason, (string?)null)
                    .SetProperty(d => d.TemporaryContent, (byte[]?)null));

            if (rows == 0)
                return false;

            charge.InboundDocumentId = documentId;
            _context.Charges.Add(charge);
            await _context.SaveChangesAsync();

            return true;
        }

        // Upload que esperou a senha além do prazo: falha e apaga o arquivo
        public async Task<int> ExpirePasswordRequiredUploadsAsync(DateTime requiredBefore, string reason)
        {
            return await _context.InboundDocuments
                .Where(d => d.Status == InboundDocumentStatus.PasswordRequired
                    && d.Source == InboundDocumentSource.Upload
                    && d.PasswordRequiredAt < requiredBefore)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.Status, InboundDocumentStatus.Failed)
                    .SetProperty(d => d.FailureReason, reason)
                    .SetProperty(d => d.TemporaryContent, (byte[]?)null));
        }

        public async Task<string?> GetSenderPasswordAsync(string userId, string sender)
        {
            return await _context.PdfSenderPasswords
                .Where(p => p.UserId == userId && p.Sender == sender)
                .Select(p => p.PasswordEncrypted)
                .FirstOrDefaultAsync();
        }

        // Grava ou troca a senha lembrada do remetente
        public async Task SaveSenderPasswordAsync(string userId, string sender, string passwordEncrypted, DateTime now)
        {
            var updated = await _context.PdfSenderPasswords
                .Where(p => p.UserId == userId && p.Sender == sender)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.PasswordEncrypted, passwordEncrypted)
                    .SetProperty(p => p.UpdatedAt, now));

            if (updated > 0)
                return;

            var entity = new PdfSenderPassword
            {
                UserId = userId,
                Sender = sender,
                PasswordEncrypted = passwordEncrypted,
                CreatedAt = now,
                UpdatedAt = now
            };
            _context.PdfSenderPasswords.Add(entity);

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Outro pedido gravou o mesmo remetente ao mesmo tempo: fica a senha desta vez
                _context.Entry(entity).State = EntityState.Detached;
                await _context.PdfSenderPasswords
                    .Where(p => p.UserId == userId && p.Sender == sender)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.PasswordEncrypted, passwordEncrypted)
                        .SetProperty(p => p.UpdatedAt, now));
            }
        }
    }
}
