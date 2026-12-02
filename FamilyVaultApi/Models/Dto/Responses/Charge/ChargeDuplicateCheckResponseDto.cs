namespace FamilyVaultApi.Models.Dto.Responses.Charge
{
    public class ChargeDuplicateCheckResponseDto
    {
        public List<ChargeDuplicateMatchDto> Matches { get; set; } = new();
    }

    public class ChargeDuplicateMatchDto
    {
        // Transaction ou Charge
        public string Kind { get; set; }
        public int Id { get; set; }
        public string? Description { get; set; }
        public decimal Amount { get; set; }
        public string Currency { get; set; } = Common.Currencies.Default;
        public DateTime Date { get; set; }
    }
}
