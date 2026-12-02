using System.Net;
using System.Net.Http.Json;
using FamilyVaultApi.Data;
using FamilyVaultApi.Data.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // API com a demo ligada e login folgado (um usuário logado por teste), para os testes de moeda
    public class CurrencyApiFixture : ApiFixture
    {
        public CurrencyApiFixture() : base(new Dictionary<string, string?>
        {
            ["IpRateLimiting:GeneralRules:2:Limit"] = "1000", // post:/api/app/login
            ["DemoSeed:Enabled"] = "true",
            ["DemoSeed:Email"] = DemoApiFixture.DemoEmail,
            ["DemoSeed:Password"] = DemoApiFixture.DemoPassword
        })
        { }
    }

    // Respostas como o cliente recebe (camelCase)
    public sealed record CurrencyTransactionData(
        int TransactionId, string Description, decimal Amount, string UserId, DateTime TransactionDate,
        string? Currency, decimal? OriginalAmount, string? OriginalCurrency);

    public sealed record CurrencyPagedData<T>(int TotalCount, List<T> Items);

    public sealed record CurrencyDashboardData(decimal TotalIncome, decimal TotalExpense, decimal Balance, string? Currency, bool Approximate);

    public sealed record CurrencyUserData(string UserId, string? Currency);

    public sealed record CurrencyItemData(string Code, int Decimals);

    public static class CurrencyTestSupport
    {
        // Seeds do DatabaseContext: categoria 2 é de despesa, tipo 1 é despesa
        public const int ExpenseCategoryId = 2;
        public const int ExpenseType = 1;

        // Grava as cotações do dia (base EUR; EUR = 1 não é gravada), trocando as que já existirem
        public static async Task SeedRatesAsync(FamilyVaultApiFactory factory, DateTime date, params (string Currency, decimal RatePerEur)[] rates)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
            foreach (var (currency, ratePerEur) in rates)
            {
                var existing = await db.ExchangeRates.SingleOrDefaultAsync(r => r.RateDate == date.Date && r.Currency == currency);
                if (existing != null)
                    db.ExchangeRates.Remove(existing);
                db.ExchangeRates.Add(new ExchangeRate { RateDate = date.Date, Currency = currency, RatePerEur = ratePerEur });
            }

            await db.SaveChangesAsync();
        }

        public static async Task<HttpResponseMessage> SetCurrencyAsync(HttpClient client, string currency) =>
            await client.PutAsJsonAsync("/api/user/me/currency", new { currency });

        public static async Task UseCurrencyAsync(HttpClient client, string currency)
        {
            var response = await SetCurrencyAsync(client, currency);
            response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        public static Task<HttpResponseMessage> PostTransactionAsync(HttpClient client, decimal amount, DateTime date,
            string? userId = null, object? extra = null)
        {
            var body = new Dictionary<string, object?>
            {
                ["categoryId"] = ExpenseCategoryId,
                ["transactionTypeId"] = ExpenseType,
                ["description"] = $"Despesa {Guid.NewGuid():N}",
                ["amount"] = amount,
                ["transactionDate"] = date
            };
            if (userId != null)
                body["userId"] = userId;
            if (extra != null)
                foreach (var property in extra.GetType().GetProperties())
                    body[property.Name] = property.GetValue(extra);

            return client.PostAsJsonAsync("/api/transaction", body);
        }

        public static async Task<CurrencyTransactionData> CreateTransactionAsync(HttpClient client, decimal amount, DateTime date, string? userId = null)
        {
            var response = await PostTransactionAsync(client, amount, date, userId);
            response.StatusCode.Should().Be(HttpStatusCode.Created);
            return (await response.ReadEnvelopeAsync<CurrencyTransactionData>()).Data!;
        }

        public static async Task<List<CurrencyTransactionData>> ListTransactionsAsync(HttpClient client)
        {
            var response = await client.GetAsync("/api/transaction?PageSize=100");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.ReadEnvelopeAsync<CurrencyPagedData<CurrencyTransactionData>>()).Data!.Items;
        }

        public static async Task<CurrencyDashboardData> DashboardAsync(HttpClient client, DateTime start, DateTime end, string? userId = null)
        {
            var query = $"?StartDate={start:yyyy-MM-dd}&EndDate={end:yyyy-MM-dd}" + (userId == null ? "" : $"&UserId={userId}");
            var response = await client.GetAsync("/api/dashboard/summary" + query);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.ReadEnvelopeAsync<CurrencyDashboardData>()).Data!;
        }

        public static async Task<List<ExchangeRate>> StoredRatesAsync(FamilyVaultApiFactory factory)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
            return await db.ExchangeRates.AsNoTracking().ToListAsync();
        }
    }
}
