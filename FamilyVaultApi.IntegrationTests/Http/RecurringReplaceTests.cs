using System.Net;
using System.Net.Http.Json;
using FamilyVaultApi.Data;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Models.Internal.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FamilyVaultApi.IntegrationTests.Http.RecurringApi;

namespace FamilyVaultApi.IntegrationTests.Http
{
    public sealed record ReplaceResultData(RecurringData? Ended, RecurringData Current, int CorrectedCount);

    // POST /api/recurring-transaction/{id}/replace, com o relógio real: as datas são relativas a hoje
    public class RecurringReplaceTests : IClassFixture<RecurringApiFixture>
    {
        private static DateTime Today => DateTime.UtcNow.Date;
        private static DateTime MonthStart(int offset) => new DateTime(Today.Year, Today.Month, 1).AddMonths(offset);
        private static string Iso(DateTime date) => date.ToString("yyyy-MM-dd");

        private readonly RecurringApiFixture _api;

        public RecurringReplaceTests(RecurringApiFixture api) => _api = api;

        private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..30];

        private static Task<HttpResponseMessage> ReplaceAsync(HttpClient client, int id, string effectiveDate, decimal amount,
            string? description = null, string? endDate = null) =>
            client.PostAsJsonAsync($"/api/recurring-transaction/{id}/replace", new { effectiveDate, amount, description, endDate });

        private static async Task<ReplaceResultData> ReplaceOkAsync(HttpClient client, int id, string effectiveDate, decimal amount,
            string? description = null, string? endDate = null)
        {
            var response = await ReplaceAsync(client, id, effectiveDate, amount, description, endDate);
            response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            return (await response.ReadEnvelopeAsync<ReplaceResultData>()).Data!;
        }

        private async Task<T> WithDbAsync<T>(Func<DatabaseContext, Task<T>> action)
        {
            using var scope = _api.Factory.Services.CreateScope();
            return await action(scope.ServiceProvider.GetRequiredService<DatabaseContext>());
        }

        private Task<List<Transaction>> TransactionsOfAsync(int recurringId) =>
            WithDbAsync(c => c.Transactions.AsNoTracking().Where(t => t.RecurringTransactionId == recurringId).OrderBy(t => t.TransactionDate).ToListAsync());

        // Todas as transações de uma descrição (a da antiga e a da nova são iguais), liguem a quem ligarem
        private Task<List<Transaction>> ByDescriptionAsync(string userId, string description) =>
            WithDbAsync(c => c.Transactions.AsNoTracking().Where(t => t.UserId == userId && t.Description == description).OrderBy(t => t.TransactionDate).ToListAsync());

        private async Task<(string UserId, HttpClient Client, RecurringData Recurring, string Description)> SeededAsync(
            int startMonthOffset, int dayValue = 5, string? endDate = null, decimal amount = 100m)
        {
            var (userId, user) = await _api.NewUserClientAsync();
            var description = Unique("Salario");
            var recurring = await CreateAsync(user, description, Iso(MonthStart(startMonthOffset)), dayValue: dayValue, amount: amount, endDate: endDate);
            return (userId, user, recurring, description);
        }

        private static int DueThisMonth(int dayValue) => Today.Day >= dayValue ? 1 : 0;

        [Fact]
        public async Task Replace_WithPastDateAfterStart_ShouldSplitMoveLaterOccurrencesAndKeepTheEarlierOnes()
        {
            var (userId, user, old, description) = await SeededAsync(-6);
            var before = await TransactionsOfAsync(old.RecurringTransactionId);
            before.Should().HaveCount(6 + DueThisMonth(5));
            var effective = MonthStart(-2);
            var expectedMoved = 2 + DueThisMonth(5);

            var result = await ReplaceOkAsync(user, old.RecurringTransactionId, Iso(effective), 250m);

            result.CorrectedCount.Should().Be(expectedMoved);
            result.Ended!.RecurringTransactionId.Should().Be(old.RecurringTransactionId);
            result.Ended.Status.Should().Be("Ended");
            result.Ended.EndDate.Day().Should().Be(Iso(effective.AddDays(-1)));
            result.Ended.NextOccurrenceDate.Should().BeNull();
            result.Current.RecurringTransactionId.Should().NotBe(old.RecurringTransactionId);
            result.Current.Status.Should().Be("Active");
            result.Current.StartDate.Day().Should().Be(Iso(effective));
            result.Current.Amount.Should().Be(250m);
            result.Current.Description.Should().Be(description);
            result.Current.Currency.Should().Be("BRL");
            result.Current.EndDate.Should().BeNull();

            var oldTx = await TransactionsOfAsync(old.RecurringTransactionId);
            var newTx = await TransactionsOfAsync(result.Current.RecurringTransactionId);
            oldTx.Should().HaveCount(4).And.OnlyContain(t => t.Amount == 100m && t.TransactionDate < effective);
            newTx.Should().HaveCount(expectedMoved).And.OnlyContain(t => t.Amount == 250m && t.Currency == "BRL" && t.TransactionDate >= effective && t.Description == description);
            // a mesma transação (data e descrição ficam): ids vêm da antiga
            newTx.Select(t => t.TransactionId).Should().BeSubsetOf(before.Select(t => t.TransactionId));
            // sem duplicata: nenhuma data aparece duas vezes
            var all = await ByDescriptionAsync(userId, description);
            all.Should().HaveCount(before.Count);
            all.Select(t => t.TransactionDate.Date).Should().OnlyHaveUniqueItems();
            // a ocorrência acompanha a transação
            var occurrences = await WithDbAsync(c => c.RecurringOccurrences.AsNoTracking()
                .Where(o => o.RecurringTransactionId == result.Current.RecurringTransactionId).ToListAsync());
            occurrences.Select(o => o.TransactionId).Should().BeEquivalentTo(newTx.Select(t => (int?)t.TransactionId));
        }

        [Fact]
        public async Task Replace_WithEndDateOnTheOldOne_ShouldCarryItToTheNewUnlessOneIsSent()
        {
            var end = Iso(Today.AddMonths(6));
            var (_, user, old, _) = await SeededAsync(-3, endDate: end);
            var inherited = await ReplaceOkAsync(user, old.RecurringTransactionId, Iso(MonthStart(-1)), 120m);
            inherited.Current.EndDate.Day().Should().Be(end);

            var (_, user2, old2, _) = await SeededAsync(-3, endDate: end);
            var newEnd = Iso(Today.AddMonths(3));
            var sent = await ReplaceOkAsync(user2, old2.RecurringTransactionId, Iso(MonthStart(-1)), 120m, "Novo nome", newEnd);
            sent.Current.EndDate.Day().Should().Be(newEnd);
            sent.Current.Description.Should().Be("Novo nome");
        }

        [Fact]
        public async Task Replace_WithDateInTheMonthButAfterTheOccurrenceDay_ShouldLeaveThatMonthWithTheOldOne()
        {
            var (_, user, old, _) = await SeededAsync(-3);
            var lastMonth = MonthStart(-1);
            var effective = lastMonth.AddDays(14); // dia 15; a ocorrência é no dia 5

            var result = await ReplaceOkAsync(user, old.RecurringTransactionId, Iso(effective), 250m);

            result.CorrectedCount.Should().Be(DueThisMonth(5));
            var oldTx = await TransactionsOfAsync(old.RecurringTransactionId);
            oldTx.Should().Contain(t => t.TransactionDate.Date == lastMonth.AddDays(4) && t.Amount == 100m);
            oldTx.Should().OnlyContain(t => t.TransactionDate < effective && t.Amount == 100m);
            (await TransactionsOfAsync(result.Current.RecurringTransactionId)).Should().OnlyContain(t => t.Amount == 250m && t.TransactionDate >= effective);
        }

        [Fact]
        public async Task Replace_WithANewDayAfterTheDateInAMonthTheOldOneCovered_ShouldNotGenerateThatMonthAgain()
        {
            var (userId, user, old, description) = await SeededAsync(-3);
            var lastMonth = MonthStart(-1);
            var effective = lastMonth.AddDays(9); // dia 10; a antiga já lançou o dia 5 desse mês e a nova é dia 20

            var response = await user.PostAsJsonAsync($"/api/recurring-transaction/{old.RecurringTransactionId}/replace",
                new { effectiveDate = Iso(effective), amount = 250m, dayRule = "FixedDay", dayValue = 20 });
            response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

            var all = await ByDescriptionAsync(userId, description);
            all.Where(t => t.TransactionDate.Year == lastMonth.Year && t.TransactionDate.Month == lastMonth.Month)
                .Should().ContainSingle().Which.Amount.Should().Be(100m);
        }

        [Fact]
        public async Task Replace_WithFutureDate_ShouldKeepTheOldActiveUntilTheEveAndCorrectNothing()
        {
            var (_, user, old, _) = await SeededAsync(-2);
            var before = await TransactionsOfAsync(old.RecurringTransactionId);
            var effective = Today.AddDays(40);

            var result = await ReplaceOkAsync(user, old.RecurringTransactionId, Iso(effective), 250m);

            result.CorrectedCount.Should().Be(0);
            result.Ended!.Status.Should().Be("Active");
            result.Ended.EndDate.Day().Should().Be(Iso(effective.AddDays(-1)));
            result.Current.Status.Should().Be("Active");
            result.Current.StartDate.Day().Should().Be(Iso(effective));
            result.Current.NextOccurrenceDate.Should().NotBeNull();
            (await TransactionsOfAsync(result.Current.RecurringTransactionId)).Should().BeEmpty();
            var after = await TransactionsOfAsync(old.RecurringTransactionId);
            after.Should().HaveCount(before.Count).And.OnlyContain(t => t.Amount == 100m);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-10)]
        public async Task Replace_WithDateOnOrBeforeStart_ShouldCorrectTheOwnRecurringAndAllItsTransactions(int daysFromStart)
        {
            var (_, user, old, _) = await SeededAsync(-3);
            var before = await TransactionsOfAsync(old.RecurringTransactionId);
            before.Should().NotBeEmpty();

            var result = await ReplaceOkAsync(user, old.RecurringTransactionId, Iso(MonthStart(-3).AddDays(daysFromStart)), 333m);

            result.Ended.Should().BeNull();
            result.Current.RecurringTransactionId.Should().Be(old.RecurringTransactionId);
            result.Current.Amount.Should().Be(333m);
            result.Current.Status.Should().Be("Active");
            result.CorrectedCount.Should().Be(before.Count);
            var after = await TransactionsOfAsync(old.RecurringTransactionId);
            after.Should().HaveCount(before.Count).And.OnlyContain(t => t.Amount == 333m);
            (await GetAsync(user, old.RecurringTransactionId)).Amount.Should().Be(333m);
        }

        [Fact]
        public async Task Replace_WhenAGeneratedTransactionWasDeleted_ShouldMoveTheOccurrenceWithoutRecreatingIt()
        {
            var (userId, user, old, description) = await SeededAsync(-4);
            var effective = MonthStart(-2);
            var lastMonthTx = (await TransactionsOfAsync(old.RecurringTransactionId)).Single(t => t.TransactionDate.Date == MonthStart(-1).AddDays(4));
            (await user.DeleteAsync($"/api/transaction/{lastMonthTx.TransactionId}")).IsSuccessStatusCode.Should().BeTrue();
            var survivors = await TransactionsOfAsync(old.RecurringTransactionId);

            var result = await ReplaceOkAsync(user, old.RecurringTransactionId, Iso(effective), 250m);

            var expectedMoved = survivors.Count(t => t.TransactionDate >= effective);
            result.CorrectedCount.Should().Be(expectedMoved);
            var period = MonthStart(-1).ToString("yyyy-MM");
            var occurrence = await WithDbAsync(c => c.RecurringOccurrences.AsNoTracking()
                .SingleAsync(o => o.RecurringTransactionId == result.Current.RecurringTransactionId && o.Period == period));
            occurrence.TransactionId.Should().BeNull();
            (await ByDescriptionAsync(userId, description)).Should().HaveCount(survivors.Count);
            (await ByDescriptionAsync(userId, description)).Should().NotContain(t => t.TransactionDate.Date == MonthStart(-1).AddDays(4));
        }

        [Fact]
        public async Task Replace_WhenPaused_ShouldReturn409()
        {
            var (_, user, old, _) = await SeededAsync(1);
            (await user.PostAsync($"/api/recurring-transaction/{old.RecurringTransactionId}/pause", null)).StatusCode.Should().Be(HttpStatusCode.OK);

            (await ReplaceAsync(user, old.RecurringTransactionId, Iso(Today.AddDays(40)), 200m)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        [Fact]
        public async Task Replace_WhenEnded_ShouldReturn409()
        {
            var (_, user, old, _) = await SeededAsync(1);
            await WithDbAsync(async c =>
            {
                var entity = await c.RecurringTransactions.SingleAsync(r => r.RecurringTransactionId == old.RecurringTransactionId);
                entity.Status = RecurringStatus.Ended;
                entity.NextOccurrenceDate = null;
                await c.SaveChangesAsync();
                return 0;
            });

            (await ReplaceAsync(user, old.RecurringTransactionId, Iso(Today.AddDays(40)), 200m)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        [Fact]
        public async Task Replace_WithDateAfterTheEndDate_ShouldReturn400()
        {
            var (_, user, old, _) = await SeededAsync(1, endDate: Iso(Today.AddDays(60)));

            var response = await ReplaceAsync(user, old.RecurringTransactionId, Iso(Today.AddDays(70)), 200m);

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await GetAsync(user, old.RecurringTransactionId)).Status.Should().Be("Active");
        }

        [Fact]
        public async Task Replace_SplittingWithDateMoreThan12MonthsAgo_ShouldReturn400()
        {
            var (_, user, old, _) = await SeededAsync(1);
            await WithDbAsync(async c =>
            {
                var entity = await c.RecurringTransactions.SingleAsync(r => r.RecurringTransactionId == old.RecurringTransactionId);
                entity.StartDate = DateOnly.FromDateTime(Today.AddMonths(-14));
                await c.SaveChangesAsync();
                return 0;
            });

            var response = await ReplaceAsync(user, old.RecurringTransactionId, Iso(Today.AddMonths(-13)), 200m);

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Fact]
        public async Task Replace_OfAnotherUser_ShouldReturn403AndChangeNothing()
        {
            var (_, _, old, _) = await SeededAsync(1);
            var (_, other) = await _api.NewUserClientAsync();

            (await ReplaceAsync(other, old.RecurringTransactionId, Iso(Today.AddDays(40)), 200m)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

            var admin = await _api.AdminClientAsync();
            (await GetAsync(admin, old.RecurringTransactionId)).Amount.Should().Be(100m);
        }

        [Fact]
        public async Task Replace_WhenItDoesNotExist_ShouldReturn404()
        {
            var (_, user) = await _api.NewUserClientAsync();

            (await ReplaceAsync(user, 99999999, Iso(Today.AddDays(40)), 200m)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        [Fact]
        public async Task Replace_WithoutToken_ShouldReturn401()
        {
            (await _api.AnonymousClient().PostAsJsonAsync("/api/recurring-transaction/1/replace", new { effectiveDate = "2026-12-10", amount = 1m }))
                .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }
}
