using System.Collections.Concurrent;
using System.Text;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Services.IService;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // Extrator falso: o teste diz o que devolver (ou lançar) para os arquivos que contêm um marcador
    // de texto nos bytes. Sem regra para o marcador, responde "não é conta". Nenhuma chamada real à IA.
    public class FakeChargeExtractor : IChargeExtractor
    {
        private readonly ConcurrentDictionary<string, Func<ChargeExtractionInput, ChargeExtractionResult>> _rules = new();
        private readonly List<ChargeExtractionInput> _calls = new();
        private readonly object _lock = new();

        public void Returns(string marker, ChargeExtractionResult result) =>
            _rules[marker] = _ => result;

        public void Throws(string marker, Exception exception) =>
            _rules[marker] = _ => throw exception;

        public int CallCount
        {
            get { lock (_lock) return _calls.Count; }
        }

        public int CallsFor(string marker) => Calls(marker).Count;

        public List<ChargeExtractionInput> Calls(string marker)
        {
            lock (_lock)
                return _calls.Where(c => Contains(c.Content, marker)).ToList();
        }

        public Task<ChargeExtractionResult> ExtractAsync(ChargeExtractionInput input, CancellationToken cancellationToken)
        {
            lock (_lock) _calls.Add(input);

            foreach (var (marker, rule) in _rules)
                if (Contains(input.Content, marker))
                    return Task.FromResult(rule(input));

            return Task.FromResult(new ChargeExtractionResult { IsCharge = false });
        }

        // Nova sugestão de categoria: o teste define a resposta; sem regra, nenhuma categoria serve
        public Func<ChargeCategorySuggestionInput, IReadOnlyDictionary<int, ChargeCategorySuggestion>>? SuggestCategories { get; set; }
        public List<ChargeCategorySuggestionInput> SuggestionCalls { get; } = new();

        public Task<IReadOnlyDictionary<int, ChargeCategorySuggestion>> SuggestCategoriesAsync(ChargeCategorySuggestionInput input, CancellationToken cancellationToken)
        {
            lock (_lock) SuggestionCalls.Add(input);
            return Task.FromResult(SuggestCategories?.Invoke(input)
                ?? input.Charges.ToDictionary(c => c.ChargeId, _ => new ChargeCategorySuggestion(null, null, null)));
        }

        // Nos bytes ou, num PDF real (o aberto pela senha), no conteúdo descomprimido das páginas
        private static bool Contains(byte[] content, string marker) =>
            Encoding.Latin1.GetString(content).Contains(marker, StringComparison.Ordinal)
            || (content.AsSpan().StartsWith("%PDF"u8) && TestPdfs.ReadPageContent(content).Contains(marker, StringComparison.Ordinal));
    }
}
