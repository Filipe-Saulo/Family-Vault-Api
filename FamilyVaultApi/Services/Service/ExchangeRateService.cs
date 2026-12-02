using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Repositories.Repository;
using FamilyVaultApi.Services.IService;
using Microsoft.Extensions.Caching.Memory;

namespace FamilyVaultApi.Services.Service
{
    // Cotação do BCE, base EUR: de -> para = rate[para] / rate[de], com EUR = 1. Nunca lança por falta de cotação.
    public class ExchangeRateService : IExchangeRateService
    {
        private const string Eur = "EUR";

        private readonly IExchangeRateRepository _repository;
        private readonly IExchangeRateSource _source;
        private readonly TimeProvider _timeProvider;
        private readonly IMemoryCache _cache;

        // Fonte que falhou para uma data/faixa não é tentada de novo por este tempo (a API não fica refém de uma fonte fora do ar)
        public static readonly TimeSpan SourceFailureBackoff = TimeSpan.FromMinutes(10);

        public ExchangeRateService(IExchangeRateRepository repository, IExchangeRateSource source, TimeProvider timeProvider, IMemoryCache cache)
        {
            _cache = cache;
            _repository = repository;
            _source = source;
            _timeProvider = timeProvider;
        }

        public async Task<ExchangeRateResult?> GetRateAsync(string from, string to, DateTime date, CancellationToken ct)
        {
            if (from == to)
                return new ExchangeRateResult(1m, false);

            var (day, approximate) = ClampToToday(date);

            var fromRate = await ResolveAsync(from, day, ct);
            var toRate = await ResolveAsync(to, day, ct);
            if (fromRate == null || toRate == null)
                return null;

            return new ExchangeRateResult(toRate.Value.Rate / fromRate.Value.Rate, approximate || fromRate.Value.Approximate || toRate.Value.Approximate);
        }

        public async Task<ConvertBatch> GetBatchAsync(string to, IEnumerable<(DateTime Date, string Currency)> pairs, CancellationToken ct)
        {
            var wanted = pairs
                .Where(p => p.Currency != to)
                .Select(p => (Date: p.Date.Date, p.Currency))
                .Distinct()
                .ToList();

            var result = new Dictionary<(DateTime Date, string Currency), ExchangeRateResult>();
            if (wanted.Count == 0)
                return new ConvertBatch(to, result);

            var today = _timeProvider.GetUtcNow().UtcDateTime.Date;
            var effective = wanted.ToDictionary(w => w, w => w.Date > today ? today : w.Date);
            var dates = effective.Values.Distinct().ToList();
            var currencies = wanted.Select(w => w.Currency).Append(to).Where(c => c != Eur).Distinct().ToList();

            var rows = await _repository.GetRatesForDatesAsync(currencies, dates);

            // Datas sem cotação de alguma moeda dentro da janela: uma busca só pela faixa e o cache é lido de novo
            var gap = FindGap(rows, currencies, dates);
            if (gap != null)
            {
                var fetched = await FetchAsync($"range:{gap.Value.Start:yyyy-MM-dd}:{gap.Value.End:yyyy-MM-dd}", () => _source.GetRangeAsync(gap.Value.Start, gap.Value.End, ct));
                if (fetched is { Count: > 0 })
                {
                    await _repository.UpsertAsync(fetched);
                    rows = await _repository.GetRatesForDatesAsync(currencies, dates);
                }
            }

            foreach (var item in wanted)
            {
                var day = effective[item];
                var fromRate = await FromRowsAsync(rows, item.Currency, day);
                var toRate = await FromRowsAsync(rows, to, day);
                if (fromRate == null || toRate == null)
                    continue;

                var approximate = item.Date > today || fromRate.Value.Approximate || toRate.Value.Approximate;
                result[item] = new ExchangeRateResult(toRate.Value.Rate / fromRate.Value.Rate, approximate);
            }

            return new ConvertBatch(to, result);
        }

        // A mais recente até a data dentro da janela do cache (exata); fora dela, a mais próxima que existir (aproximada)
        private async Task<(decimal Rate, bool Approximate)?> FromRowsAsync(List<ExchangeRate> rows, string currency, DateTime day)
        {
            if (currency == Eur)
                return (1m, false);

            var latest = rows
                .Where(r => r.Currency == currency && r.RateDate <= day)
                .OrderByDescending(r => r.RateDate)
                .FirstOrDefault();

            if (latest != null && (day - latest.RateDate).TotalDays <= ExchangeRateRepository.ExactWindowDays)
                return (latest.RatePerEur, false);

            var nearest = await _repository.GetNearestAsync(currency, day);
            return nearest == null ? null : (nearest.RatePerEur, true);
        }

        private static (DateTime Start, DateTime End)? FindGap(List<ExchangeRate> rows, List<string> currencies, List<DateTime> dates)
        {
            DateTime? start = null, end = null;

            foreach (var day in dates)
            {
                var covered = currencies.All(currency => rows.Any(r =>
                    r.Currency == currency && r.RateDate <= day && (day - r.RateDate).TotalDays <= ExchangeRateRepository.ExactWindowDays));
                if (covered)
                    continue;

                start = start == null || day < start ? day : start;
                end = end == null || day > end ? day : end;
            }

            // Recua a janela para a busca trazer também o dia útil anterior à data
            return start == null ? null : (start.Value.AddDays(-ExchangeRateRepository.ExactWindowDays), end!.Value);
        }

        // Cotação de uma moeda na data: no cache a última até a data (exata se de até 5 dias antes); senão a fonte
        // (exata); fonte fora ou data anterior à série: a mais próxima do cache (aproximada)
        private async Task<(decimal Rate, bool Approximate)?> ResolveAsync(string currency, DateTime day, CancellationToken ct)
        {
            if (currency == Eur)
                return (1m, false);

            var cached = await _repository.GetLatestOnOrBeforeAsync(currency, day);
            if (cached != null && (day - cached.RateDate).TotalDays <= ExchangeRateRepository.ExactWindowDays)
                return (cached.RatePerEur, false);

            var fetched = await FetchAsync($"date:{day:yyyy-MM-dd}", () => _source.GetForDateAsync(day, ct));
            if (fetched is { Count: > 0 })
            {
                await _repository.UpsertAsync(fetched);
                var fromSource = fetched.Where(r => r.Currency == currency).OrderByDescending(r => r.RateDate).FirstOrDefault();
                if (fromSource != null)
                    return (fromSource.RatePerEur, false);
            }

            var nearest = await _repository.GetNearestAsync(currency, day);
            return nearest == null ? null : (nearest.RatePerEur, true);
        }

        // Falha da fonte (null ou vazio) fica lembrada por SourceFailureBackoff: nesse tempo devolve null sem chamar a fonte
        private async Task<IReadOnlyList<ExchangeRate>?> FetchAsync(string key, Func<Task<IReadOnlyList<ExchangeRate>?>> fetch)
        {
            var cacheKey = "fx-source-failure:" + key;
            if (_cache.TryGetValue(cacheKey, out _))
                return null;

            var result = await fetch();
            if (result is not { Count: > 0 })
                _cache.Set(cacheKey, true, SourceFailureBackoff);

            return result;
        }

        // Data futura usa a de hoje (a mais recente publicada) e a resposta é aproximada
        private (DateTime Day, bool Approximate) ClampToToday(DateTime date)
        {
            var today = _timeProvider.GetUtcNow().UtcDateTime.Date;
            return date.Date > today ? (today, true) : (date.Date, false);
        }
    }
}
