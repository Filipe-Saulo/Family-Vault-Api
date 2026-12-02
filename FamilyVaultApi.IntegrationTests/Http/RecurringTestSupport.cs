using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FamilyVaultApi.Data;
using FamilyVaultApi.Services.Service;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // Relógio que o teste move: o worker real roda em UTC, e a recorrência decide o dia pela data de São Paulo
    public sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _now;

        public MutableTimeProvider(DateTimeOffset now) => _now = now;

        public void Set(DateTimeOffset now) => _now = now;

        public override DateTimeOffset GetUtcNow() => _now;
    }

    // Login folgado: o teste da moeda cria um usuário logado próprio
    public class RecurringApiFixture : ApiFixture
    {
        public RecurringApiFixture() : base(new Dictionary<string, string?>
        {
            ["IpRateLimiting:GeneralRules:2:Limit"] = "1000" // post:/api/app/login
        }) { }
    }

    public sealed record RecurringData(
        int RecurringTransactionId, string UserId, int CategoryId, int TransactionTypeId, string Description,
        decimal Amount, string Currency, string DayRule, int DayValue, string StartDate, string? EndDate,
        string Status, string? NextOccurrenceDate, string? PausedReason);

    public sealed record PagedPart<T>(int TotalCount, List<T> Items);

    public sealed record GeneratedTransaction(int TransactionId, string Description, decimal Amount, string TransactionDate, int? RecurringTransactionId);

    public static class RecurringApi
    {
        // Seeds do DatabaseContext: categoria 2 é de despesa, categoria 1 é de receita; finalidade 1 despesa, 2 receita; tipo 1 despesa, 2 receita
        public const int ExpenseCategoryId = 2;
        public const int IncomeCategoryId = 1;
        public const int ExpenseType = 1;
        public const int IncomeType = 2;

        // Datas em texto yyyy-MM-dd: valem tanto para DateTime quanto para DateOnly no DTO
        public static object Body(string description, string startDate, string dayRule = "FixedDay", int dayValue = 5,
            decimal amount = 100m, string? endDate = null, int categoryId = ExpenseCategoryId, int typeId = ExpenseType, string? userId = null) => new
            {
                userId,
                categoryId,
                transactionTypeId = typeId,
                description,
                amount,
                dayRule,
                dayValue,
                startDate,
                endDate
            };

        public static async Task<RecurringData> CreateAsync(HttpClient client, string description, string startDate,
            string dayRule = "FixedDay", int dayValue = 5, decimal amount = 100m, string? endDate = null,
            int categoryId = ExpenseCategoryId, int typeId = ExpenseType, string? userId = null)
        {
            var response = await client.PostAsJsonAsync("/api/recurring-transaction",
                Body(description, startDate, dayRule, dayValue, amount, endDate, categoryId, typeId, userId));
            response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
            return (await response.ReadEnvelopeAsync<RecurringData>()).Data!;
        }

        public static async Task<RecurringData> GetAsync(HttpClient client, int id)
        {
            var response = await client.GetAsync($"/api/recurring-transaction/{id}");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.ReadEnvelopeAsync<RecurringData>()).Data!;
        }

        // Filtra pela descrição (única por teste): o usuário compartilhado passa de 100 transações
        public static async Task<List<GeneratedTransaction>> GeneratedAsync(HttpClient client, int recurringId)
        {
            var description = (await GetAsync(client, recurringId)).Description;
            var response = await client.GetAsync($"/api/transaction?PageSize=100&Description={Uri.EscapeDataString(description)}");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var page = (await response.ReadEnvelopeAsync<PagedPart<GeneratedTransaction>>()).Data!;
            page.TotalCount.Should().Be(page.Items.Count);
            return page.Items.Where(t => t.RecurringTransactionId == recurringId).OrderBy(t => t.TransactionDate).ToList();
        }

        public static string Day(this string? isoDateTime) => isoDateTime is null ? "" : isoDateTime[..10];
    }

    // Segunda API (mesmo banco em memória) com o relógio trocado, para o processor andar no tempo.
    // Os clientes dos usuários são religados a ela copiando o token.
    public sealed class RecurringClockHost : IDisposable
    {
        public static readonly DateTimeOffset Start = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

        private readonly WebApplicationFactory<Program> _factory;

        public MutableTimeProvider Clock { get; }

        public RecurringClockHost(ApiFixture api, DateTimeOffset? start = null)
        {
            Clock = new MutableTimeProvider(start ?? Start);
            _factory = api.Factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(Clock);
            }));
        }

        public HttpClient Rebind(HttpClient original)
        {
            var client = _factory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", original.DefaultRequestHeaders.Authorization!.Parameter);
            return client;
        }

        public void At(int year, int month, int day, int hourUtc = 12) =>
            Clock.Set(new DateTimeOffset(year, month, day, hourUtc, 0, 0, TimeSpan.Zero));

        // Um tick do worker: o processor num scope, como o ChargeProcessingWorker faz
        public async Task ProcessAsync()
        {
            using var scope = _factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<RecurringTransactionProcessor>().ProcessDueAsync(CancellationToken.None);
        }

        public async Task WithContextAsync(Func<DatabaseContext, Task> action)
        {
            using var scope = _factory.Services.CreateScope();
            await action(scope.ServiceProvider.GetRequiredService<DatabaseContext>());
        }

        public void Dispose() => _factory.Dispose();
    }
}
