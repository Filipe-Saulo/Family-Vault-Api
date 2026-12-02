namespace FamilyVaultApi.Data.Entities
{
    public class Transaction
    {
        public int TransactionId { get; set; }
        public string UserId { get; set; }
        public int CategoryId { get; set; }
        public int TransactionTypeId { get; set; }
        public string Description { get; set; }
        public decimal Amount { get; set; }
        // Moeda do dono quando a transação nasceu; não muda com a troca de moeda do usuário
        public string Currency { get; set; } = Common.Currencies.Default;
        // Só quando veio de conta em outra moeda: o valor e a moeda lidos no documento
        public decimal? OriginalAmount { get; set; }
        public string? OriginalCurrency { get; set; }
        public DateTime TransactionDate { get; set; }
        // Só quando o RecurringTransactionProcessor gerou a transação
        public int? RecurringTransactionId { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }

        // Navigation properties
        public virtual User User { get; set; }
        public virtual Category Category { get; set; }
        public virtual TransactionType TransactionType { get; set; }
        public virtual RecurringTransaction? RecurringTransaction { get; set; }
    }
}
