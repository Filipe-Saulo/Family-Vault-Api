using FamilyVaultApi.Models.Dto.Responses.Category;
using FamilyVaultApi.Models.Dto.Responses.TransactionType;

namespace FamilyVaultApi.Models.Dto.Responses.RecurringTransactionResponse
{
    public class RecurringTransactionResponseDto
    {
        public int RecurringTransactionId { get; set; }
        public string UserId { get; set; }
        public string Description { get; set; }
        public decimal Amount { get; set; }
        // Moeda do Amount (a do dono na criação)
        public string Currency { get; set; } = Common.Currencies.Default;
        // FixedDay ou BusinessDay
        public string DayRule { get; set; }
        public int DayValue { get; set; }
        public DateOnly StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        // Active, Paused ou Ended
        public string Status { get; set; }
        // CategoryUnavailable quando o processor pausou; nulo na pausa pedida pelo usuário
        public string? PausedReason { get; set; }
        // Nula quando não está Active
        public DateOnly? NextOccurrenceDate { get; set; }

        public CategorySimpleDto Category { get; set; }
        public TransactionTypeSimpleDto TransactionType { get; set; }

        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }
}
