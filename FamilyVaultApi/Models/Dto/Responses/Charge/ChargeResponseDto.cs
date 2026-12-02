namespace FamilyVaultApi.Models.Dto.Responses.Charge
{
    public class ChargeResponseDto
    {
        public int ChargeId { get; set; }
        public int DocumentId { get; set; }
        public string Source { get; set; }
        public string? Issuer { get; set; }
        public string? Description { get; set; }
        public decimal? Amount { get; set; }
        // Moeda lida no documento (boleto é sempre BRL)
        public string Currency { get; set; } = Common.Currencies.Default;
        // Moeda da conta diferente da do usuário: o valor convertido (cotação do vencimento, ou a mais recente se futuro) e a moeda dele
        public decimal? ConvertedAmount { get; set; }
        public string? UserCurrency { get; set; }
        public DateTime? DueDate { get; set; }
        public string? Barcode { get; set; }
        public int? SuggestedCategoryId { get; set; }
        // Categoria nova sugerida (sem SuggestedCategoryId), no idioma da requisição
        public string? SuggestedNewCategoryName { get; set; }
        public int? PossibleDuplicateTransactionId { get; set; }
        public int? PossibleDuplicateChargeId { get; set; }
        public string Status { get; set; }
        // Document, EmailBody (lida do corpo do e-mail) ou Manual
        public string ExtractionSource { get; set; }
        public int? TransactionId { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
