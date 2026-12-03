using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Resources;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace FamilyVaultApi.Models.Dto.Requests.RecurringTransaction
{
    // Atualização de valor a partir de uma data; o que não vier é copiado da recorrente atual
    public class ReplaceRecurringTransactionDto
    {
        public DateOnly EffectiveDate { get; set; }
        [Range(typeof(decimal), "0.01", "999999999", ParseLimitsInInvariantCulture = true, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.AmountRange))]
        public decimal Amount { get; set; }
        [StringLength(500, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.DescriptionMax500))]
        public string? Description { get; set; }
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public DayRule? DayRule { get; set; }
        [Range(1, 31, ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = nameof(Messages.RecurringDayValueInvalid))]
        public int? DayValue { get; set; }
        public DateOnly? EndDate { get; set; }
    }
}
