namespace FamilyVaultApi.Models.Internal.Enums
{
    public enum RecurringGenerationResult
    {
        // Criou a transação do mês e avançou a recorrência
        Generated,
        // O mês já tinha ocorrência (outra réplica, reinício, mudança de regra): só avançou, sem criar nada
        Skipped,
        // Outra réplica ou uma edição já mexeu na recorrência: nada foi gravado
        Stale
    }
}
