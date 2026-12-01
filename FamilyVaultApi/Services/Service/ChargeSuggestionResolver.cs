using FamilyVaultApi.Mcp;
using FamilyVaultApi.Models.Internal;

namespace FamilyVaultApi.Services.Service
{
    // Valida a categoria que a IA propõe para uma conta: id fora da lista é descartado e nome novo igual (trim, sem
    // diferenciar maiúsculas) a uma categoria de despesa do usuário vira o id dela
    public static class ChargeSuggestionResolver
    {
        public const int MaxNameLength = 255;

        // null = nenhuma sugestão válida (sem id e sem nome)
        public static ChargeCategorySuggestion? Resolve(int? categoryId, string? namePt, string? nameEn, IReadOnlyList<ChargeCategoryOption> categories)
        {
            if (categoryId is int id && categories.Any(c => c.Id == id))
                return new ChargeCategorySuggestion(id, null, null);

            // O nome vem da IA lendo documento de terceiros e vira nome de categoria: sem controle, bidi nem quebra de linha
            var pt = ChargeValidator.NormalizeText(FamilyVaultTools.Untrusted(namePt, MaxNameLength), MaxNameLength);
            var en = ChargeValidator.NormalizeText(FamilyVaultTools.Untrusted(nameEn, MaxNameLength), MaxNameLength);
            pt ??= en;
            if (pt == null)
                return null;

            var existing = categories.FirstOrDefault(c => SameName(c.Name, pt))
                ?? (en == null ? null : categories.FirstOrDefault(c => SameName(c.Name, en)));
            if (existing != null)
                return new ChargeCategorySuggestion(existing.Id, null, null);

            return new ChargeCategorySuggestion(null, pt, en);
        }

        private static bool SameName(string a, string b) =>
            string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
