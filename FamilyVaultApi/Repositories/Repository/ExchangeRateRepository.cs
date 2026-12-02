using FamilyVaultApi.Data;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Repositories.IRepository;
using Microsoft.EntityFrameworkCore;

namespace FamilyVaultApi.Repositories.Repository
{
    public class ExchangeRateRepository : IExchangeRateRepository
    {
        // Quanto uma cotação pode estar antes da data e ainda valer como a do dia (fim de semana e feriados)
        public const int ExactWindowDays = 5;

        private readonly DatabaseContext _context;

        public ExchangeRateRepository(DatabaseContext context)
        {
            _context = context;
        }

        public async Task<ExchangeRate?> GetLatestOnOrBeforeAsync(string currency, DateTime date)
        {
            var day = date.Date;
            return await _context.ExchangeRates
                .AsNoTracking()
                .Where(r => r.Currency == currency && r.RateDate <= day)
                .OrderByDescending(r => r.RateDate)
                .FirstOrDefaultAsync();
        }

        public async Task<ExchangeRate?> GetNearestAsync(string currency, DateTime date)
        {
            var day = date.Date;

            var before = await GetLatestOnOrBeforeAsync(currency, day);
            var after = await _context.ExchangeRates
                .AsNoTracking()
                .Where(r => r.Currency == currency && r.RateDate >= day)
                .OrderBy(r => r.RateDate)
                .FirstOrDefaultAsync();

            if (before == null) return after;
            if (after == null) return before;

            // Empate vai para a anterior: é a que existia na data
            return (after.RateDate - day) < (day - before.RateDate) ? after : before;
        }

        public async Task<List<ExchangeRate>> GetRatesForDatesAsync(IReadOnlyCollection<string> currencies, IReadOnlyCollection<DateTime> dates)
        {
            if (currencies.Count == 0 || dates.Count == 0)
                return new List<ExchangeRate>();

            var from = dates.Min().Date.AddDays(-ExactWindowDays);
            var to = dates.Max().Date;

            return await _context.ExchangeRates
                .AsNoTracking()
                .Where(r => currencies.Contains(r.Currency) && r.RateDate >= from && r.RateDate <= to)
                .ToListAsync();
        }

        public async Task UpsertAsync(IReadOnlyCollection<ExchangeRate> rates)
        {
            if (rates.Count == 0)
                return;

            var from = rates.Min(r => r.RateDate).Date;
            var to = rates.Max(r => r.RateDate).Date;
            var currencies = rates.Select(r => r.Currency).Distinct().ToList();

            var existing = await _context.ExchangeRates
                .Where(r => currencies.Contains(r.Currency) && r.RateDate >= from && r.RateDate <= to)
                .ToListAsync();

            foreach (var rate in rates)
            {
                var day = rate.RateDate.Date;
                var current = existing.FirstOrDefault(r => r.RateDate == day && r.Currency == rate.Currency);
                if (current == null)
                {
                    var entity = new ExchangeRate { RateDate = day, Currency = rate.Currency, RatePerEur = rate.RatePerEur };
                    _context.ExchangeRates.Add(entity);
                    existing.Add(entity);
                }
                else if (current.RatePerEur != rate.RatePerEur)
                {
                    current.RatePerEur = rate.RatePerEur;
                }
            }

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Outra réplica gravou a mesma data ao mesmo tempo: a cotação já está no banco
                foreach (var entry in _context.ChangeTracker.Entries<ExchangeRate>().ToList())
                    entry.State = EntityState.Detached;
            }
        }
    }
}
