using FamilyVaultApi.Models.Dto.Requests.Dashboard;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Services.IService;
using FamilyVaultApi.Services.Service;
using FamilyVaultApi.UnitTests.Helpers;
using FluentAssertions;
using Moq;

namespace FamilyVaultApi.UnitTests.Services
{
    public class DashboardServiceTests
    {
        private readonly Mock<IDashboardRepository> _repositoryMock;
        private readonly Mock<IExchangeRateService> _ratesMock;
        private readonly Dictionary<(DateTime Date, string Currency), ExchangeRateResult> _rates = new();
        private readonly DashboardService _service;

        public DashboardServiceTests()
        {
            _repositoryMock = new Mock<IDashboardRepository>();
            _repositoryMock
                .Setup(x => x.GetUserCurrencyAsync(It.IsAny<string>()))
                .ReturnsAsync("BRL");
            _repositoryMock
                .Setup(x => x.GetAggregatesAsync(It.IsAny<DashboardQueryRequestDto>()))
                .ReturnsAsync(new List<DashboardAggregate>());

            // Cotação por (data, moeda) para a moeda alvo pedida; o que o teste não cadastrou fica de fora do lote
            _ratesMock = new Mock<IExchangeRateService>();
            _ratesMock
                .Setup(x => x.GetBatchAsync(It.IsAny<string>(), It.IsAny<IEnumerable<(DateTime Date, string Currency)>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string to, IEnumerable<(DateTime Date, string Currency)> pairs, CancellationToken _) =>
                    new ConvertBatch(to, _rates.ToDictionary(r => r.Key, r => r.Value)));

            _service = new DashboardService(_repositoryMock.Object, _ratesMock.Object);
        }

        // ── GetSummaryAsync ──────────────────────────────────────────────────

        [Fact]
        public async Task GetSummaryAsync_WhenQueryIsNull_ShouldUseDefaultQuery()
        {

            _repositoryMock
                .Setup(x => x.GetAggregatesAsync(It.IsAny<DashboardQueryRequestDto>()))
                .ReturnsAsync(new List<DashboardAggregate>());

            var result = await _service.GetSummaryAsync(null!, ClaimsPrincipalTestHelper.CreateAdmin());

            result.TotalExpense.Should().Be(0);
            _repositoryMock.Verify(x => x.GetAggregatesAsync(It.IsAny<DashboardQueryRequestDto>()), Times.Once);
        }

        [Fact]
        public async Task GetSummaryAsync_AsAdmin_ShouldNotOverrideProvidedUserId()
        {
            var query = new DashboardQueryRequestDto { UserId = "target-user" };

            _repositoryMock
                .Setup(x => x.GetAggregatesAsync(It.Is<DashboardQueryRequestDto>(q => q.UserId == "target-user")))
                .ReturnsAsync(new List<DashboardAggregate>());

            var result = await _service.GetSummaryAsync(query, ClaimsPrincipalTestHelper.CreateAdmin("admin-1"));

            result.TotalExpense.Should().Be(0);
            query.UserId.Should().Be("target-user");
        }

        [Fact]
        public async Task GetSummaryAsync_AsUser_ShouldOverrideUserIdWithCallerId()
        {
            var query = new DashboardQueryRequestDto { UserId = "someone-else" };

            _repositoryMock
                .Setup(x => x.GetAggregatesAsync(It.Is<DashboardQueryRequestDto>(q => q.UserId == "user-1")))
                .ReturnsAsync(new List<DashboardAggregate>());

            var result = await _service.GetSummaryAsync(query, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            result.TotalExpense.Should().Be(0);
            query.UserId.Should().Be("user-1");
        }

        [Fact]
        public async Task GetSummaryAsync_AsDemo_ShouldRestrictToDemoUsers()
        {
            _repositoryMock
                .Setup(x => x.GetAggregatesAsync(It.IsAny<DashboardQueryRequestDto>()))
                .ReturnsAsync(new List<DashboardAggregate>());

            await _service.GetSummaryAsync(new DashboardQueryRequestDto(), ClaimsPrincipalTestHelper.CreateDemoAdmin());

            _repositoryMock.Verify(x => x.GetAggregatesAsync(It.Is<DashboardQueryRequestDto>(q => q.DemoOnly)), Times.Once);
        }

        [Fact]
        public async Task GetSummaryAsync_AsAdmin_ShouldNotRestrictToDemoUsers()
        {
            _repositoryMock
                .Setup(x => x.GetAggregatesAsync(It.IsAny<DashboardQueryRequestDto>()))
                .ReturnsAsync(new List<DashboardAggregate>());

            await _service.GetSummaryAsync(new DashboardQueryRequestDto(), ClaimsPrincipalTestHelper.CreateAdmin());

            _repositoryMock.Verify(x => x.GetAggregatesAsync(It.Is<DashboardQueryRequestDto>(q => !q.DemoOnly)), Times.Once);
        }

        // ── GetSummaryAsync — default date range ────────────────────────────

        [Fact]
        public async Task GetSummaryAsync_WhenNoDateRangeProvided_ShouldDefaultToCurrentMonth()
        {
            var now = DateTime.UtcNow;
            var expectedStart = new DateOnly(now.Year, now.Month, 1);
            var expectedEnd = expectedStart.AddMonths(1).AddDays(-1);
            var query = new DashboardQueryRequestDto();

            _repositoryMock
                .Setup(x => x.GetAggregatesAsync(It.IsAny<DashboardQueryRequestDto>()))
                .ReturnsAsync(new List<DashboardAggregate>());

            await _service.GetSummaryAsync(query, ClaimsPrincipalTestHelper.CreateAdmin());

            query.StartDate.Should().Be(expectedStart);
            query.EndDate.Should().Be(expectedEnd);
        }

        [Fact]
        public async Task GetSummaryAsync_WhenOnlyStartDateProvided_ShouldLeaveEndDateOpen()
        {
            var startDate = new DateOnly(2026, 3, 10);
            var query = new DashboardQueryRequestDto { StartDate = startDate };

            _repositoryMock
                .Setup(x => x.GetAggregatesAsync(It.IsAny<DashboardQueryRequestDto>()))
                .ReturnsAsync(new List<DashboardAggregate>());

            await _service.GetSummaryAsync(query, ClaimsPrincipalTestHelper.CreateAdmin());

            query.StartDate.Should().Be(startDate);
            query.EndDate.Should().BeNull();
        }

        [Fact]
        public async Task GetSummaryAsync_WhenOnlyEndDateProvided_ShouldLeaveStartDateOpen()
        {
            var endDate = new DateOnly(2026, 3, 10);
            var query = new DashboardQueryRequestDto { EndDate = endDate };

            _repositoryMock
                .Setup(x => x.GetAggregatesAsync(It.IsAny<DashboardQueryRequestDto>()))
                .ReturnsAsync(new List<DashboardAggregate>());

            await _service.GetSummaryAsync(query, ClaimsPrincipalTestHelper.CreateAdmin());

            query.StartDate.Should().BeNull();
            query.EndDate.Should().Be(endDate);
        }

        [Fact]
        public async Task GetSummaryAsync_WhenBothDatesProvided_ShouldNotOverride()
        {
            var startDate = new DateOnly(2026, 1, 1);
            var endDate = new DateOnly(2026, 1, 31);
            var query = new DashboardQueryRequestDto { StartDate = startDate, EndDate = endDate };

            _repositoryMock
                .Setup(x => x.GetAggregatesAsync(It.IsAny<DashboardQueryRequestDto>()))
                .ReturnsAsync(new List<DashboardAggregate>());

            await _service.GetSummaryAsync(query, ClaimsPrincipalTestHelper.CreateAdmin());

            query.StartDate.Should().Be(startDate);
            query.EndDate.Should().Be(endDate);
        }

        [Fact]
        public async Task GetSummaryAsync_WhenNoDateRangeProvided_ShouldSendFirstAndLastDayOfCurrentMonthToRepository()
        {
            var now = DateTime.UtcNow;
            var expectedStart = new DateOnly(now.Year, now.Month, 1);
            var expectedEnd = new DateOnly(now.Year, now.Month, DateTime.DaysInMonth(now.Year, now.Month));
            DashboardQueryRequestDto? received = null;

            _repositoryMock
                .Setup(x => x.GetAggregatesAsync(It.IsAny<DashboardQueryRequestDto>()))
                .Callback<DashboardQueryRequestDto>(q => received = q)
                .ReturnsAsync(new List<DashboardAggregate>());

            await _service.GetSummaryAsync(new DashboardQueryRequestDto(), ClaimsPrincipalTestHelper.CreateAdmin());

            received.Should().NotBeNull();
            received!.StartDate.Should().Be(expectedStart);
            received.EndDate.Should().Be(expectedEnd);
        }

        [Fact]
        public async Task GetSummaryAsync_WhenOnlyOneDateProvided_ShouldSendOtherDateAsNullToRepository()
        {
            DashboardQueryRequestDto? received = null;

            _repositoryMock
                .Setup(x => x.GetAggregatesAsync(It.IsAny<DashboardQueryRequestDto>()))
                .Callback<DashboardQueryRequestDto>(q => received = q)
                .ReturnsAsync(new List<DashboardAggregate>());

            await _service.GetSummaryAsync(
                new DashboardQueryRequestDto { StartDate = new DateOnly(2026, 3, 10) },
                ClaimsPrincipalTestHelper.CreateAdmin());

            received!.StartDate.Should().Be(new DateOnly(2026, 3, 10));
            received.EndDate.Should().BeNull();
        }

        // ── Moeda: alvo, conversão pela data e arredondamento ───────────────

        private static readonly DateTime Jan = new(2024, 1, 5);
        private static readonly DateTime Feb = new(2024, 2, 2);
        private static readonly DateTime Mar = new(2024, 3, 1);

        private static DashboardAggregate Aggregate(DateTime date, string currency, decimal total,
            TransactionTypeCode type = TransactionTypeCode.Expense, int categoryId = 1) =>
            new(date, currency, categoryId, "Categoria " + categoryId, type == TransactionTypeCode.Expense ? 1 : 2, type, type.ToString(), total);

        private void GivenAggregates(params DashboardAggregate[] aggregates) =>
            _repositoryMock
                .Setup(x => x.GetAggregatesAsync(It.IsAny<DashboardQueryRequestDto>()))
                .ReturnsAsync(aggregates.ToList());

        private void GivenRate(DateTime date, string currency, decimal rate, bool approximate = false) =>
            _rates[(date, currency)] = new ExchangeRateResult(rate, approximate);

        private static DashboardQueryRequestDto Range() =>
            new() { StartDate = new DateOnly(2024, 1, 1), EndDate = new DateOnly(2024, 12, 31) };

        [Fact]
        public async Task GetSummaryAsync_AsAdminWithoutUserFilter_ShouldUseBrlAndNotLookUpAUserCurrency()
        {
            var result = await _service.GetSummaryAsync(Range(), ClaimsPrincipalTestHelper.CreateAdmin());

            result.Currency.Should().Be("BRL");
            _repositoryMock.Verify(x => x.GetUserCurrencyAsync(It.IsAny<string>()), Times.Never);
            _ratesMock.Verify(x => x.GetBatchAsync("BRL", It.IsAny<IEnumerable<(DateTime Date, string Currency)>>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task GetSummaryAsync_AsAdminFilteringAUser_ShouldUseThatUsersCurrency()
        {
            _repositoryMock.Setup(x => x.GetUserCurrencyAsync("target-user")).ReturnsAsync("USD");
            var query = Range();
            query.UserId = "target-user";

            var result = await _service.GetSummaryAsync(query, ClaimsPrincipalTestHelper.CreateAdmin());

            result.Currency.Should().Be("USD");
            _ratesMock.Verify(x => x.GetBatchAsync("USD", It.IsAny<IEnumerable<(DateTime Date, string Currency)>>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task GetSummaryAsync_AsUser_ShouldUseTheCallersCurrencyEvenWhenAskingForAnotherUser()
        {
            _repositoryMock.Setup(x => x.GetUserCurrencyAsync("user-1")).ReturnsAsync("EUR");
            var query = Range();
            query.UserId = "someone-else";

            var result = await _service.GetSummaryAsync(query, ClaimsPrincipalTestHelper.CreateUser("user-1"));

            result.Currency.Should().Be("EUR");
            _repositoryMock.Verify(x => x.GetUserCurrencyAsync("someone-else"), Times.Never);
        }

        [Fact]
        public async Task GetSummaryAsync_WithoutTransactions_ShouldReturnZeroedTotalsNotApproximate()
        {
            var result = await _service.GetSummaryAsync(Range(), ClaimsPrincipalTestHelper.CreateAdmin());

            result.TotalExpense.Should().Be(0);
            result.TotalIncome.Should().Be(0);
            result.Balance.Should().Be(0);
            result.ByCategory.Should().BeEmpty();
            result.Approximate.Should().BeFalse();
        }

        [Fact]
        public async Task GetSummaryAsync_AfterChangingCurrency_ShouldConvertEachDateByItsOwnRate()
        {
            // O usuário lançou em USD e trocou para BRL: cada dia vale pela cotação do próprio dia
            _repositoryMock.Setup(x => x.GetUserCurrencyAsync("user-1")).ReturnsAsync("BRL");
            GivenAggregates(Aggregate(Jan, "USD", 100m), Aggregate(Feb, "USD", 100m), Aggregate(Mar, "BRL", 50m));
            GivenRate(Jan, "USD", 5m);
            GivenRate(Feb, "USD", 6m);

            var result = await _service.GetSummaryAsync(Range(), ClaimsPrincipalTestHelper.CreateUser("user-1"));

            result.TotalExpense.Should().Be(100m * 5m + 100m * 6m + 50m);
            result.Approximate.Should().BeFalse();
        }

        [Fact]
        public async Task GetSummaryAsync_WhenARateChangesLater_ShouldNotChangeTheHistoricalTotal()
        {
            _repositoryMock.Setup(x => x.GetUserCurrencyAsync("user-1")).ReturnsAsync("BRL");
            GivenAggregates(Aggregate(Jan, "USD", 100m));
            GivenRate(Jan, "USD", 5m);
            var before = await _service.GetSummaryAsync(Range(), ClaimsPrincipalTestHelper.CreateUser("user-1"));

            GivenRate(Mar, "USD", 9m); // cotação nova de outra data não mexe em janeiro
            var after = await _service.GetSummaryAsync(Range(), ClaimsPrincipalTestHelper.CreateUser("user-1"));

            after.TotalExpense.Should().Be(before.TotalExpense).And.Be(500m);
        }

        [Fact]
        public async Task GetSummaryAsync_ShouldRoundOnlyTheTotalNotEachConvertedLine()
        {
            // 3 x (0,01 USD x 5,5) = 0,165 -> 0,17; arredondando cada linha seria 3 x 0,06 = 0,18
            GivenAggregates(Aggregate(Jan, "USD", 0.01m), Aggregate(Feb, "USD", 0.01m), Aggregate(Mar, "USD", 0.01m));
            GivenRate(Jan, "USD", 5.5m);
            GivenRate(Feb, "USD", 5.5m);
            GivenRate(Mar, "USD", 5.5m);

            var result = await _service.GetSummaryAsync(Range(), ClaimsPrincipalTestHelper.CreateAdmin());

            result.TotalExpense.Should().Be(0.17m);
            result.ByCategory.Single().Total.Should().Be(0.17m);
        }

        [Fact]
        public async Task GetSummaryAsync_ShouldRoundByTheDecimalsOfTheTargetCurrencyAwayFromZero()
        {
            // Alvo JPY (0 casa): 150,5 -> 151 (arredondar para o par daria 150)
            _repositoryMock.Setup(x => x.GetUserCurrencyAsync("user-1")).ReturnsAsync("JPY");
            GivenAggregates(Aggregate(Jan, "USD", 1m));
            GivenRate(Jan, "USD", 150.5m);

            var result = await _service.GetSummaryAsync(Range(), ClaimsPrincipalTestHelper.CreateUser("user-1"));

            result.Currency.Should().Be("JPY");
            result.TotalExpense.Should().Be(151m);
            result.Balance.Should().Be(-151m);
        }

        [Fact]
        public async Task GetSummaryAsync_WithIncomeAndExpense_ShouldComputeBalanceFromTheConvertedTotals()
        {
            GivenAggregates(
                Aggregate(Jan, "USD", 200m, TransactionTypeCode.Income, categoryId: 10),
                Aggregate(Jan, "EUR", 50m, TransactionTypeCode.Expense, categoryId: 2));
            GivenRate(Jan, "USD", 5m);
            GivenRate(Jan, "EUR", 6m);

            var result = await _service.GetSummaryAsync(Range(), ClaimsPrincipalTestHelper.CreateAdmin());

            result.TotalIncome.Should().Be(1000m);
            result.TotalExpense.Should().Be(300m);
            result.Balance.Should().Be(700m);
            result.ByCategory.Select(c => c.CategoryId).Should().Equal(10, 2); // maior total primeiro
        }

        [Fact]
        public async Task GetSummaryAsync_WhenARateIsApproximate_ShouldMarkTheSummaryApproximate()
        {
            GivenAggregates(Aggregate(Jan, "USD", 100m));
            GivenRate(Jan, "USD", 5m, approximate: true);

            var result = await _service.GetSummaryAsync(Range(), ClaimsPrincipalTestHelper.CreateAdmin());

            result.TotalExpense.Should().Be(500m);
            result.Approximate.Should().BeTrue();
        }

        [Fact]
        public async Task GetSummaryAsync_WhenACurrencyHasNoRateAtAll_ShouldLeaveItOutAndBeApproximate()
        {
            GivenAggregates(Aggregate(Jan, "USD", 100m), Aggregate(Jan, "BRL", 40m));
            // sem cotação de USD

            var result = await _service.GetSummaryAsync(Range(), ClaimsPrincipalTestHelper.CreateAdmin());

            result.TotalExpense.Should().Be(40m); // só o que já está na moeda alvo
            result.Approximate.Should().BeTrue();
        }

        [Fact]
        public async Task GetSummaryAsync_WhenNoRateExistsForAnyCurrency_ShouldNotThrow()
        {
            GivenAggregates(Aggregate(Jan, "USD", 100m));

            var act = () => _service.GetSummaryAsync(Range(), ClaimsPrincipalTestHelper.CreateAdmin());

            var result = (await act.Should().NotThrowAsync()).Subject;
            result.TotalExpense.Should().Be(0);
            result.Approximate.Should().BeTrue();
        }

        [Fact]
        public async Task GetSummaryAsync_AsAdminWithUsersInDifferentCurrencies_ShouldSumEverythingInBrl()
        {
            GivenAggregates(Aggregate(Jan, "BRL", 100m), Aggregate(Jan, "USD", 10m), Aggregate(Jan, "EUR", 10m));
            GivenRate(Jan, "USD", 5m);
            GivenRate(Jan, "EUR", 6m);

            var result = await _service.GetSummaryAsync(Range(), ClaimsPrincipalTestHelper.CreateAdmin());

            result.Currency.Should().Be("BRL");
            result.TotalExpense.Should().Be(100m + 50m + 60m);
        }
    }
}
