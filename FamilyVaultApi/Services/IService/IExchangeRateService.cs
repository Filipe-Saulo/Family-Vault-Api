using FamilyVaultApi.Models.Internal;

namespace FamilyVaultApi.Services.IService
{
    public interface IExchangeRateService
    {
        // Taxa para converter de uma moeda para outra na data; null só quando não há cotação nenhuma no banco nem na fonte
        Task<ExchangeRateResult?> GetRateAsync(string from, string to, DateTime date, CancellationToken ct);

        // As taxas de várias (data, moeda) para a moeda alvo, numa ida ao cache; par sem cotação nenhuma fica de fora
        Task<ConvertBatch> GetBatchAsync(string to, IEnumerable<(DateTime Date, string Currency)> pairs, CancellationToken ct);
    }
}
