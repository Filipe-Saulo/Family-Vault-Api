using FamilyVaultApi.Common;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Services.IService;
using System.Globalization;
using System.Text.Json;

namespace FamilyVaultApi.Services.Service
{
    // Frankfurter (api.frankfurter.dev/v1): dados do BCE, sem chave. Grava só as moedas aceitas; EUR (= 1) fica implícito.
    public class FrankfurterExchangeRateSource : IExchangeRateSource
    {
        public const string HttpClientName = "Frankfurter";

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<FrankfurterExchangeRateSource> _logger;

        public FrankfurterExchangeRateSource(IHttpClientFactory httpClientFactory, ILogger<FrankfurterExchangeRateSource> logger)
        {
            _httpClientFactory = httpClientFactory;
            _logger = logger;
        }

        public Task<IReadOnlyList<ExchangeRate>?> GetForDateAsync(DateTime date, CancellationToken cancellationToken) =>
            GetAsync($"{date:yyyy-MM-dd}?from=EUR", cancellationToken);

        public Task<IReadOnlyList<ExchangeRate>?> GetRangeAsync(DateTime start, DateTime end, CancellationToken cancellationToken) =>
            GetAsync($"{start:yyyy-MM-dd}..{end:yyyy-MM-dd}?from=EUR", cancellationToken);

        public Task<IReadOnlyList<ExchangeRate>?> GetLatestAsync(CancellationToken cancellationToken) =>
            GetAsync("latest?from=EUR", cancellationToken);

        private async Task<IReadOnlyList<ExchangeRate>?> GetAsync(string path, CancellationToken cancellationToken)
        {
            try
            {
                var client = _httpClientFactory.CreateClient(HttpClientName);
                using var response = await client.GetAsync(path, cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("A fonte de cotações respondeu {StatusCode}.", (int)response.StatusCode);
                    return null;
                }

                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                return Parse(json.RootElement);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or FormatException or InvalidOperationException)
            {
                // Timeout do HttpClient chega como TaskCanceledException; cancelamento do host segue para cima
                if (cancellationToken.IsCancellationRequested)
                    throw;

                _logger.LogWarning("Falha ao buscar as cotações: {ExceptionType}.", ex.GetType().Name);
                return null;
            }
        }

        // Dia único: {"date":"2024-01-05","rates":{"USD":1.09}}; série: {"rates":{"2024-01-02":{"USD":1.09}}}
        private static IReadOnlyList<ExchangeRate>? Parse(JsonElement root)
        {
            if (!root.TryGetProperty("rates", out var rates) || rates.ValueKind != JsonValueKind.Object)
                return null;

            var result = new List<ExchangeRate>();

            if (root.TryGetProperty("date", out var dateElement))
            {
                var date = ParseDate(dateElement.GetString());
                AddDay(result, date, rates);
            }
            else
            {
                foreach (var day in rates.EnumerateObject())
                {
                    if (day.Value.ValueKind == JsonValueKind.Object)
                        AddDay(result, ParseDate(day.Name), day.Value);
                }
            }

            return result.Count == 0 ? null : result;
        }

        private static void AddDay(List<ExchangeRate> result, DateTime date, JsonElement rates)
        {
            foreach (var rate in rates.EnumerateObject())
            {
                if (Currencies.TryNormalize(rate.Name, out var code) && code != "EUR" && rate.Value.ValueKind == JsonValueKind.Number)
                    result.Add(new ExchangeRate { RateDate = date, Currency = code, RatePerEur = rate.Value.GetDecimal() });
            }
        }

        private static DateTime ParseDate(string? value) =>
            DateTime.ParseExact(value ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
