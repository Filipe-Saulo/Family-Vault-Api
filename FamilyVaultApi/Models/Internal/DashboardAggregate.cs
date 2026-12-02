using FamilyVaultApi.Models.Internal.Enums;

namespace FamilyVaultApi.Models.Internal
{
    // Total das transações de um (data, moeda, categoria, tipo): o painel converte cada grupo, não cada linha
    public record DashboardAggregate(DateTime Date, string Currency, int CategoryId, string CategoryDescription,
        int TransactionTypeId, TransactionTypeCode TransactionTypeCode, string TransactionTypeName, decimal Total);
}
