namespace FamilyVaultApi.Models.Dto.Requests.Charge
{
    // Exatamente um dos dois: a despesa existente ou a outra conta pendente
    public class UseExistingChargeDto
    {
        public int? TransactionId { get; set; }
        public int? ChargeId { get; set; }
    }
}
