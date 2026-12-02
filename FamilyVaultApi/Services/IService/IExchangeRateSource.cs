using FamilyVaultApi.Data.Entities;

namespace FamilyVaultApi.Services.IService
{
    // Fonte externa das cotações do BCE (base EUR). Nunca lança por falha da fonte: devolve null.
    public interface IExchangeRateSource
    {
        // A cotação publicada na data (ou a última publicada antes dela: a data efetiva vem em RateDate)
        Task<IReadOnlyList<ExchangeRate>?> GetForDateAsync(DateTime date, CancellationToken cancellationToken);
        Task<IReadOnlyList<ExchangeRate>?> GetRangeAsync(DateTime start, DateTime end, CancellationToken cancellationToken);
        Task<IReadOnlyList<ExchangeRate>?> GetLatestAsync(CancellationToken cancellationToken);
    }
}
