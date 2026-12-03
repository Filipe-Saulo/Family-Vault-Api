namespace FamilyVaultApi.Models.Internal.Enums
{
    // Por que um documento terminou Done sem gerar charge
    public enum InboundDocumentCompletionReason
    {
        // A IA concluiu que o documento não é uma conta
        NotACharge,
        // O código de barras já pertence a outra conta do usuário
        DuplicateBarcode
    }
}
