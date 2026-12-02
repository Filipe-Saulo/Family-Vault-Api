using FamilyVaultApi.Data.Entities;

namespace FamilyVaultApi.Repositories.IRepository
{
    public interface IExchangeRateRepository
    {
        // A última cotação publicada até a data (inclusive); null se não há nenhuma
        Task<ExchangeRate?> GetLatestOnOrBeforeAsync(string currency, DateTime date);
        // A cotação de data mais próxima, antes ou depois; null se a moeda não tem nenhuma
        Task<ExchangeRate?> GetNearestAsync(string currency, DateTime date);
        // As cotações das moedas que cobrem as datas (de 5 dias antes da menor até a maior), para o painel resolver em memória
        Task<List<ExchangeRate>> GetRatesForDatesAsync(IReadOnlyCollection<string> currencies, IReadOnlyCollection<DateTime> dates);
        // Grava as que faltam e atualiza as que mudaram; outra réplica gravando a mesma chave ao mesmo tempo não é erro
        Task UpsertAsync(IReadOnlyCollection<ExchangeRate> rates);
    }
}
