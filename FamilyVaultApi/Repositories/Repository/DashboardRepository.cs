using FamilyVaultApi.Data;
using FamilyVaultApi.Models.Dto.Requests.Dashboard;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using Microsoft.EntityFrameworkCore;

namespace FamilyVaultApi.Repositories.Repository
{
    public class DashboardRepository : IDashboardRepository
    {
        private readonly DatabaseContext _context;

        public DashboardRepository(DatabaseContext context)
        {
            _context = context;
        }

        public async Task<List<DashboardAggregate>> GetAggregatesAsync(DashboardQueryRequestDto query)
        {
            var q = _context.Transactions.AsQueryable();

            if (query.DemoOnly)
                q = q.Where(x => x.User.IsDemo);

            if (!string.IsNullOrWhiteSpace(query.UserId))
                q = q.Where(x => x.UserId == query.UserId);

            if (query.StartDate.HasValue)
            {
                var startDate = query.StartDate.Value.ToDateTime(TimeOnly.MinValue);
                q = q.Where(x => x.TransactionDate >= startDate);
            }

            if (query.EndDate.HasValue)
            {
                var endDate = query.EndDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue);
                q = q.Where(x => x.TransactionDate < endDate);
            }

            var raw = await q
                .GroupBy(x => new { x.TransactionDate, x.Currency, x.CategoryId, x.Category.Description, x.TransactionTypeId, x.TransactionType.Code, x.TransactionType.Name })
                .Select(g => new
                {
                    g.Key.TransactionDate,
                    g.Key.Currency,
                    g.Key.CategoryId,
                    g.Key.Description,
                    g.Key.TransactionTypeId,
                    g.Key.Code,
                    g.Key.Name,
                    Total = g.Sum(x => x.Amount)
                })
                .ToListAsync();

            return raw
                .Select(x => new DashboardAggregate(x.TransactionDate.Date, x.Currency, x.CategoryId, x.Description, x.TransactionTypeId,
                    Enum.Parse<TransactionTypeCode>(x.Code, true), x.Name, x.Total))
                .ToList();
        }

        public async Task<string> GetUserCurrencyAsync(string userId)
        {
            return await _context.Users
                .Where(u => u.Id == userId)
                .Select(u => u.Currency)
                .FirstOrDefaultAsync() ?? Common.Currencies.Default;
        }
    }
}
