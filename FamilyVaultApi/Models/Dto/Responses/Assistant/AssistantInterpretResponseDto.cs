using FamilyVaultApi.Models.Internal.Enums;
using System.Text.Json.Serialization;

namespace FamilyVaultApi.Models.Dto.Responses.Assistant
{
    public class AssistantInterpretResponseDto
    {
        public List<AssistantItemResponseDto> Items { get; set; } = [];
        // Trecho da fala que não virou lançamento; nulo se tudo virou
        public string? Unrecognized { get; set; }
    }

    // Proposta para o usuário confirmar; nada disto foi gravado
    public class AssistantItemResponseDto
    {
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public AssistantItemKind Kind { get; set; }
        // 1 despesa, 2 receita
        public int TransactionTypeCode { get; set; }
        // Na moeda do usuário
        public decimal Amount { get; set; }
        public decimal? OriginalAmount { get; set; }
        public string? OriginalCurrency { get; set; }
        public string Description { get; set; } = string.Empty;
        public int? CategoryId { get; set; }
        public string? NewCategoryName { get; set; }
        // Transaction
        public DateOnly? Date { get; set; }
        // Recurring
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public DayRule? DayRule { get; set; }
        public int? DayValue { get; set; }
        public DateOnly? StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        // Recurring com categoria: a recorrente ativa do usuário na mesma categoria e tipo; nulo se não houver
        public AssistantExistingRecurringDto? ExistingRecurring { get; set; }
    }

    public class AssistantExistingRecurringDto
    {
        public int RecurringTransactionId { get; set; }
        public string Description { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Currency { get; set; } = string.Empty;
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public DayRule DayRule { get; set; }
        public int DayValue { get; set; }
        public DateOnly StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        public DateOnly? NextOccurrenceDate { get; set; }
    }
}
