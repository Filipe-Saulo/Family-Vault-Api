using FamilyVaultApi.Models.Dto.Responses.Category;
using FamilyVaultApi.Models.Dto.Responses.TransactionType;

namespace FamilyVaultApi.Models.Dto.Responses.TransactionResponse
{
    public class TransactionResponseDto
    {
        public int TransactionId { get; set; }
        public string Description { get; set; }
        public decimal Amount { get; set; }
        // Moeda do Amount (a do dono quando a transação nasceu)
        public string Currency { get; set; } = Common.Currencies.Default;
        // Só quando veio de conta em outra moeda: o valor e a moeda lidos no documento
        public decimal? OriginalAmount { get; set; }
        public string? OriginalCurrency { get; set; }
        public DateTime TransactionDate { get; set; }
        // Só quando a transação foi gerada por uma recorrência (o app mostra o selo "Recorrente")
        public int? RecurringTransactionId { get; set; }


        public string UserId { get; set; }


        public CategorySimpleDto Category { get; set; }
        public TransactionTypeSimpleDto TransactionType { get; set; }


        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }
}
