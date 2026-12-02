namespace FamilyVaultApi.Models.Internal
{
    // Despesa ou outra conta pendente do mesmo usuário, valor e mês de vencimento; o nome é comparado em memória
    public record ChargeDuplicateCandidate(string Kind, int Id, string? Description, string? Issuer, decimal Amount, DateTime Date, string Currency);
}
