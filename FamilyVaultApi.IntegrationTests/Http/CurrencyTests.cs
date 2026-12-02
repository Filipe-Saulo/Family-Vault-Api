using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using static FamilyVaultApi.IntegrationTests.Http.CurrencyTestSupport;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // Moeda por usuário: rotas, transações e painel. Cada teste usa um usuário novo e um ano próprio nas datas,
    // porque o banco é compartilhado pela classe. A Frankfurter é sempre a falsa (nenhuma chamada à internet).
    public class CurrencyTests : IClassFixture<CurrencyApiFixture>
    {
        private readonly CurrencyApiFixture _api;

        public CurrencyTests(CurrencyApiFixture api)
        {
            _api = api;
            _api.Factory.Frankfurter.Reset();
        }

        private FakeFrankfurterHandler Frankfurter => _api.Factory.Frankfurter;

        // ---------- GET /api/currency ----------

        [Fact]
        public async Task GetCurrencies_Authenticated_ShouldListTheTenCurrenciesWithTheirDecimals()
        {
            var (_, user) = await _api.NewUserClientAsync();

            var response = await user.GetAsync("/api/currency");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var list = (await response.ReadEnvelopeAsync<List<CurrencyItemData>>()).Data!;
            list.Select(c => c.Code).Should().BeEquivalentTo("BRL", "USD", "EUR", "GBP", "JPY", "CAD", "AUD", "CHF", "CNY", "MXN");
            list.Single(c => c.Code == "JPY").Decimals.Should().Be(0);
            list.Where(c => c.Code != "JPY").Should().OnlyContain(c => c.Decimals == 2);
        }

        [Fact]
        public async Task GetCurrencies_WithoutToken_ShouldReturnUnauthorized()
        {
            var response = await _api.AnonymousClient().GetAsync("/api/currency");

            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // ---------- GET /api/user/me e PUT /api/user/me/currency ----------

        [Fact]
        public async Task GetMe_ForANewUser_ShouldReturnBrl()
        {
            var (_, user) = await _api.NewUserClientAsync();

            var response = await user.GetAsync("/api/user/me");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            (await response.ReadEnvelopeAsync<CurrencyUserData>()).Data!.Currency.Should().Be("BRL");
        }

        [Theory]
        [InlineData("USD", "USD")]
        [InlineData("eur", "EUR")]
        [InlineData(" jpy ", "JPY")]
        public async Task PutMyCurrency_WithSupportedCurrency_ShouldAnswer204AndShowOnMe(string sent, string expected)
        {
            var (_, user) = await _api.NewUserClientAsync();

            var put = await SetCurrencyAsync(user, sent);

            put.StatusCode.Should().Be(HttpStatusCode.NoContent);
            var me = (await (await user.GetAsync("/api/user/me")).ReadEnvelopeAsync<CurrencyUserData>()).Data!;
            me.Currency.Should().Be(expected);
        }

        [Theory]
        [InlineData("XXX")]
        [InlineData("BTC")]
        [InlineData("")]
        public async Task PutMyCurrency_OutsideTheList_ShouldReturnBadRequestAndKeepTheCurrent(string sent)
        {
            var (_, user) = await _api.NewUserClientAsync();

            var put = await SetCurrencyAsync(user, sent);

            put.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await put.ReadEnvelopeAsync<object>()).TraceId.Should().NotBeNullOrWhiteSpace();
            (await (await user.GetAsync("/api/user/me")).ReadEnvelopeAsync<CurrencyUserData>()).Data!.Currency.Should().Be("BRL");
        }

        [Fact]
        public async Task PutMyCurrency_WithoutTheField_ShouldReturnBadRequest()
        {
            var (_, user) = await _api.NewUserClientAsync();

            var put = await user.PutAsJsonAsync("/api/user/me/currency", new { });

            put.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        [Fact]
        public async Task PutMyCurrency_WithoutToken_ShouldReturnUnauthorized()
        {
            var put = await SetCurrencyAsync(_api.AnonymousClient(), "USD");

            put.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        [Fact]
        public async Task PutMyCurrency_WhenCallerIsDemo_ShouldReturn403ReadOnly()
        {
            var login = await _api.AnonymousClient().PostAsJsonAsync("/api/app/login",
                new { email = DemoApiFixture.DemoEmail, password = DemoApiFixture.DemoPassword });
            login.StatusCode.Should().Be(HttpStatusCode.OK);
            var token = (await login.ReadEnvelopeAsync<LoginToken>()).Data!.Token;
            var demo = _api.AnonymousClient();
            demo.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var put = await SetCurrencyAsync(demo, "USD");

            put.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        [Fact]
        public async Task PutUser_ByAdministratorWithCurrency_ShouldChangeTheUsersCurrency()
        {
            var (userId, _) = await _api.NewUserAsync();
            var admin = await _api.AdminClientAsync();

            var put = await admin.PutAsJsonAsync($"/api/user/{userId}", new { firstName = "Ana", lastName = "Souza", age = 31, currency = "GBP" });

            put.StatusCode.Should().Be(HttpStatusCode.OK);
            (await put.ReadEnvelopeAsync<CurrencyUserData>()).Data!.Currency.Should().Be("GBP");
        }

        [Fact]
        public async Task PutUser_WithoutCurrency_ShouldKeepTheCurrentOne()
        {
            var (userId, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "CAD");

            var put = await user.PutAsJsonAsync($"/api/user/{userId}", new { firstName = "Ana", lastName = "Souza", age = 31 });

            put.StatusCode.Should().Be(HttpStatusCode.OK);
            (await put.ReadEnvelopeAsync<CurrencyUserData>()).Data!.Currency.Should().Be("CAD");
        }

        [Fact]
        public async Task PutUser_WithCurrencyOutsideTheList_ShouldReturnBadRequest()
        {
            var (userId, _) = await _api.NewUserAsync();
            var admin = await _api.AdminClientAsync();

            var put = await admin.PutAsJsonAsync($"/api/user/{userId}", new { firstName = "Ana", lastName = "Souza", age = 31, currency = "XXX" });

            put.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // ---------- Transações: a moeda é do usuário ----------

        [Fact]
        public async Task PostTransaction_WithoutCurrencyInTheBody_ShouldUseTheUsersCurrency()
        {
            // Falha 14: o app antigo não manda moeda
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "EUR");

            var created = await CreateTransactionAsync(user, 25.50m, new DateTime(2020, 1, 10));

            created.Currency.Should().Be("EUR");
            created.OriginalAmount.Should().BeNull();
            created.OriginalCurrency.Should().BeNull();
        }

        [Fact]
        public async Task PostAndPutTransaction_WithADifferentCurrencyInTheBody_ShouldIgnoreIt()
        {
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "EUR");

            var post = await PostTransactionAsync(user, 10m, new DateTime(2020, 1, 11), extra: new { currency = "USD" });
            post.StatusCode.Should().Be(HttpStatusCode.Created);
            var created = (await post.ReadEnvelopeAsync<CurrencyTransactionData>()).Data!;
            created.Currency.Should().Be("EUR");

            var put = await user.PutAsJsonAsync($"/api/transaction/{created.TransactionId}", new
            {
                categoryId = ExpenseCategoryId,
                transactionTypeId = ExpenseType,
                description = "Editada",
                amount = 12m,
                transactionDate = new DateTime(2020, 1, 11),
                currency = "USD"
            });
            put.StatusCode.Should().Be(HttpStatusCode.OK);
            var updated = (await put.ReadEnvelopeAsync<CurrencyTransactionData>()).Data!;
            updated.Currency.Should().Be("EUR");
            updated.Amount.Should().Be(12m);
        }

        [Fact]
        public async Task PutTransaction_AfterTheUserChangedCurrency_ShouldKeepTheTransactionCurrency()
        {
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "USD");
            var created = await CreateTransactionAsync(user, 10m, new DateTime(2020, 2, 1));
            await UseCurrencyAsync(user, "EUR");

            var put = await user.PutAsJsonAsync($"/api/transaction/{created.TransactionId}", new
            {
                categoryId = ExpenseCategoryId,
                transactionTypeId = ExpenseType,
                description = "Editada depois da troca",
                amount = 11m,
                transactionDate = new DateTime(2020, 2, 1)
            });

            put.StatusCode.Should().Be(HttpStatusCode.OK);
            (await put.ReadEnvelopeAsync<CurrencyTransactionData>()).Data!.Currency.Should().Be("USD");
        }

        [Fact]
        public async Task ChangingCurrency_ShouldKeepTheHistoryInTheOriginalCurrency()
        {
            // Falha 11
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "USD");
            var before = await CreateTransactionAsync(user, 100m, new DateTime(2020, 3, 1));
            await UseCurrencyAsync(user, "EUR");
            var after = await CreateTransactionAsync(user, 50m, new DateTime(2020, 3, 2));

            var list = await ListTransactionsAsync(user);

            list.Single(t => t.TransactionId == before.TransactionId).Currency.Should().Be("USD");
            list.Single(t => t.TransactionId == after.TransactionId).Currency.Should().Be("EUR");
        }

        [Fact]
        public async Task PostTransaction_InJpyWithCents_ShouldReturnBadRequest()
        {
            // Falha 13
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "JPY");

            var response = await PostTransactionAsync(user, 100.50m, new DateTime(2020, 4, 1));

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await ListTransactionsAsync(user)).Should().BeEmpty();
        }

        [Fact]
        public async Task PostTransaction_InJpyWithAWholeAmount_ShouldBeCreated()
        {
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "JPY");

            var created = await CreateTransactionAsync(user, 1500m, new DateTime(2020, 4, 2));

            created.Currency.Should().Be("JPY");
            created.Amount.Should().Be(1500m);
        }

        [Fact]
        public async Task PostTransaction_ByAdministratorForAnotherUser_ShouldUseThatUsersCurrency()
        {
            var (userId, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "JPY");
            var admin = await _api.AdminClientAsync();

            var created = await CreateTransactionAsync(admin, 2000m, new DateTime(2020, 5, 1), userId);

            created.UserId.Should().Be(userId);
            created.Currency.Should().Be("JPY");
        }

        // ---------- Painel: conversão pela data de cada transação ----------

        [Fact]
        public async Task Dashboard_AfterChangingCurrency_ShouldConvertEachTransactionByItsOwnDateRate()
        {
            // Falha 11: USD -> BRL; janeiro vale 4,8 e fevereiro 5; a cotação nova de depois não muda o histórico
            var march = new DateTime(2001, 3, 5);
            var april = new DateTime(2001, 4, 2);
            await SeedRatesAsync(_api.Factory, march, ("USD", 1.25m), ("BRL", 6m));
            await SeedRatesAsync(_api.Factory, april, ("USD", 1.20m), ("BRL", 6m));
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "USD");
            await CreateTransactionAsync(user, 100m, march);
            await CreateTransactionAsync(user, 100m, april);
            await UseCurrencyAsync(user, "BRL");
            await CreateTransactionAsync(user, 50m, april);

            var summary = await DashboardAsync(user, new DateTime(2001, 1, 1), new DateTime(2001, 12, 31));

            summary.Currency.Should().Be("BRL");
            summary.TotalExpense.Should().Be(480m + 500m + 50m);
            summary.Approximate.Should().BeFalse();

            await SeedRatesAsync(_api.Factory, new DateTime(2001, 6, 1), ("USD", 1.00m), ("BRL", 9m));
            var later = await DashboardAsync(user, new DateTime(2001, 1, 1), new DateTime(2001, 12, 31));
            later.TotalExpense.Should().Be(summary.TotalExpense);
        }

        [Fact]
        public async Task Dashboard_ForATransactionOnASaturday_ShouldUseTheFridayRate()
        {
            await SeedRatesAsync(_api.Factory, new DateTime(2002, 3, 1), ("USD", 1.20m), ("BRL", 6m)); // sexta
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "USD");
            await CreateTransactionAsync(user, 100m, new DateTime(2002, 3, 2)); // sábado
            await UseCurrencyAsync(user, "BRL");

            var summary = await DashboardAsync(user, new DateTime(2002, 1, 1), new DateTime(2002, 12, 31));

            summary.TotalExpense.Should().Be(500m);
        }

        [Fact]
        public async Task Dashboard_WhenTheSourceIsDownAndTheCacheIsFar_ShouldUseTheNearestRateAsApproximateWithout500()
        {
            // Falha 12: fonte fora do ar
            await SeedRatesAsync(_api.Factory, new DateTime(2003, 1, 10), ("USD", 1.25m), ("BRL", 6m));
            Frankfurter.Down = true;
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "USD");
            await CreateTransactionAsync(user, 100m, new DateTime(2003, 6, 10));
            await UseCurrencyAsync(user, "BRL");

            var summary = await DashboardAsync(user, new DateTime(2003, 1, 1), new DateTime(2003, 12, 31));

            summary.TotalExpense.Should().Be(480m);
            summary.Approximate.Should().BeTrue();
            Frankfurter.Requests.Should().NotBeEmpty("a fonte falsa foi consultada, e não a internet");
        }

        [Fact]
        public async Task Dashboard_BeforeTheStartOfTheSeries_ShouldUseTheNearestRateAsApproximate()
        {
            await SeedRatesAsync(_api.Factory, new DateTime(1999, 1, 4), ("USD", 1.25m), ("BRL", 6m));
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "USD");
            await CreateTransactionAsync(user, 100m, new DateTime(1998, 12, 15)); // a fonte falsa responde 404 antes de 1999-01-04
            await UseCurrencyAsync(user, "BRL");

            var summary = await DashboardAsync(user, new DateTime(1998, 1, 1), new DateTime(1998, 12, 31));

            summary.TotalExpense.Should().Be(480m);
            summary.Approximate.Should().BeTrue();
        }

        [Fact]
        public async Task Dashboard_ForAFutureTransaction_ShouldUseTheLatestRateAsApproximate()
        {
            var today = DateTime.UtcNow.Date;
            await SeedRatesAsync(_api.Factory, today, ("USD", 1.25m), ("BRL", 6m));
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "USD");
            await CreateTransactionAsync(user, 100m, today.AddDays(20));
            await UseCurrencyAsync(user, "BRL");

            var summary = await DashboardAsync(user, today.AddDays(10), today.AddDays(30));

            summary.TotalExpense.Should().Be(480m);
            summary.Approximate.Should().BeTrue();
        }

        [Fact]
        public async Task Dashboard_WhenACurrencyHasNoRateAnywhere_ShouldLeaveItOutAndStillAnswer200()
        {
            // MXN nunca é cotada neste banco; a fonte também não tem nada
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "MXN");
            await CreateTransactionAsync(user, 100m, new DateTime(2004, 5, 5));
            await UseCurrencyAsync(user, "BRL");
            await CreateTransactionAsync(user, 40m, new DateTime(2004, 5, 5));

            var summary = await DashboardAsync(user, new DateTime(2004, 1, 1), new DateTime(2004, 12, 31));

            summary.TotalExpense.Should().Be(40m);
            summary.Approximate.Should().BeTrue();
        }

        [Fact]
        public async Task Dashboard_WhenTheRateIsOnlyInTheSource_ShouldFetchItOnDemandAndCacheIt()
        {
            Frankfurter.Publish(new DateTime(2005, 3, 10), ("USD", 1.25m), ("BRL", 6m));
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "USD");
            await CreateTransactionAsync(user, 100m, new DateTime(2005, 3, 10));
            await UseCurrencyAsync(user, "BRL");

            var summary = await DashboardAsync(user, new DateTime(2005, 1, 1), new DateTime(2005, 12, 31));

            summary.TotalExpense.Should().Be(480m);
            summary.Approximate.Should().BeFalse();
            Frankfurter.Requests.Should().NotBeEmpty();
            (await StoredRatesAsync(_api.Factory)).Should().Contain(r => r.RateDate == new DateTime(2005, 3, 10) && r.Currency == "USD");
        }

        [Fact]
        public async Task Dashboard_ShouldRoundOnlyTheTotalNotEachConvertedTransaction()
        {
            // 3 x (0,01 USD x 5,5) = 0,165 -> 0,17; arredondando cada uma seria 3 x 0,06 = 0,18
            foreach (var day in new[] { 1, 2, 3 })
                await SeedRatesAsync(_api.Factory, new DateTime(2006, 2, day), ("USD", 1m), ("BRL", 5.5m));
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "USD");
            foreach (var day in new[] { 1, 2, 3 })
                await CreateTransactionAsync(user, 0.01m, new DateTime(2006, 2, day));
            await UseCurrencyAsync(user, "BRL");

            var summary = await DashboardAsync(user, new DateTime(2006, 1, 1), new DateTime(2006, 12, 31));

            summary.TotalExpense.Should().Be(0.17m);
        }

        [Fact]
        public async Task Dashboard_InJpy_ShouldRoundToWholeUnitsAwayFromZero()
        {
            await SeedRatesAsync(_api.Factory, new DateTime(2007, 1, 10), ("USD", 1m), ("JPY", 150.5m));
            var (_, user) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(user, "USD");
            await CreateTransactionAsync(user, 1m, new DateTime(2007, 1, 10));
            await UseCurrencyAsync(user, "JPY");

            var summary = await DashboardAsync(user, new DateTime(2007, 1, 1), new DateTime(2007, 12, 31));

            summary.Currency.Should().Be("JPY");
            summary.TotalExpense.Should().Be(151m);
        }

        [Fact]
        public async Task Dashboard_AsAdministratorWithUsersInDifferentCurrencies_ShouldSumInBrl()
        {
            // Falha 17
            await SeedRatesAsync(_api.Factory, new DateTime(2008, 5, 5), ("USD", 1.25m), ("BRL", 6m));
            var (brlId, brl) = await _api.NewUserClientAsync();
            var (usdId, usd) = await _api.NewUserClientAsync();
            var (eurId, eur) = await _api.NewUserClientAsync();
            await UseCurrencyAsync(usd, "USD");
            await UseCurrencyAsync(eur, "EUR");
            await CreateTransactionAsync(brl, 100m, new DateTime(2008, 5, 5));
            await CreateTransactionAsync(usd, 10m, new DateTime(2008, 5, 5));
            await CreateTransactionAsync(eur, 10m, new DateTime(2008, 5, 5));
            var admin = await _api.AdminClientAsync();

            var all = await DashboardAsync(admin, new DateTime(2008, 1, 1), new DateTime(2008, 12, 31));
            var onlyUsd = await DashboardAsync(admin, new DateTime(2008, 1, 1), new DateTime(2008, 12, 31), usdId);

            all.Currency.Should().Be("BRL");
            all.TotalExpense.Should().Be(100m + 48m + 60m);
            onlyUsd.Currency.Should().Be("USD");
            onlyUsd.TotalExpense.Should().Be(10m);
            (await DashboardAsync(eur, new DateTime(2008, 1, 1), new DateTime(2008, 12, 31))).Currency.Should().Be("EUR");
            brlId.Should().NotBeNullOrEmpty();
            eurId.Should().NotBeNullOrEmpty();
        }

        private sealed record LoginToken(string Token);
    }
}
