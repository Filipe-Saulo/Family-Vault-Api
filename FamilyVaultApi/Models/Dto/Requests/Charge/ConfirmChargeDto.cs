using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;

namespace FamilyVaultApi.Models.Dto.Requests.Charge
{
    public class ConfirmChargeDto
    {
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.DescriptionRequired))]
        [StringLength(500, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.DescriptionMax500))]
        public string Description { get; set; }
        [Range(typeof(decimal), "0.01", "999999999", ParseLimitsInInvariantCulture = true, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.AmountRange))]
        public decimal Amount { get; set; }
        // Moeda do Amount: a do usuário = já convertido; ausente ou a da conta = valor original (o servidor converte)
        public string? Currency { get; set; }
        [Required(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.DueDateRequired))]
        public DateTime? DueDate { get; set; }
        // Exatamente um dos dois (conferido no serviço): uma categoria existente ou o nome de uma nova
        [Range(1, int.MaxValue, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.CategoryRequired))]
        public int? CategoryId { get; set; }
        [StringLength(255, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.DescriptionMax255))]
        public string? NewCategoryName { get; set; }
    }
}
