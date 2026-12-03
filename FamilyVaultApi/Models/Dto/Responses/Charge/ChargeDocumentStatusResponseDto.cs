namespace FamilyVaultApi.Models.Dto.Responses.Charge
{
    public class ChargeDocumentStatusResponseDto
    {
        public int DocumentId { get; set; }
        public string Source { get; set; } = string.Empty;
        public string? Sender { get; set; }
        public DateTime ReceivedAt { get; set; }
        // Processing, Charge, NotACharge, Duplicate, Failed ou PasswordRequired
        public string State { get; set; } = string.Empty;
        // Só no Charge
        public int? ChargeId { get; set; }
        public string? ChargeStatus { get; set; }
        // Só no Failed e no PasswordRequired
        public string? FailureReason { get; set; }
        // Só no PasswordRequired: senhas que ainda podem ser tentadas
        public int? PasswordAttemptsRemaining { get; set; }
    }
}
