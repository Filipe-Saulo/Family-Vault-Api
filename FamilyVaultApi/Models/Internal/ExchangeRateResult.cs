namespace FamilyVaultApi.Models.Internal
{
    // Cotação de uma moeda para outra; Approximate quando não é a da data pedida (fonte fora, data futura ou anterior à série)
    public record ExchangeRateResult(decimal Rate, bool Approximate);

    // Taxas (de cada moeda para a moeda alvo) de um conjunto de (data, moeda), resolvidas de uma vez para o painel;
    // par sem cotação nenhuma não está no lote
    public class ConvertBatch
    {
        private readonly IReadOnlyDictionary<(DateTime Date, string Currency), ExchangeRateResult> _rates;

        public ConvertBatch(string target, IReadOnlyDictionary<(DateTime Date, string Currency), ExchangeRateResult> rates)
        {
            Target = target;
            _rates = rates;
        }

        public string Target { get; }

        public bool TryGetRate(string currency, DateTime date, out ExchangeRateResult result)
        {
            if (currency == Target)
            {
                result = new ExchangeRateResult(1m, false);
                return true;
            }

            return _rates.TryGetValue((date.Date, currency), out result!);
        }
    }
}
