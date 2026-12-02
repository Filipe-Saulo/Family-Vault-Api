namespace FamilyVaultApi.Data.Entities
{
    // Um mês já tratado de uma recorrência; o índice único (recorrência, período) é o que impede gerar o mês duas vezes
    public class RecurringOccurrence
    {
        public int RecurringOccurrenceId { get; set; }
        public int RecurringTransactionId { get; set; }
        // YYYY-MM
        public string Period { get; set; } = string.Empty;
        // Nulo quando a transação gerada foi apagada (e o mês não é gerado de novo)
        public int? TransactionId { get; set; }
        public DateTime CreatedAt { get; set; }

        // Navigation properties
        public virtual RecurringTransaction RecurringTransaction { get; set; } = null!;
        public virtual Transaction? Transaction { get; set; }
    }
}
