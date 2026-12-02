using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace FamilyVaultApi.Models.Dto.Requests.Transaction
{
    public class CreateTransactionDto
    {
        [StringLength(450, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.UserIdMax450))]
        public string? UserId { get; set; }
        [Range(1, int.MaxValue, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.CategoryRequired))]
        public int CategoryId { get; set; }
        [Range(1, int.MaxValue, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.TransactionTypeRequired))]
        public int TransactionTypeId { get; set; }
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.DescriptionRequired))]
        [StringLength(500, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.DescriptionMax500))]
        public string Description { get; set; }
        [Range(typeof(decimal), "0.01", "999999999", ParseLimitsInInvariantCulture = true, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.AmountRange))]
        public decimal Amount { get; set; }
        public DateTime TransactionDate { get; set; }
        // Uso interno (conta em outra moeda confirmada): o corpo da requisição não preenche estes dois
        [JsonIgnore]
        public decimal? OriginalAmount { get; set; }
        [JsonIgnore]
        public string? OriginalCurrency { get; set; }
    }
}
