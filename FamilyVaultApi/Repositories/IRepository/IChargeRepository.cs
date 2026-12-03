using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Models.Dto;
using FamilyVaultApi.Models.Dto.Requests.Charge;
using FamilyVaultApi.Models.Dto.Responses.Charge;
using FamilyVaultApi.Models.Dto.Responses.TransactionResponse;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;

namespace FamilyVaultApi.Repositories.IRepository
{
    public interface IChargeRepository
    {
        // Upload
        Task<InboundDocument?> FindDocumentByExternalIdAsync(string userId, string externalId);
        Task<int> CountDocumentsCreatedSinceAsync(string userId, DateTime since);
        Task<InboundDocument> AddDocumentAsync(InboundDocument document);
        Task<bool> TryRequeueFailedDocumentAsync(int documentId, byte[] content, string contentType);

        // Consulta
        Task<string?> GetOwnerUserIdAsync(int chargeId);
        // Moeda atual do usuário; BRL se não existe
        Task<string> GetUserCurrencyAsync(string userId);
        Task<(InboundDocumentSource Source, string? Sender)?> GetDocumentSenderAsync(int chargeId);
        Task<ChargeResponseDto?> GetResponseByIdAsync(int chargeId);
        Task<PagedResult<ChargeResponseDto>> GetAllAsync(string userId, ChargeQueryRequestDto query);
        Task<PagedResult<ChargeFailureResponseDto>> GetFailuresAsync(string userId, PagedFilterDto query, int maxPasswordAttempts);

        // Confirmação e descarte (UPDATE condicional em status = PendingReview; false = outro já decidiu)
        Task ExecuteInTransactionAsync(Func<Task> action);
        Task<bool> TryConfirmAsync(int chargeId, int transactionId);
        Task<bool> TryDismissAsync(int chargeId);
        // Categoria de despesa com esse nome (trim, sem diferenciar maiúsculas) entre as que o usuário enxerga; cria a pessoal se não houver.
        // Roda dentro de ExecuteInTransactionAsync; nome já usado por categoria de receita: ConflictException
        Task<int> GetOrCreateExpenseCategoryAsync(string userId, string name);
        // Despesa (null se não existe ou não é de despesa) com a mesma projeção da listagem
        Task<TransactionResponseDto?> GetExpenseTransactionAsync(int transactionId);
        // Candidatas à duplicata: despesas do usuário e outras contas pendentes, mesmo valor e mês de vencimento
        Task<List<ChargeDuplicateCandidate>> GetDuplicateCandidatesAsync(string userId, int chargeId, decimal amount, DateTime dueDate, string currency);

        // Worker
        Task<int> CountDocumentsStartedSinceAsync(DateTime since);
        Task<List<int>> GetPendingCandidateIdsAsync(DateTime dayStart, DateTime retryReadyBefore, int perUserLimit, int take);
        Task<bool> TryReserveDocumentAsync(int documentId, DateTime now);
        Task<InboundDocument?> GetDocumentAsync(int documentId);
        // Charge gerada pelo documento (null se não há)
        Task<(int ChargeId, ChargeStatus Status)?> GetChargeOfDocumentAsync(int documentId);
        Task ReturnDocumentToPendingAsync(int documentId);
        Task ReleaseDocumentAsync(int documentId);
        Task CompleteDocumentAsync(int documentId, InboundDocumentStatus status, string? failureReason, Charge? charge, InboundDocumentCompletionReason? completionReason);
        Task<int> RequeueStuckDocumentsAsync(DateTime startedBefore, int maxAttempts);
        Task<List<ChargeCategoryOption>> GetExpenseCategoriesAsync(string userId);

        // Nova sugestão de categoria (needs_category_suggestion)
        Task<string?> GetNextUserNeedingCategorySuggestionAsync();
        Task<List<ChargeSuggestionItem>> GetChargesNeedingCategorySuggestionAsync(string userId, int take);
        // Grava as sugestões só onde a conta segue pendente e sem sugestão, e tira a marca de todas as contas enviadas
        Task ApplyCategorySuggestionsAsync(IReadOnlyCollection<int> chargeIds, IReadOnlyDictionary<int, ChargeCategorySuggestion> suggestions);
        Task<bool> UserHasChargeWithBarcodeAsync(string userId, string barcode);
        // Outro anexo do mesmo e-mail já virou conta, pelo arquivo ou pelo corpo (ExternalId com o prefixo da mensagem)
        Task<bool> MessageHasChargeAsync(string userId, string messagePrefix);
        Task<int?> FindPossibleDuplicateTransactionIdAsync(string userId, decimal amount, DateTime dueDate, string currency);
        Task<int?> FindPossibleDuplicateChargeIdAsync(string userId, decimal amount, DateTime dueDate, string currency, string? sender, string? issuer, int windowDays);

        // PDF com senha
        Task MarkPasswordRequiredAsync(int documentId, string reason, DateTime now, bool keepContent);
        Task<bool> TryReservePasswordAttemptAsync(int documentId, int maxAttempts);
        Task<bool> TryRequeueUnlockedDocumentAsync(int documentId, byte[] unlockedContent);
        Task<bool> TryCompleteManuallyAsync(int documentId, Charge charge);
        Task<int> ExpirePasswordRequiredUploadsAsync(DateTime requiredBefore, string reason);
        Task<string?> GetSenderPasswordAsync(string userId, string sender);
        Task SaveSenderPasswordAsync(string userId, string sender, string passwordEncrypted, DateTime now);
    }
}
