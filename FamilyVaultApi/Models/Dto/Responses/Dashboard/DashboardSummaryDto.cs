namespace FamilyVaultApi.Models.Dto.Responses.Dashboard
{
    public class DashboardSummaryDto
    {
        public decimal TotalIncome { get; set; }
        public decimal TotalExpense { get; set; }
        public decimal Balance { get; set; }
        public List<CategorySummaryItemDto> ByCategory { get; set; } = new();
        // Moeda em que os valores estão (a do usuário; Administrator sem filtro de usuário = BRL)
        public string Currency { get; set; } = Common.Currencies.Default;
        // Alguma cotação não é a da data da transação, ou uma transação ficou de fora por falta de cotação
        public bool Approximate { get; set; }
    }
}
