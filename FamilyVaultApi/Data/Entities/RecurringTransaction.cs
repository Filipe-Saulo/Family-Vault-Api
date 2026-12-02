using FamilyVaultApi.Models.Internal.Enums;

namespace FamilyVaultApi.Data.Entities
{
    // Regra mensal que o RecurringTransactionProcessor transforma em transação real no dia
    public class RecurringTransaction
    {
        public int RecurringTransactionId { get; set; }
        public string UserId { get; set; } = string.Empty;
        public int CategoryId { get; set; }
        public int TransactionTypeId { get; set; }
        public string Description { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        // Moeda do dono na criação; as transações geradas nascem nela
        public string Currency { get; set; } = Common.Currencies.Default;
        public DayRule DayRule { get; set; }
        // FixedDay: 1 a 31; BusinessDay: 1 a 20
        public int DayValue { get; set; }
        public DateOnly StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        public RecurringStatus Status { get; set; }
        // Só preenchido quando o processor pausou (a pausa pedida pelo usuário não tem motivo)
        public PausedReason? PausedReason { get; set; }
        // Só Active tem data; nula em Paused e Ended
        public DateOnly? NextOccurrenceDate { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }

        // Navigation properties
        public virtual User User { get; set; } = null!;
        public virtual Category Category { get; set; } = null!;
        public virtual TransactionType TransactionType { get; set; } = null!;
        public virtual ICollection<RecurringOccurrence> Occurrences { get; set; } = new List<RecurringOccurrence>();
        public virtual ICollection<Transaction> Transactions { get; set; } = new List<Transaction>();
    }
}
