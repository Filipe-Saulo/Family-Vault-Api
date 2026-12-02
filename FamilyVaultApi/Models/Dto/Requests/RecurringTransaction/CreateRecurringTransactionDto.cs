using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace FamilyVaultApi.Models.Dto.Requests.RecurringTransaction
{
    public class CreateRecurringTransactionDto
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
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public DayRule DayRule { get; set; }
        // FixedDay 1 a 31; BusinessDay 1 a 20 (o service confere conforme a regra)
        [Range(1, 31, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.RecurringDayValueInvalid))]
        public int DayValue { get; set; }
        public DateOnly StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
    }
}
