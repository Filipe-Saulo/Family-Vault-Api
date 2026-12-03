using System.Net;
using System.Net.Http.Json;
using FamilyVaultApi.Data.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using static FamilyVaultApi.IntegrationTests.Http.RecurringApi;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // O worker fica desligado na factory: cada teste move o relógio e chama o RecurringTransactionProcessor
    // num scope, como o ChargeTests faz com o processor de contas. Os testes olham só as recorrências que criaram
    // (id próprio), porque o processor varre todas as do banco.
    public class RecurringProcessorTests : IClassFixture<ApiFixture>, IDisposable
    {
        private readonly ApiFixture _api;
        private readonly RecurringClockHost _host;

        public RecurringProcessorTests(ApiFixture api)
        {
            _api = api;
            _host = new RecurringClockHost(api);
        }

        public void Dispose() => _host.Dispose();

        private async Task<HttpClient> UserAsync(int slot = 0) => _host.Rebind((await _api.UserClientAsync(slot)).Client);

        [Fact]
        public async Task ProcessDue_RunTwiceOnTheSameDay_ShouldGenerateTheMonthOnlyOnce()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Aluguel"), "2026-12-01", dayValue: 5);
            recurring.NextOccurrenceDate.Day().Should().Be("2026-12-05");
            _host.At(2026, 12, 5);

            await _host.ProcessAsync();
            await _host.ProcessAsync();

            var generated = await GeneratedAsync(user, recurring.RecurringTransactionId);
            generated.Should().ContainSingle();
            generated[0].TransactionDate.Day().Should().Be("2026-12-05");
            generated[0].Amount.Should().Be(100m);
            (await GetAsync(user, recurring.RecurringTransactionId)).NextOccurrenceDate.Day().Should().Be("2027-01-05");
        }

        [Fact]
        public async Task ProcessDue_WhenPeriodAlreadyHasAnOccurrence_ShouldSkipWithoutErrorAndAdvance()
        {
            // Outra réplica (ou um reinício) já registrou o período: o índice único barra e o processor pula
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Assinatura"), "2026-12-01", dayValue: 5);
            await _host.WithContextAsync(async context =>
            {
                context.RecurringOccurrences.Add(new RecurringOccurrence
                {
                    RecurringTransactionId = recurring.RecurringTransactionId,
                    Period = "2026-12",
                    CreatedAt = DateTime.UtcNow
                });
                await context.SaveChangesAsync();
            });
            _host.At(2026, 12, 5);

            await _host.ProcessAsync();

            (await GeneratedAsync(user, recurring.RecurringTransactionId)).Should().BeEmpty();
            (await GetAsync(user, recurring.RecurringTransactionId)).NextOccurrenceDate.Day().Should().Be("2027-01-05");
        }

        [Fact]
        public async Task Occurrence_WithTheSamePeriodTwice_ShouldViolateTheUniqueIndex()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Indice"), "2026-12-01");

            await _host.WithContextAsync(async context =>
            {
                context.RecurringOccurrences.Add(new RecurringOccurrence { RecurringTransactionId = recurring.RecurringTransactionId, Period = "2027-03", CreatedAt = DateTime.UtcNow });
                await context.SaveChangesAsync();
                context.RecurringOccurrences.Add(new RecurringOccurrence { RecurringTransactionId = recurring.RecurringTransactionId, Period = "2027-03", CreatedAt = DateTime.UtcNow });

                Func<Task> act = () => context.SaveChangesAsync();

                await act.Should().ThrowAsync<DbUpdateException>();
            });
        }

        [Fact]
        public async Task ProcessDue_AfterMonthsWithTheApiStopped_ShouldGenerateEachMissedMonthWithTheRightDate()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Salario"), "2026-12-01", dayValue: 10, typeId: IncomeType, categoryId: IncomeCategoryId);
            _host.At(2027, 3, 15);

            await _host.ProcessAsync();

            var generated = await GeneratedAsync(user, recurring.RecurringTransactionId);
            generated.Select(t => t.TransactionDate.Day()).Should().Equal("2026-12-10", "2027-01-10", "2027-02-10", "2027-03-10");
            (await GetAsync(user, recurring.RecurringTransactionId)).NextOccurrenceDate.Day().Should().Be("2027-04-10");
        }

        [Fact]
        public async Task ProcessDue_WithMoreThan24MissedMonths_ShouldGenerateAtMost24PerTickAndFinishOnTheNext()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Longa"), "2026-12-01", dayValue: 10);
            _host.At(2030, 1, 15);

            await _host.ProcessAsync();

            (await GeneratedAsync(user, recurring.RecurringTransactionId)).Should().HaveCount(24);
            (await GetAsync(user, recurring.RecurringTransactionId)).NextOccurrenceDate.Day().Should().Be("2028-12-10");

            await _host.ProcessAsync();

            // dezembro de 2026 a janeiro de 2030
            var all = await GeneratedAsync(user, recurring.RecurringTransactionId);
            all.Should().HaveCount(38);
            all.Select(t => t.TransactionDate.Day()).Should().OnlyHaveUniqueItems();
        }

        [Fact]
        public async Task Create_WhenStartIsInThePast_ShouldGenerateTheMonthsSinceTheStartRightAway()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Passado"), "2026-09-01", dayValue: 5);

            // Gerado na própria criação, sem esperar o worker: a resposta já traz a próxima data depois deles
            recurring.NextOccurrenceDate.Day().Should().Be("2026-12-05");
            await _host.ProcessAsync();

            (await GeneratedAsync(user, recurring.RecurringTransactionId)).Select(t => t.TransactionDate.Day())
                .Should().BeEquivalentTo("2026-09-05", "2026-10-05", "2026-11-05");
            (await GetAsync(user, recurring.RecurringTransactionId)).NextOccurrenceDate.Day().Should().Be("2026-12-05");
        }

        [Fact]
        public async Task Update_MovingTheStartBack_ShouldGenerateTheMissingMonthsWithoutDuplicating()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Recua"), "2026-10-01", dayValue: 5);
            await _host.ProcessAsync();
            (await GeneratedAsync(user, recurring.RecurringTransactionId)).Should().HaveCount(2);

            var put = await user.PutAsJsonAsync($"/api/recurring-transaction/{recurring.RecurringTransactionId}",
                Body(recurring.Description, "2026-08-01", dayValue: 5));
            put.StatusCode.Should().Be(HttpStatusCode.OK);
            (await GetAsync(user, recurring.RecurringTransactionId)).NextOccurrenceDate.Day().Should().Be("2026-12-05");

            var all = await GeneratedAsync(user, recurring.RecurringTransactionId);
            all.Select(t => t.TransactionDate.Day()).Should().BeEquivalentTo("2026-08-05", "2026-09-05", "2026-10-05", "2026-11-05");
        }

        [Fact]
        public async Task Update_WithoutChangingTheStart_ShouldKeepCountingFromToday()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Mesmo inicio"), "2026-09-01", dayValue: 5);
            await _host.ProcessAsync();

            var put = await user.PutAsJsonAsync($"/api/recurring-transaction/{recurring.RecurringTransactionId}",
                Body(recurring.Description, "2026-09-01", dayValue: 10));
            put.StatusCode.Should().Be(HttpStatusCode.OK);

            (await GetAsync(user, recurring.RecurringTransactionId)).NextOccurrenceDate.Day().Should().Be("2026-12-10");
            (await GeneratedAsync(user, recurring.RecurringTransactionId)).Should().HaveCount(3);
        }

        [Fact]
        public async Task Update_MovingTheStartMoreThan12MonthsBack_ShouldReturnBadRequest()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Muito antigo"), "2026-10-01", dayValue: 5);

            var put = await user.PutAsJsonAsync($"/api/recurring-transaction/{recurring.RecurringTransactionId}",
                Body(recurring.Description, "2025-11-01", dayValue: 5));

            put.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Fact]
        public async Task Create_WhenTheDayOfTheStartMonthAlreadyPassed_ShouldGenerateThatMonthRightAway()
        {
            var user = await UserAsync();

            var recurring = await CreateAsync(user, Unique("Ja passou"), "2026-12-01", dayValue: 1);

            recurring.NextOccurrenceDate.Day().Should().Be("2027-01-01");
            (await GeneratedAsync(user, recurring.RecurringTransactionId)).Select(t => t.TransactionDate.Day())
                .Should().BeEquivalentTo("2026-12-01");
        }

        [Fact]
        public async Task ProcessDue_At23hInSaoPauloWhichIs02hUtcOfTheNextDay_ShouldUseTheSaoPauloDate()
        {
            var user = await UserAsync();
            _host.At(2026, 12, 15, hourUtc: 2); // em São Paulo ainda é 14/12, 23h
            var day15 = await CreateAsync(user, Unique("Dia15"), "2026-12-01", dayValue: 15);
            day15.NextOccurrenceDate.Day().Should().Be("2026-12-15");

            await _host.ProcessAsync();
            (await GeneratedAsync(user, day15.RecurringTransactionId)).Should().BeEmpty("em São Paulo o dia 15 ainda não chegou");

            _host.At(2026, 12, 16, hourUtc: 2); // 15/12, 23h em São Paulo
            var day16 = await CreateAsync(user, Unique("Dia16"), "2026-12-01", dayValue: 16);
            await _host.ProcessAsync();

            var generated = await GeneratedAsync(user, day15.RecurringTransactionId);
            generated.Should().ContainSingle().Which.TransactionDate.Day().Should().Be("2026-12-15");
            (await GeneratedAsync(user, day16.RecurringTransactionId)).Should().BeEmpty("a data de São Paulo ainda é 15");
        }

        [Fact]
        public async Task Update_AmountAfterTheMonthWasGenerated_ShouldKeepTheGeneratedOneAndApplyToTheNext()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Valor"), "2026-12-01", dayValue: 5, amount: 100m);
            _host.At(2026, 12, 5);
            await _host.ProcessAsync();

            var put = await user.PutAsJsonAsync($"/api/recurring-transaction/{recurring.RecurringTransactionId}",
                Body(recurring.Description, "2026-12-01", dayValue: 5, amount: 150m));
            put.StatusCode.Should().Be(HttpStatusCode.OK);

            (await GeneratedAsync(user, recurring.RecurringTransactionId)).Should().ContainSingle().Which.Amount.Should().Be(100m);

            _host.At(2027, 1, 5);
            await _host.ProcessAsync();

            var generated = await GeneratedAsync(user, recurring.RecurringTransactionId);
            generated.Select(t => t.Amount).Should().Equal(100m, 150m);
        }

        [Fact]
        public async Task Update_DayRuleAfterTheMonthWasGenerated_ShouldNeverGenerateThatPeriodAgain()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Regra"), "2026-12-01", dayValue: 5);
            _host.At(2026, 12, 5);
            await _host.ProcessAsync();

            var put = await user.PutAsJsonAsync($"/api/recurring-transaction/{recurring.RecurringTransactionId}",
                Body(recurring.Description, "2026-12-01", dayValue: 8));
            put.StatusCode.Should().Be(HttpStatusCode.OK);
            _host.At(2026, 12, 20);
            await _host.ProcessAsync();

            (await GeneratedAsync(user, recurring.RecurringTransactionId)).Should().ContainSingle();
            (await GetAsync(user, recurring.RecurringTransactionId)).NextOccurrenceDate.Day().Should().Be("2027-01-08");
        }

        [Fact]
        public async Task ProcessDue_AfterTheGeneratedTransactionWasDeleted_ShouldNotRecreateIt()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Apagada"), "2026-12-01", dayValue: 5);
            _host.At(2026, 12, 5);
            await _host.ProcessAsync();
            var generated = (await GeneratedAsync(user, recurring.RecurringTransactionId)).Single();

            (await user.DeleteAsync($"/api/transaction/{generated.TransactionId}")).StatusCode.Should().Be(HttpStatusCode.OK);
            _host.At(2026, 12, 6);
            await _host.ProcessAsync();
            await _host.ProcessAsync();

            (await GeneratedAsync(user, recurring.RecurringTransactionId)).Should().BeEmpty();
            await _host.WithContextAsync(async context =>
            {
                var occurrences = await context.RecurringOccurrences.Where(o => o.RecurringTransactionId == recurring.RecurringTransactionId).ToListAsync();
                occurrences.Should().ContainSingle().Which.TransactionId.Should().BeNull();
            });
        }

        [Fact]
        public async Task Pause_ThenResumeMonthsLater_ShouldNotGenerateThePausedMonths()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Pausa"), "2026-12-01", dayValue: 5);
            (await user.PostAsync($"/api/recurring-transaction/{recurring.RecurringTransactionId}/pause", null)).StatusCode.Should().Be(HttpStatusCode.OK);

            _host.At(2027, 2, 20);
            await _host.ProcessAsync();
            (await GeneratedAsync(user, recurring.RecurringTransactionId)).Should().BeEmpty("pausada não gera");

            _host.At(2027, 3, 20);
            var resume = await user.PostAsync($"/api/recurring-transaction/{recurring.RecurringTransactionId}/resume", null);
            resume.StatusCode.Should().Be(HttpStatusCode.OK);
            (await resume.ReadEnvelopeAsync<RecurringData>()).Data!.NextOccurrenceDate.Day().Should().Be("2027-04-05");
            await _host.ProcessAsync();
            (await GeneratedAsync(user, recurring.RecurringTransactionId)).Should().BeEmpty("os meses pausados não são recuperados");

            _host.At(2027, 4, 5);
            await _host.ProcessAsync();

            (await GeneratedAsync(user, recurring.RecurringTransactionId)).Should().ContainSingle()
                .Which.TransactionDate.Day().Should().Be("2027-04-05");
        }

        [Fact]
        public async Task ProcessDue_WhenEndDatePassed_ShouldGenerateUntilThenAndEnd()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Acaba"), "2026-12-01", dayValue: 5, endDate: "2027-01-31");
            _host.At(2027, 3, 1);

            await _host.ProcessAsync();

            (await GeneratedAsync(user, recurring.RecurringTransactionId)).Select(t => t.TransactionDate.Day())
                .Should().Equal("2026-12-05", "2027-01-05");
            var ended = await GetAsync(user, recurring.RecurringTransactionId);
            ended.Status.Should().Be("Ended");
            ended.NextOccurrenceDate.Should().BeNull();
            var pause = await user.PostAsync($"/api/recurring-transaction/{recurring.RecurringTransactionId}/pause", null);
            pause.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("2027-12-31")]
        public async Task Update_EndedWithEndDateRemovedOrExtended_ShouldBecomeActiveFromTodayOn(string? newEndDate)
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Renova"), "2026-12-01", dayValue: 5, endDate: "2027-01-31");
            _host.At(2027, 3, 1);
            await _host.ProcessAsync();
            (await GetAsync(user, recurring.RecurringTransactionId)).Status.Should().Be("Ended");

            var put = await user.PutAsJsonAsync($"/api/recurring-transaction/{recurring.RecurringTransactionId}",
                Body(recurring.Description, "2026-12-01", dayValue: 5, endDate: newEndDate));
            put.StatusCode.Should().Be(HttpStatusCode.OK);

            var reactivated = await GetAsync(user, recurring.RecurringTransactionId);
            reactivated.Status.Should().Be("Active");
            reactivated.NextOccurrenceDate.Should().Be("2027-03-05", "fevereiro, já encerrada, não é gerado de volta");
        }

        [Fact]
        public async Task ProcessDue_WhenCategoryPurposeNoLongerMatchesTheType_ShouldPauseWithReasonAndGenerateNothing()
        {
            var user = await UserAsync();
            var category = await user.PostAsJsonAsync("/api/category", new { description = Unique("Cat"), categoryPurposeId = 1 });
            category.StatusCode.Should().Be(HttpStatusCode.Created);
            var categoryId = (await category.ReadEnvelopeAsync<CategoryRef>()).Data!.CategoryId;
            var broken = await CreateAsync(user, Unique("Quebrada"), "2026-12-01", dayValue: 5, categoryId: categoryId);
            var healthy = await CreateAsync(user, Unique("Saudavel"), "2026-12-01", dayValue: 5);
            // A API barra a troca (409); aqui o banco muda direto, como um dado antigo ou outro sistema faria
            await _host.WithContextAsync(async context =>
            {
                (await context.Categories.SingleAsync(c => c.CategoryId == categoryId)).CategoryPurposeId = 2;
                await context.SaveChangesAsync();
            });
            _host.At(2026, 12, 5);

            await _host.ProcessAsync();

            var paused = await GetAsync(user, broken.RecurringTransactionId);
            paused.Status.Should().Be("Paused");
            paused.PausedReason.Should().Be("CategoryUnavailable");
            (await GeneratedAsync(user, broken.RecurringTransactionId)).Should().BeEmpty();
            // uma recorrência com problema não trava as outras
            (await GeneratedAsync(user, healthy.RecurringTransactionId)).Should().ContainSingle();
        }

        [Fact]
        public async Task Delete_RecurringWithGeneratedTransactions_ShouldKeepTheTransactionsWithoutTheLink()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Remover"), "2026-12-01", dayValue: 5);
            _host.At(2026, 12, 5);
            await _host.ProcessAsync();
            var generated = (await GeneratedAsync(user, recurring.RecurringTransactionId)).Single();

            (await user.DeleteAsync($"/api/recurring-transaction/{recurring.RecurringTransactionId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

            var list = (await (await user.GetAsync($"/api/transaction?PageSize=100&Description={Uri.EscapeDataString(generated.Description)}")).ReadEnvelopeAsync<PagedPart<GeneratedTransaction>>()).Data!;
            list.Items.Should().Contain(t => t.TransactionId == generated.TransactionId && t.RecurringTransactionId == null);
            await _host.WithContextAsync(async context =>
                (await context.RecurringOccurrences.AnyAsync(o => o.RecurringTransactionId == recurring.RecurringTransactionId)).Should().BeFalse());
        }

        [Fact]
        public async Task Transaction_GeneratedByRecurrence_ShouldExposeRecurringTransactionIdOnGet()
        {
            var user = await UserAsync();
            var recurring = await CreateAsync(user, Unique("Selo"), "2026-12-01", dayValue: 5);
            _host.At(2026, 12, 5);
            await _host.ProcessAsync();

            var generated = await GeneratedAsync(user, recurring.RecurringTransactionId);

            generated.Should().ContainSingle().Which.RecurringTransactionId.Should().Be(recurring.RecurringTransactionId);
        }

        private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..30];

        private sealed record CategoryRef(int CategoryId);
    }
}
