using System.Net;
using System.Net.Http.Json;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Models.Internal.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static FamilyVaultApi.IntegrationTests.Http.RecurringApi;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // CRUD, regra de dono, pause/resume e validações da recorrência, com o relógio real
    public class RecurringTransactionTests : IClassFixture<RecurringApiFixture>
    {
        private static string Tomorrow => DateTime.UtcNow.Date.AddDays(1).ToString("yyyy-MM-dd");
        private static string Today => DateTime.UtcNow.Date.ToString("yyyy-MM-dd");

        private readonly RecurringApiFixture _api;

        public RecurringTransactionTests(RecurringApiFixture api) => _api = api;

        [Fact]
        public async Task Recurring_ByOwner_ShouldBeCreatedReadListedUpdatedAndDeleted()
        {
            var (userId, user) = await _api.UserClientAsync(0);

            var created = await CreateAsync(user, Unique("Aluguel"), Tomorrow, amount: 1500.50m);

            created.UserId.Should().Be(userId);
            created.Status.Should().Be("Active");
            created.Currency.Should().Be("BRL");
            created.PausedReason.Should().BeNull();
            created.NextOccurrenceDate.Should().NotBeNull();
            (await GetAsync(user, created.RecurringTransactionId)).Description.Should().Be(created.Description);
            (await ListAsync(user)).Should().Contain(r => r.RecurringTransactionId == created.RecurringTransactionId);

            var put = await user.PutAsJsonAsync($"/api/recurring-transaction/{created.RecurringTransactionId}",
                Body("Aluguel novo", Tomorrow, "BusinessDay", 5, 1600m));
            put.StatusCode.Should().Be(HttpStatusCode.OK);
            var updated = (await put.ReadEnvelopeAsync<RecurringData>()).Data!;
            updated.Description.Should().Be("Aluguel novo");
            updated.Amount.Should().Be(1600m);
            updated.DayRule.Should().Be("BusinessDay");

            (await user.DeleteAsync($"/api/recurring-transaction/{created.RecurringTransactionId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await user.GetAsync($"/api/recurring-transaction/{created.RecurringTransactionId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        [Fact]
        public async Task List_ShouldFilterByStatus()
        {
            var (_, user) = await _api.UserClientAsync(0);
            var active = await CreateAsync(user, Unique("Ativa"), Tomorrow);
            var paused = await CreateAsync(user, Unique("Pausada"), Tomorrow);
            (await user.PostAsync($"/api/recurring-transaction/{paused.RecurringTransactionId}/pause", null)).StatusCode.Should().Be(HttpStatusCode.OK);

            var onlyPaused = await ListAsync(user, "&status=Paused");

            onlyPaused.Should().Contain(r => r.RecurringTransactionId == paused.RecurringTransactionId);
            onlyPaused.Should().NotContain(r => r.RecurringTransactionId == active.RecurringTransactionId);
            onlyPaused.Should().OnlyContain(r => r.Status == "Paused");
        }

        [Fact]
        public async Task Recurring_WithoutToken_ShouldReturnUnauthorized()
        {
            (await _api.AnonymousClient().GetAsync("/api/recurring-transaction")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        [Fact]
        public async Task Recurring_OfAnotherUser_ShouldBeHiddenFromTheListAndForbiddenOnEveryAction()
        {
            var (_, owner) = await _api.UserClientAsync(0);
            var (_, other) = await _api.UserClientAsync(1);
            var created = await CreateAsync(owner, Unique("Do dono"), Tomorrow);
            var path = $"/api/recurring-transaction/{created.RecurringTransactionId}";

            (await ListAsync(other)).Should().NotContain(r => r.RecurringTransactionId == created.RecurringTransactionId);
            (await other.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await other.PutAsJsonAsync(path, Body("Invasor", Tomorrow))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await other.PostAsync($"{path}/pause", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await other.PostAsync($"{path}/resume", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await other.DeleteAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await GetAsync(owner, created.RecurringTransactionId)).Description.Should().Be(created.Description);
        }

        [Fact]
        public async Task Recurring_WhenItDoesNotExist_ShouldReturnNotFoundOnEveryAction()
        {
            var (_, user) = await _api.UserClientAsync(0);
            const string path = "/api/recurring-transaction/99999999";

            (await user.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await user.PutAsJsonAsync(path, Body("Fantasma", Tomorrow))).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await user.PostAsync($"{path}/pause", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await user.PostAsync($"{path}/resume", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
            var delete = await user.DeleteAsync(path);
            delete.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await delete.ReadEnvelopeAsync<object>()).TraceId.Should().NotBeNullOrWhiteSpace();
        }

        [Fact]
        public async Task Recurring_ByAdministrator_ShouldBeCreatedForAUserAndSeenOnAnyOfThem()
        {
            var (userId, user) = await _api.UserClientAsync(0);
            var admin = await _api.AdminClientAsync();

            var created = await CreateAsync(admin, Unique("Pelo admin"), Tomorrow, userId: userId);

            created.UserId.Should().Be(userId);
            (await GetAsync(admin, created.RecurringTransactionId)).UserId.Should().Be(userId);
            (await ListAsync(user)).Should().Contain(r => r.RecurringTransactionId == created.RecurringTransactionId);
        }

        [Fact]
        public async Task Post_ByAdministratorWithoutUserId_ShouldReturnBadRequest()
        {
            var admin = await _api.AdminClientAsync();

            var response = await admin.PostAsJsonAsync("/api/recurring-transaction", Body(Unique("Sem dono"), Tomorrow));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Fact]
        public async Task Post_AsUserWithAnotherUsersId_ShouldCreateForTheCaller()
        {
            var (userId, user) = await _api.UserClientAsync(0);
            var (otherId, _) = await _api.UserClientAsync(1);

            var created = await CreateAsync(user, Unique("Meu"), Tomorrow, userId: otherId);

            created.UserId.Should().Be(userId);
        }

        [Fact]
        public async Task PauseAndResume_ShouldToggleTheStatusAndAnswer409WhenAlreadyInTheState()
        {
            var (_, user) = await _api.UserClientAsync(0);
            var created = await CreateAsync(user, Unique("Toggle"), Tomorrow);
            var path = $"/api/recurring-transaction/{created.RecurringTransactionId}";

            (await user.PostAsync($"{path}/resume", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);

            var pause = await user.PostAsync($"{path}/pause", null);
            pause.StatusCode.Should().Be(HttpStatusCode.OK);
            (await pause.ReadEnvelopeAsync<RecurringData>()).Data!.Status.Should().Be("Paused");
            (await user.PostAsync($"{path}/pause", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);

            var resume = await user.PostAsync($"{path}/resume", null);
            resume.StatusCode.Should().Be(HttpStatusCode.OK);
            var resumed = (await resume.ReadEnvelopeAsync<RecurringData>()).Data!;
            resumed.Status.Should().Be("Active");
            resumed.NextOccurrenceDate.Should().NotBeNull();
        }

        [Fact]
        public async Task PauseAndResume_WhenEnded_ShouldReturnConflict()
        {
            var (_, user) = await _api.UserClientAsync(0);
            var created = await CreateAsync(user, Unique("Encerrada"), Tomorrow);
            using (var scope = _api.Factory.Services.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<FamilyVaultApi.Data.DatabaseContext>();
                var entity = await context.RecurringTransactions.SingleAsync(r => r.RecurringTransactionId == created.RecurringTransactionId);
                entity.Status = RecurringStatus.Ended;
                entity.NextOccurrenceDate = null;
                await context.SaveChangesAsync();
            }
            var path = $"/api/recurring-transaction/{created.RecurringTransactionId}";

            (await user.PostAsync($"{path}/pause", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await user.PostAsync($"{path}/resume", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        [Fact]
        public async Task Post_WithStartMoreThan12MonthsAgo_ShouldReturnBadRequest()
        {
            var (_, user) = await _api.UserClientAsync(0);
            var tooOld = DateTime.UtcNow.Date.AddMonths(-13).ToString("yyyy-MM-dd");

            var response = await user.PostAsJsonAsync("/api/recurring-transaction", Body(Unique("Antigo"), tooOld));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Fact]
        public async Task Post_WithEndDateBeforeStartDate_ShouldReturnBadRequest()
        {
            var (_, user) = await _api.UserClientAsync(0);

            var response = await user.PostAsJsonAsync("/api/recurring-transaction",
                Body(Unique("Datas"), "2026-12-10", endDate: "2026-12-09"));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await response.ReadEnvelopeAsync<object>()).TraceId.Should().NotBeNullOrWhiteSpace();
        }

        [Fact]
        public async Task Post_WithTypeNotMatchingCategoryPurpose_ShouldReturnBadRequest()
        {
            var (_, user) = await _api.UserClientAsync(0);

            var response = await user.PostAsJsonAsync("/api/recurring-transaction",
                Body(Unique("Tipo"), Tomorrow, categoryId: IncomeCategoryId, typeId: ExpenseType));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Fact]
        public async Task Put_WithTypeNotMatchingCategoryPurpose_ShouldReturnBadRequest()
        {
            var (_, user) = await _api.UserClientAsync(0);
            var created = await CreateAsync(user, Unique("Tipo put"), Tomorrow);

            var response = await user.PutAsJsonAsync($"/api/recurring-transaction/{created.RecurringTransactionId}",
                Body(created.Description, Tomorrow, categoryId: IncomeCategoryId, typeId: ExpenseType));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Theory]
        [InlineData("FixedDay", 0, 100)]
        [InlineData("FixedDay", 32, 100)]
        [InlineData("BusinessDay", 0, 100)]
        [InlineData("BusinessDay", 21, 100)]
        [InlineData("FixedDay", 5, 0)]
        [InlineData("FixedDay", 5, -10)]
        [InlineData("FixedDay", 5, 10.123)] // BRL tem 2 casas
        public async Task Post_WithInvalidDayValueOrAmount_ShouldReturnBadRequest(string dayRule, int dayValue, double amount)
        {
            var (_, user) = await _api.UserClientAsync(0);

            var response = await user.PostAsJsonAsync("/api/recurring-transaction",
                Body(Unique("Invalida"), Tomorrow, dayRule, dayValue, (decimal)amount));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Fact]
        public async Task Post_WithoutDescription_ShouldReturnBadRequest()
        {
            var (_, user) = await _api.UserClientAsync(0);

            var response = await user.PostAsJsonAsync("/api/recurring-transaction", Body("", Tomorrow));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Fact]
        public async Task Post_ForAUserInAnotherCurrency_ShouldUseTheOwnersCurrencyAndItsDecimals()
        {
            var (_, user) = await _api.NewUserClientAsync();
            await CurrencyTestSupport.UseCurrencyAsync(user, "JPY");

            var withCents = await user.PostAsJsonAsync("/api/recurring-transaction", Body(Unique("Centavos"), Tomorrow, amount: 100.5m));
            withCents.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var created = await CreateAsync(user, Unique("Iene"), Tomorrow, amount: 1000m);
            created.Currency.Should().Be("JPY");
        }

        [Fact]
        public async Task Category_InUseByARecurring_ShouldNotBeDeletedNorChangePurpose()
        {
            var (_, user) = await _api.UserClientAsync(0);
            var category = await user.PostAsJsonAsync("/api/category", new { description = Unique("EmUso"), categoryPurposeId = 1 });
            category.StatusCode.Should().Be(HttpStatusCode.Created);
            var categoryId = (await category.ReadEnvelopeAsync<CategoryRef>()).Data!.CategoryId;
            var description = Unique("EmUsoNova");
            await CreateAsync(user, Unique("Usa categoria"), Tomorrow, categoryId: categoryId);

            var delete = await user.DeleteAsync($"/api/category/{categoryId}");
            var changePurpose = await user.PutAsJsonAsync($"/api/category/{categoryId}", new { description, categoryPurposeId = 2 });

            delete.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await delete.ReadEnvelopeAsync<object>()).TraceId.Should().NotBeNullOrWhiteSpace();
            changePurpose.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        [Fact]
        public async Task Category_AfterTheRecurringIsDeleted_ShouldBeDeletable()
        {
            var (_, user) = await _api.UserClientAsync(0);
            var category = await user.PostAsJsonAsync("/api/category", new { description = Unique("Livre"), categoryPurposeId = 1 });
            var categoryId = (await category.ReadEnvelopeAsync<CategoryRef>()).Data!.CategoryId;
            var recurring = await CreateAsync(user, Unique("Temporaria"), Tomorrow, categoryId: categoryId);
            (await user.DeleteAsync($"/api/recurring-transaction/{recurring.RecurringTransactionId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

            (await user.DeleteAsync($"/api/category/{categoryId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        private static async Task<List<RecurringData>> ListAsync(HttpClient client, string extraQuery = "")
        {
            var response = await client.GetAsync($"/api/recurring-transaction?pageSize=100{extraQuery}");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var page = (await response.ReadEnvelopeAsync<PagedPart<RecurringData>>()).Data!;
            page.TotalCount.Should().Be(page.Items.Count);
            return page.Items;
        }

        private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..30];

        private sealed record CategoryRef(int CategoryId);
    }
}
