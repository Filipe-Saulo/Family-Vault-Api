using System.Net;
using System.Net.Http.Json;
using FamilyVaultApi.Models.Internal;
using FluentAssertions;
using static FamilyVaultApi.IntegrationTests.Http.RecurringApi;

namespace FamilyVaultApi.IntegrationTests.Http
{
    public sealed record ExistingRecurringData(int RecurringTransactionId, string Description, decimal Amount, string Currency,
        string DayRule, int DayValue, string StartDate, string? EndDate, string? NextOccurrenceDate);

    public sealed record ExistingItemData(string Kind, int? CategoryId, string? NewCategoryName, ExistingRecurringData? ExistingRecurring);

    public sealed record ExistingResultData(List<ExistingItemData> Items);

    public sealed record CategoryRef(int CategoryId);

    // existingRecurring do POST /api/assistant/interpret: a recorrente Active do mesmo tipo e categoria
    public class AssistantExistingRecurringTests : IClassFixture<AssistantApiFixture>
    {
        private static string Tomorrow => DateTime.UtcNow.Date.AddDays(1).ToString("yyyy-MM-dd");

        private readonly AssistantApiFixture _api;

        public AssistantExistingRecurringTests(AssistantApiFixture api)
        {
            _api = api;
            Fake.Returns();
        }

        private FakeAssistantInterpreter Fake => _api.Factory.AssistantInterpreter;

        private static AssistantProposal RecurringProposal(int? categoryId = RecurringApi.ExpenseCategoryId, int type = 1, string? newCategoryName = null) => new()
        {
            Kind = "Recurring", TransactionTypeCode = type, Amount = 1500m, Description = "Salário", DayRule = "FixedDay", DayValue = 5,
            CategoryId = categoryId, NewCategoryName = newCategoryName
        };

        private async Task<ExistingItemData> InterpretOneAsync(HttpClient client, AssistantProposal proposal)
        {
            Fake.Returns(proposal);
            var response = await client.PostAsJsonAsync("/api/assistant/interpret", new { text = "salário de 1500 todo dia 5" });
            response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            return (await response.ReadEnvelopeAsync<ExistingResultData>()).Data!.Items.Single();
        }

        [Fact]
        public async Task Interpret_RecurringWithSameTypeAndCategory_ShouldPointToTheActiveOne()
        {
            var (_, user) = await _api.NewUserClientAsync();
            var existing = await CreateAsync(user, "Aluguel atual", Tomorrow, dayValue: 7, amount: 900m);

            var item = await InterpretOneAsync(user, RecurringProposal());

            var pointed = item.ExistingRecurring!;
            pointed.RecurringTransactionId.Should().Be(existing.RecurringTransactionId);
            pointed.Description.Should().Be("Aluguel atual");
            pointed.Amount.Should().Be(900m);
            pointed.Currency.Should().Be("BRL");
            pointed.DayRule.Should().Be("FixedDay");
            pointed.DayValue.Should().Be(7);
            pointed.StartDate.Day().Should().Be(Tomorrow);
            pointed.EndDate.Should().BeNull();
            pointed.NextOccurrenceDate.Should().NotBeNull();
        }

        [Fact]
        public async Task Interpret_RecurringWithTwoActive_ShouldPointToTheMostRecentStart()
        {
            var (_, user) = await _api.NewUserClientAsync();
            await CreateAsync(user, "Antiga", Tomorrow);
            var newer = await CreateAsync(user, "Mais nova", DateTime.UtcNow.Date.AddDays(20).ToString("yyyy-MM-dd"));

            var item = await InterpretOneAsync(user, RecurringProposal());

            item.ExistingRecurring!.RecurringTransactionId.Should().Be(newer.RecurringTransactionId);
        }

        [Fact]
        public async Task Interpret_RecurringWithNoActiveOfTheSameCategory_ShouldNotPoint()
        {
            var (_, user) = await _api.NewUserClientAsync();
            // outro tipo e outra categoria (receita) e nenhuma de despesa
            await CreateAsync(user, "Receita", Tomorrow, categoryId: IncomeCategoryId, typeId: IncomeType);

            var item = await InterpretOneAsync(user, RecurringProposal());

            item.ExistingRecurring.Should().BeNull();
        }

        [Fact]
        public async Task Interpret_RecurringWithADifferentCategoryOfTheSameType_ShouldNotPoint()
        {
            var (_, user) = await _api.NewUserClientAsync();
            var created = await user.PostAsJsonAsync("/api/category", new { description = $"Outra-{Guid.NewGuid():N}"[..20], categoryPurposeId = 1 });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var otherCategory = (await created.ReadEnvelopeAsync<CategoryRef>()).Data!.CategoryId;
            await CreateAsync(user, "Outra categoria", Tomorrow, categoryId: otherCategory);

            var item = await InterpretOneAsync(user, RecurringProposal());

            item.ExistingRecurring.Should().BeNull();
        }

        [Fact]
        public async Task Interpret_RecurringWithADifferentType_ShouldNotPoint()
        {
            var (_, user) = await _api.NewUserClientAsync();
            await CreateAsync(user, "Despesa", Tomorrow);

            var item = await InterpretOneAsync(user, RecurringProposal(IncomeCategoryId, type: 2));

            item.ExistingRecurring.Should().BeNull();
        }

        [Fact]
        public async Task Interpret_RecurringWhenTheOneOfTheCategoryIsPaused_ShouldNotPoint()
        {
            var (_, user) = await _api.NewUserClientAsync();
            var paused = await CreateAsync(user, "Pausada", Tomorrow);
            (await user.PostAsync($"/api/recurring-transaction/{paused.RecurringTransactionId}/pause", null)).StatusCode.Should().Be(HttpStatusCode.OK);

            var item = await InterpretOneAsync(user, RecurringProposal());

            item.ExistingRecurring.Should().BeNull();
        }

        [Fact]
        public async Task Interpret_RecurringWhenTheActiveOneBelongsToAnotherUser_ShouldNotPoint()
        {
            var (_, user) = await _api.NewUserClientAsync();
            var (_, other) = await _api.NewUserClientAsync();
            await CreateAsync(other, "De outro", Tomorrow);

            var item = await InterpretOneAsync(user, RecurringProposal());

            item.ExistingRecurring.Should().BeNull();
        }

        [Fact]
        public async Task Interpret_RecurringWithNewCategoryName_ShouldNeverPoint()
        {
            var (_, user) = await _api.NewUserClientAsync();
            await CreateAsync(user, "Existe", Tomorrow);

            var item = await InterpretOneAsync(user, RecurringProposal(categoryId: null, newCategoryName: "Moradia"));

            item.ExistingRecurring.Should().BeNull();
        }
    }
}
