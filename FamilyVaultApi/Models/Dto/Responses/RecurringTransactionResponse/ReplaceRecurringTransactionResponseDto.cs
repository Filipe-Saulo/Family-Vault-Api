namespace FamilyVaultApi.Models.Dto.Responses.RecurringTransactionResponse
{
    public class ReplaceRecurringTransactionResponseDto
    {
        // A antiga cortada na véspera da data; nulo quando a atualização corrigiu a própria recorrente
        public RecurringTransactionResponseDto? Ended { get; set; }
        // A recorrente nova, ou a própria quando corrigiu
        public RecurringTransactionResponseDto Current { get; set; } = null!;
        // Transações cujo valor foi alterado
        public int CorrectedCount { get; set; }
    }
}
