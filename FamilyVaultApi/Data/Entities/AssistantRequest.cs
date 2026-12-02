namespace FamilyVaultApi.Data.Entities
{
    // Uma linha por fala aceita (conta o limite diário do cadastro por voz). Sem o texto nem valores.
    public class AssistantRequest
    {
        public int AssistantRequestId { get; set; }
        public string UserId { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }

        // Navigation properties
        public virtual User User { get; set; } = null!;
    }
}
