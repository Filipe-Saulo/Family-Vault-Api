namespace FamilyVaultApi.Data.Entities
{
    // Cotação de referência do BCE de um dia, base EUR (EUR = 1, não é gravada)
    public class ExchangeRate
    {
        public DateTime RateDate { get; set; }
        public string Currency { get; set; } = string.Empty;
        public decimal RatePerEur { get; set; }
    }
}
