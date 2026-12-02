using FamilyVaultApi.Common;
using FamilyVaultApi.Models.Dto.Requests.Dashboard;
using FamilyVaultApi.Models.Dto.Responses.Dashboard;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Services.IService;
using System.Security.Claims;

namespace FamilyVaultApi.Services.Service
{
    public class DashboardService : IDashboardService
    {
        private readonly IDashboardRepository _repository;
        private readonly IExchangeRateService _exchangeRateService;

        public DashboardService(IDashboardRepository repository, IExchangeRateService exchangeRateService)
        {
            _repository = repository;
            _exchangeRateService = exchangeRateService;
        }

        public async Task<DashboardSummaryDto> GetSummaryAsync(DashboardQueryRequestDto query, ClaimsPrincipal userClaims)
        {
            query ??= new DashboardQueryRequestDto();

            // A conta demo é Administrator, mas só enxerga os usuários da demo
            query.DemoOnly = userClaims.IsDemo();

            var isAdmin = userClaims.IsInRole("Administrator");
            if (!isAdmin)
            {
                query.UserId = userClaims.FindFirst("uid")?.Value;
            }

            // Moeda alvo: a do usuário do painel; Administrator sem filtro de usuário soma tudo em BRL
            var target = string.IsNullOrWhiteSpace(query.UserId)
                ? Currencies.Default
                : await _repository.GetUserCurrencyAsync(query.UserId);

            if (!query.StartDate.HasValue && !query.EndDate.HasValue)
            {
                var (startOfMonth, endOfMonth) = GetCurrentMonthRange();
                query.StartDate = startOfMonth;
                query.EndDate = endOfMonth;
            }

            var aggregates = await _repository.GetAggregatesAsync(query);

            // Cada grupo (data, moeda) é convertido pela cotação da data dele; arredonda só no fim
            var batch = await _exchangeRateService.GetBatchAsync(target, aggregates.Select(a => (a.Date, a.Currency)), CancellationToken.None);

            var approximate = false;
            var converted = new List<(DashboardAggregate Aggregate, decimal Value)>();
            foreach (var aggregate in aggregates)
            {
                if (!batch.TryGetRate(aggregate.Currency, aggregate.Date, out var rate))
                {
                    // Sem cotação nenhuma: fica de fora do total
                    approximate = true;
                    continue;
                }

                approximate |= rate.Approximate;
                converted.Add((aggregate, aggregate.Total * rate.Rate));
            }

            var expenseRaw = converted.Where(x => x.Aggregate.TransactionTypeCode == TransactionTypeCode.Expense).Sum(x => x.Value);
            var incomeRaw = converted.Where(x => x.Aggregate.TransactionTypeCode == TransactionTypeCode.Income).Sum(x => x.Value);

            var byCategory = converted
                .GroupBy(x => new { x.Aggregate.CategoryId, x.Aggregate.CategoryDescription, x.Aggregate.TransactionTypeId, x.Aggregate.TransactionTypeCode, x.Aggregate.TransactionTypeName })
                .Select(g => new CategorySummaryItemDto
                {
                    CategoryId = g.Key.CategoryId,
                    CategoryDescription = g.Key.CategoryDescription,
                    TransactionTypeId = g.Key.TransactionTypeId,
                    TransactionTypeCode = g.Key.TransactionTypeCode,
                    TransactionTypeName = g.Key.TransactionTypeName,
                    Total = Currencies.Round(g.Sum(x => x.Value), target)
                })
                .OrderByDescending(x => x.Total)
                .ToList();

            return new DashboardSummaryDto
            {
                TotalIncome = Currencies.Round(incomeRaw, target),
                TotalExpense = Currencies.Round(expenseRaw, target),
                Balance = Currencies.Round(incomeRaw - expenseRaw, target),
                ByCategory = byCategory,
                Currency = target,
                Approximate = approximate
            };
        }

        private static (DateOnly Start, DateOnly End) GetCurrentMonthRange()
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var start = new DateOnly(today.Year, today.Month, 1);
            var end = start.AddMonths(1).AddDays(-1);
            return (start, end);
        }
    }
}
