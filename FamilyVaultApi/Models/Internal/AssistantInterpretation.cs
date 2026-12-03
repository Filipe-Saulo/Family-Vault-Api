namespace FamilyVaultApi.Models.Internal
{
    // Categoria do usuário que vai no prompt; Purpose é o código do propósito ("expense" ou "income")
    public record AssistantCategoryOption(int Id, string Name, string Purpose);

    public class AssistantInterpretationInput
    {
        public string Text { get; init; } = "";
        public IReadOnlyList<AssistantCategoryOption> Categories { get; init; } = [];
        // Hoje em São Paulo
        public DateOnly Today { get; init; }
        // Moeda do usuário (ISO 4217)
        public string Currency { get; init; } = "";
        // Idioma da resposta e do nome de categoria nova: "pt-BR" ou "en"
        public string Language { get; init; } = "pt-BR";
    }

    // Proposta como a IA devolve, sem validar: quem valida é o AssistantService
    public class AssistantProposal
    {
        // "Transaction" ou "Recurring"
        public string? Kind { get; init; }
        public int TransactionTypeCode { get; init; }
        // Na moeda falada (Currency); sem moeda na fala, a do usuário
        public decimal? Amount { get; init; }
        public string? Currency { get; init; }
        public string? Description { get; init; }
        public int? CategoryId { get; init; }
        public string? NewCategoryName { get; init; }
        // YYYY-MM-DD
        public string? Date { get; init; }
        // "FixedDay" ou "BusinessDay"
        public string? DayRule { get; init; }
        public int? DayValue { get; init; }
        public string? StartDate { get; init; }
        public string? EndDate { get; init; }
    }

    public class AssistantInterpretation
    {
        public IReadOnlyList<AssistantProposal> Items { get; init; } = [];
        // Trecho da fala que não virou lançamento
        public string? Unrecognized { get; init; }
    }
}
