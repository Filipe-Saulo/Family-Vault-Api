using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FamilyVaultApi.Data;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Services.IService;
using FamilyVaultApi.Services.Service;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static FamilyVaultApi.IntegrationTests.Http.CurrencyTestSupport;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // API com a demo ligada e login folgado (um usuário logado por teste)
    public class AssistantApiFixture : ApiFixture
    {
        public AssistantApiFixture() : base(new Dictionary<string, string?>
        {
            ["IpRateLimiting:GeneralRules:2:Limit"] = "1000", // post:/api/app/login
            ["DemoSeed:Enabled"] = "true",
            ["DemoSeed:Email"] = DemoApiFixture.DemoEmail,
            ["DemoSeed:Password"] = DemoApiFixture.DemoPassword
        })
        { }
    }

    public sealed record AssistantItemData(
        string Kind, int TransactionTypeCode, decimal Amount, decimal? OriginalAmount, string? OriginalCurrency, string Description,
        int? CategoryId, string? NewCategoryName, string? Date, string? DayRule, int? DayValue, string? StartDate, string? EndDate);

    public sealed record AssistantResultData(List<AssistantItemData> Items, string? Unrecognized);

    public class AssistantInterpretTests : IClassFixture<AssistantApiFixture>
    {
        private const int IncomeCategoryId = 1;
        private readonly AssistantApiFixture _api;

        public AssistantInterpretTests(AssistantApiFixture api)
        {
            _api = api;
            Fake.Returns();
        }

        private FakeAssistantInterpreter Fake => _api.Factory.AssistantInterpreter;

        private static AssistantProposal Expense(decimal? amount = 25.5m, string? description = "Mercado", int? categoryId = null,
            string? date = null, string? currency = null) => new()
        {
            Kind = "Transaction", TransactionTypeCode = 1, Amount = amount, Description = description,
            CategoryId = categoryId, Date = date, Currency = currency
        };

        private static Task<HttpResponseMessage> InterpretAsync(HttpClient client, string text = "gastei 25 no mercado") =>
            client.PostAsJsonAsync("/api/assistant/interpret", new { text });

        private static async Task<AssistantResultData> ReadAsync(HttpResponseMessage response)
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            return (await response.ReadEnvelopeAsync<AssistantResultData>()).Data!;
        }

        private async Task<int> RowsAsync(string userId)
        {
            using var scope = _api.Factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<DatabaseContext>().AssistantRequests.CountAsync(r => r.UserId == userId);
        }

        [Fact]
        public async Task Interpret_WithSeveralItems_ShouldReturn200AndNotCreateTransactions()
        {
            var (userId, user) = await _api.NewUserClientAsync();
            Fake.Returns(
                Expense(25.5m, "Mercado", ExpenseCategoryId, "2026-11-30"),
                new AssistantProposal { Kind = "Transaction", TransactionTypeCode = 2, Amount = 3000m, Description = "Salário", CategoryId = IncomeCategoryId },
                new AssistantProposal { Kind = "Recurring", TransactionTypeCode = 1, Amount = 1200m, Description = "Aluguel", DayRule = "FixedDay", DayValue = 5, StartDate = "2026-12-05" });

            var result = await ReadAsync(await InterpretAsync(user));

            result.Items.Should().HaveCount(3);
            result.Unrecognized.Should().BeNull();
            result.Items[0].Should().Match<AssistantItemData>(i => i.Kind == "Transaction" && i.Amount == 25.5m && i.CategoryId == ExpenseCategoryId && i.Date == "2026-11-30");
            result.Items[1].TransactionTypeCode.Should().Be(2);
            result.Items[1].CategoryId.Should().Be(IncomeCategoryId);
            result.Items[2].Should().Match<AssistantItemData>(i => i.Kind == "Recurring" && i.DayRule == "FixedDay" && i.DayValue == 5 && i.StartDate == "2026-12-05");
            (await RowsAsync(userId)).Should().Be(1);
            var list = await user.GetAsync("/api/transaction?PageSize=100");
            (await list.ReadEnvelopeAsync<CurrencyPagedData<CurrencyTransactionData>>()).Data!.TotalCount.Should().Be(0);
        }

        [Fact]
        public async Task Interpret_ShouldSendTheSpeechCategoriesAndCurrencyToTheInterpreter()
        {
            var (_, user) = await _api.NewUserClientAsync();

            await ReadAsync(await InterpretAsync(user, "texto da fala"));

            var call = Fake.LastCall;
            call.Text.Should().Be("texto da fala");
            call.Currency.Should().Be("BRL");
            call.Categories.Should().Contain(c => c.Id == ExpenseCategoryId && c.Purpose == "expense");
        }

        [Fact]
        public async Task Interpret_WhenCategoryBelongsToAnotherUserOrHasWrongPurpose_ShouldTurnItIntoNull()
        {
            var (_, user) = await _api.NewUserClientAsync();
            var (_, other) = await _api.NewUserClientAsync();
            var created = await other.PostAsJsonAsync("/api/category", new { description = $"Outra-{Guid.NewGuid():N}"[..20], categoryPurposeId = 1 });
            created.StatusCode.Should().Be(HttpStatusCode.Created);
            var othersCategory = (await created.ReadEnvelopeAsync<CategoryData>()).Data!.CategoryId;
            Fake.Returns(
                Expense(1m, "a", othersCategory),
                Expense(2m, "b", IncomeCategoryId),
                Expense(3m, "c", 999999),
                Expense(4m, "d", ExpenseCategoryId));

            var result = await ReadAsync(await InterpretAsync(user));

            result.Items.Select(i => i.CategoryId).Should().Equal(null, null, null, ExpenseCategoryId);
        }

        [Fact]
        public async Task Interpret_WhenNoCategoryServes_ShouldKeepTheNewCategoryName()
        {
            var (_, user) = await _api.NewUserClientAsync();
            Fake.Returns(new AssistantProposal { Kind = "Transaction", TransactionTypeCode = 1, Amount = 10m, Description = "Pet", NewCategoryName = "Animais" });

            var result = await ReadAsync(await InterpretAsync(user));

            result.Items.Single().Should().Match<AssistantItemData>(i => i.CategoryId == null && i.NewCategoryName == "Animais");
        }

        [Fact]
        public async Task Interpret_RecurringWithoutStartOrEnd_ShouldReturnNullDates()
        {
            var (_, user) = await _api.NewUserClientAsync();
            Fake.Returns(new AssistantProposal { Kind = "Recurring", TransactionTypeCode = 1, Amount = 50m, Description = "Internet", DayRule = "FixedDay", DayValue = 10 });

            var result = await ReadAsync(await InterpretAsync(user));

            result.Items.Single().Should().Match<AssistantItemData>(i => i.StartDate == null && i.EndDate == null);
        }

        [Fact]
        public async Task Interpret_RecurringWithStartAndEnd_ShouldKeepThemAndDropTheInvalidOnes()
        {
            var (_, user) = await _api.NewUserClientAsync();
            Fake.Returns(
                new AssistantProposal { Kind = "Recurring", TransactionTypeCode = 1, Amount = 50m, Description = "A", DayRule = "FixedDay", DayValue = 10, StartDate = "2026-10-01", EndDate = "2027-03-31" },
                new AssistantProposal { Kind = "Recurring", TransactionTypeCode = 1, Amount = 50m, Description = "B", DayRule = "FixedDay", DayValue = 10, StartDate = "2020-01-01", EndDate = "2026-01-31" },
                new AssistantProposal { Kind = "Recurring", TransactionTypeCode = 1, Amount = 50m, Description = "C", DayRule = "FixedDay", DayValue = 10, StartDate = "2026-10-01", EndDate = "2026-09-30" });

            var result = await ReadAsync(await InterpretAsync(user));

            result.Items[0].Should().Match<AssistantItemData>(i => i.StartDate == "2026-10-01" && i.EndDate == "2027-03-31");
            // início além de 12 meses atrás vira null; o fim sem início é mantido
            result.Items[1].Should().Match<AssistantItemData>(i => i.StartDate == null && i.EndDate == "2026-01-31");
            // fim anterior ao início vira null
            result.Items[2].Should().Match<AssistantItemData>(i => i.StartDate == "2026-10-01" && i.EndDate == null);
        }

        [Fact]
        public async Task Interpret_WhenDateIsInvalidOrMissing_ShouldUseTodayInSaoPaulo()
        {
            var (_, user) = await _api.NewUserClientAsync();
            Fake.Returns(Expense(date: "31/02/2026"), Expense(date: null));

            var result = await ReadAsync(await InterpretAsync(user));

            var today = Fake.LastCall.Today.ToString("yyyy-MM-dd");
            result.Items.Select(i => i.Date).Should().Equal(today, today);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        [InlineData(null)]
        public async Task Interpret_WhenAmountIsZeroNegativeOrMissing_ShouldMoveItToUnrecognized(int? amount)
        {
            var (_, user) = await _api.NewUserClientAsync();
            Fake.Returns(Expense(amount, "Café misterioso"), Expense(10m, "Ônibus"));

            var result = await ReadAsync(await InterpretAsync(user));

            result.Items.Should().ContainSingle().Which.Description.Should().Be("Ônibus");
            result.Unrecognized.Should().Contain("Café misterioso");
        }

        [Fact]
        public async Task Interpret_WithMoreThanTenItems_ShouldKeepOnlyTen()
        {
            var (_, user) = await _api.NewUserClientAsync();
            Fake.Returns(Enumerable.Range(1, 12).Select(i => Expense(i, $"Item {i}")).ToArray());

            var result = await ReadAsync(await InterpretAsync(user));

            result.Items.Should().HaveCount(AssistantService.MaxItems);
            result.Items.Last().Description.Should().Be("Item 10");
        }

        [Theory]
        [InlineData("FixedDay", 0)]
        [InlineData("FixedDay", 32)]
        [InlineData("BusinessDay", 21)]
        [InlineData("Whenever", 5)]
        [InlineData(null, null)]
        public async Task Interpret_WhenRecurringDayIsOutOfRange_ShouldMoveItToUnrecognized(string? rule, int? value)
        {
            var (_, user) = await _api.NewUserClientAsync();
            Fake.Returns(new AssistantProposal { Kind = "Recurring", TransactionTypeCode = 1, Amount = 50m, Description = "Streaming", DayRule = rule, DayValue = value });

            var result = await ReadAsync(await InterpretAsync(user, "streaming"));

            result.Items.Should().BeEmpty();
            result.Unrecognized.Should().Contain("Streaming");
        }

        [Fact]
        public async Task Interpret_WhenNothingBecomesAnItem_ShouldReturnTheSpeechAsUnrecognized()
        {
            var (_, user) = await _api.NewUserClientAsync();

            var result = await ReadAsync(await InterpretAsync(user, "qual é a previsão do tempo"));

            result.Items.Should().BeEmpty();
            result.Unrecognized.Should().Be("qual é a previsão do tempo");
        }

        [Fact]
        public async Task Interpret_WhenOtherCurrencyIsSpoken_ShouldConvertAndKeepTheOriginal()
        {
            await SeedRatesAsync(_api.Factory, DateTime.UtcNow.Date, ("USD", 1.25m), ("BRL", 6m));
            var (_, user) = await _api.NewUserClientAsync();
            Fake.Returns(Expense(20m, "Livro", currency: "USD"));

            var result = await ReadAsync(await InterpretAsync(user, "20 dólares num livro"));

            // 6 / 1,25 = 4,80 BRL por USD
            result.Items.Single().Should().Match<AssistantItemData>(i =>
                i.Amount == 96m && i.OriginalAmount == 20m && i.OriginalCurrency == "USD");
        }

        [Fact]
        public async Task Interpret_WhenCurrencyIsNotSupported_ShouldMoveItToUnrecognized()
        {
            var (_, user) = await _api.NewUserClientAsync();
            Fake.Returns(Expense(20m, "Coisa", currency: "XXX"));

            var result = await ReadAsync(await InterpretAsync(user));

            result.Items.Should().BeEmpty();
            result.Unrecognized.Should().Contain("Coisa");
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public async Task Interpret_WithEmptyText_ShouldAnswer400WithoutCallingTheInterpreter(string text)
        {
            var (_, user) = await _api.NewUserClientAsync();
            var before = Fake.CallCount;

            var response = await InterpretAsync(user, text);

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            Fake.CallCount.Should().Be(before);
        }

        [Fact]
        public async Task Interpret_WithTextOver500Characters_ShouldAnswer400AndAccept500()
        {
            var (_, user) = await _api.NewUserClientAsync();

            (await InterpretAsync(user, new string('a', 501))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await InterpretAsync(user, new string('a', 500))).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        [Fact]
        public async Task Interpret_WhenInterpreterFails_ShouldAnswer503WithoutTheSpeechAndStillCountTheCall()
        {
            var (userId, user) = await _api.NewUserClientAsync();
            Fake.Throws(new InvalidOperationException("texto secreto da fala"));

            var response = await InterpretAsync(user);

            response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            (await response.Content.ReadAsStringAsync()).Should().NotContain("texto secreto");
            (await RowsAsync(userId)).Should().Be(1);
        }

        [Fact]
        public async Task Interpret_ShouldAnswer429OnThe31stCallOfTheSaoPauloDayAndRecoverTheNextDay()
        {
            using var host = new RecurringClockHost(_api);
            host.At(2026, 12, 2, 15); // 12h em São Paulo
            var (userId, original) = await _api.NewUserClientAsync();
            var user = host.Rebind(original);
            var before = Fake.CallCount;

            for (var i = 0; i < AssistantService.DailyLimit; i++)
                (await InterpretAsync(user)).StatusCode.Should().Be(HttpStatusCode.OK);
            var blocked = await InterpretAsync(user);

            blocked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
            Fake.CallCount.Should().Be(before + AssistantService.DailyLimit);
            (await RowsAsync(userId)).Should().Be(AssistantService.DailyLimit);

            // 02:00 UTC de 3/12 ainda é 23:00 de 2/12 em São Paulo: mesmo dia, continua bloqueado
            host.At(2026, 12, 3, 2);
            (await InterpretAsync(user)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

            // 03:30 UTC é 00:30 de 3/12 em São Paulo: dia novo
            host.Clock.Set(new DateTimeOffset(2026, 12, 3, 3, 30, 0, TimeSpan.Zero));
            (await InterpretAsync(user)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        [Fact]
        public async Task Interpret_WhenCallerIsDemoUser_ShouldAnswer200AndCountButTransactionPostStays403()
        {
            var demo = await DemoUserClientAsync();
            Fake.Returns(Expense());

            var result = await ReadAsync(await InterpretAsync(demo));

            result.Items.Should().HaveCount(1);
            var save = await demo.PostAsJsonAsync("/api/transaction", new
            {
                categoryId = ExpenseCategoryId, transactionTypeId = ExpenseType, description = "Mercado", amount = 25.5m, transactionDate = DateTime.UtcNow
            });
            save.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        [Fact]
        public async Task Interpret_WhenCallerIsAdministrator_ShouldAnswer403()
        {
            var admin = await _api.AdminClientAsync();

            (await InterpretAsync(admin)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        [Fact]
        public async Task Interpret_WhenAnonymous_ShouldAnswer401()
        {
            (await InterpretAsync(_api.AnonymousClient())).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        [Fact]
        public async Task Interpret_WhenNoInterpreterIsRegistered_ShouldAnswer503WithoutConsumingTheLimit()
        {
            var (userId, original) = await _api.NewUserClientAsync();
            using var factory = _api.Factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.RemoveAll<IAssistantInterpreter>()));
            var client = factory.CreateClient();
            client.DefaultRequestHeaders.Authorization = original.DefaultRequestHeaders.Authorization;

            var response = await InterpretAsync(client);

            response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            (await RowsAsync(userId)).Should().Be(0);
        }

        // Os membros da demo têm senha desconhecida: o admin define uma para o teste logar como User da demo
        private async Task<HttpClient> DemoUserClientAsync()
        {
            using var scope = _api.Factory.Services.CreateScope();
            var member = await scope.ServiceProvider.GetRequiredService<DatabaseContext>().Users
                .FirstAsync(u => u.IsDemo && u.PhoneNumber != null);
            var admin = await _api.AdminClientAsync();
            var set = await admin.PostAsJsonAsync($"/api/user/{member.Id}/password",
                new { password = ApiFixture.UserPassword, passwordConfirm = ApiFixture.UserPassword });
            set.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.NoContent);

            var login = await _api.AnonymousClient().PostAsJsonAsync("/api/app/login", new { phone = member.PhoneNumber, password = ApiFixture.UserPassword });
            login.StatusCode.Should().Be(HttpStatusCode.OK);
            var token = (await login.ReadEnvelopeAsync<DemoAuth>()).Data!.Token;
            var client = _api.AnonymousClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client;
        }

        private sealed record DemoAuth(string Token);
        private sealed record CategoryData(int CategoryId);
    }
}
