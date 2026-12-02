namespace FamilyVaultApi.Models.Dto.Requests.User
{
    public class UpdateCurrencyDto
    {
        // ISO 4217, da lista de Common/Currencies; fora dela, 400
        public string? Currency { get; set; }
    }
}
