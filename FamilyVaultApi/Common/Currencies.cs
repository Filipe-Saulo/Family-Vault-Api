namespace FamilyVaultApi.Common
{
    // Moedas aceitas (ISO 4217, todas publicadas pelo BCE) e as casas decimais de cada uma
    public static class Currencies
    {
        public const string Default = "BRL";

        public static readonly IReadOnlyDictionary<string, int> Supported = new Dictionary<string, int>
        {
            ["BRL"] = 2,
            ["USD"] = 2,
            ["EUR"] = 2,
            ["GBP"] = 2,
            ["JPY"] = 0,
            ["CAD"] = 2,
            ["AUD"] = 2,
            ["CHF"] = 2,
            ["CNY"] = 2,
            ["MXN"] = 2
        };

        // Sem diferenciar maiúsculas e ignorando espaços; devolve o código em maiúsculas
        public static bool TryNormalize(string? code, out string normalized)
        {
            normalized = code?.Trim().ToUpperInvariant() ?? string.Empty;
            return Supported.ContainsKey(normalized);
        }

        public static bool IsSupported(string? code) => TryNormalize(code, out _);

        public static int Decimals(string code) =>
            TryNormalize(code, out var normalized) ? Supported[normalized] : Supported[Default];

        // Valor com mais casas do que a moeda permite (JPY não tem centavos)
        public static bool HasValidDecimals(decimal amount, string currency) =>
            Math.Round(amount, Decimals(currency), MidpointRounding.AwayFromZero) == amount;

        public static decimal Round(decimal amount, string currency) =>
            Math.Round(amount, Decimals(currency), MidpointRounding.AwayFromZero);
    }
}
