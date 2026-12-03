using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Models.Dto.Requests.RecurringTransaction;
using FamilyVaultApi.Models.Dto.Responses.RecurringTransactionResponse;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;

namespace FamilyVaultApi.Repositories.IRepository
{
    public interface IRecurringTransactionRepository
    {
        Task<RecurringTransactionResponseDto> AddAsync(CreateRecurringTransactionDto dto, string currency, RecurringStatus status, DateOnly? nextOccurrenceDate);
        Task<PagedResult<RecurringTransactionResponseDto>> GetAllAsync(RecurringTransactionQueryRequestDto query);
        Task<RecurringTransactionResponseDto> GetByIdAsync(int id);
        // Status e próxima data já calculados pelo service; Paused e Ended conservam o que têm
        Task<RecurringTransactionResponseDto> UpdateAsync(int id, UpdateRecurringTransactionDto dto, RecurringStatus status, DateOnly? nextOccurrenceDate);
        // Pausa ou retoma (pausa pedida pelo usuário: sem motivo)
        Task<RecurringTransactionResponseDto> SetStateAsync(int id, RecurringStatus status, DateOnly? nextOccurrenceDate);
        // Mantém as transações geradas (zera o vínculo) e apaga as ocorrências
        Task DeleteAsync(int id);
        Task<RecurringOwnerInfo?> GetOwnerAsync(int id);
        // Sem rastreamento, só as colunas da recorrência
        Task<RecurringTransaction?> GetScheduleAsync(int id);
        // Períodos YYYY-MM que já têm ocorrência
        Task<HashSet<string>> GetOccurrencePeriodsAsync(int id);
        Task<bool> UserExistsAsync(string userId);
        Task<string> GetUserCurrencyAsync(string userId);

        // Processor
        // Active com next_occurrence_date <= today, com Category (e a finalidade) e TransactionType carregados
        Task<List<RecurringTransaction>> GetDueAsync(DateOnly today, int take);
        // Uma recorrência com o que a geração precisa (categoria, propósito, tipo), sem rastreamento
        Task<RecurringTransaction?> GetForGenerationAsync(int id);
        // Uma ocorrência numa transação de banco: reserva o mês (UPDATE condicional na data esperada), insere a
        // ocorrência (índice único), cria a transação e avança para followingDate (nula: Ended)
        Task<RecurringGenerationResult> GenerateAsync(RecurringTransaction recurring, DateOnly occurrenceDate, DateOnly? followingDate, RecurringStatus statusAfter);
        // Active na data esperada passa a Ended (passou do end_date)
        Task<bool> EndAsync(int id, DateOnly expectedNextOccurrenceDate);
        // Active na data esperada passa a Paused, com o motivo
        Task<bool> PauseAsync(int id, DateOnly expectedNextOccurrenceDate, PausedReason reason);
        // Paused e Active sem data pendente com end_date antes de today passam a Ended
        Task<int> EndFinishedAsync(DateOnly today);
    }

    public class RecurringOwnerInfo
    {
        public string UserId { get; set; } = string.Empty;
        public bool IsDemo { get; set; }
    }
}
