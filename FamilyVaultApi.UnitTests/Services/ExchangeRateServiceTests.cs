using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Services.IService;
using FamilyVaultApi.Services.Service;
using FluentAssertions;
using Moq;

namespace FamilyVaultApi.UnitTests.Services
{
    public class ExchangeRateServiceTests
    {
        // Hoje nos testes: terça, 2026-12-01
        private static readonly DateTime Today = new(2026, 12, 1);

        private readonly List<ExchangeRate> _cache = new();
        private readonly Mock<IExchangeRateRepository> _repositoryMock = new();
        private readonly Mock<IExchangeRateSource> _sourceMock = new();
        private readonly ExchangeRateService _service;

        public ExchangeRateServiceTests()
        {
            // Repositório em memória com a semântica dos métodos (até a data / mais próxima / janela do painel)
            _repositoryMock
                .Setup(x => x.GetLatestOnOrBeforeAsync(It.IsAny<string>(), It.IsAny<DateTime>()))
                .ReturnsAsync((string currency, DateTime date) => _cache
                    .Where(r => r.Currency == currency && r.RateDate <= date.Date)
                    .OrderByDescending(r => r.RateDate)
                    .FirstOrDefault());

            _repositoryMock
                .Setup(x => x.GetNearestAsync(It.IsAny<string>(), It.IsAny<DateTime>()))
                .ReturnsAsync((string currency, DateTime date) => _cache
                    .Where(r => r.Currency == currency)
                    .OrderBy(r => Math.Abs((r.RateDate - date.Date).TotalDays))
                    .ThenByDescending(r => r.RateDate)
                    .FirstOrDefault());

            _repositoryMock
                .Setup(x => x.GetRatesForDatesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<IReadOnlyCollection<DateTime>>()))
                .ReturnsAsync((IReadOnlyCollection<string> currencies, IReadOnlyCollection<DateTime> dates) => _cache
                    .Where(r => currencies.Contains(r.Currency) && r.RateDate >= dates.Min().AddDays(-5) && r.RateDate <= dates.Max())
                    .ToList());

            _repositoryMock
                .Setup(x => x.UpsertAsync(It.IsAny<IReadOnlyCollection<ExchangeRate>>()))
                .Callback((IReadOnlyCollection<ExchangeRate> rates) =>
                {
                    foreach (var rate in rates)
                    {
                        _cache.RemoveAll(r => r.Currency == rate.Currency && r.RateDate == rate.RateDate);
                        _cache.Add(rate);
                    }
                })
                .Returns(Task.CompletedTask);

            // Fonte fora do ar por padrão: o teste que quer a fonte configura
            _sourceMock
                .Setup(x => x.GetForDateAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((IReadOnlyList<ExchangeRate>?)null);
            _sourceMock
                .Setup(x => x.GetRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((IReadOnlyList<ExchangeRate>?)null);

            _service = new ExchangeRateService(_repositoryMock.Object, _sourceMock.Object, new FixedTimeProvider(Today.AddHours(10)), new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
        }

        [Fact]
        public async Task GetRateAsync_WhenTheSourceFailed_ShouldNotCallItAgainForTheSameDateWithinTheBackoff()
        {
            var date = new DateTime(2024, 1, 5);
            Cache(new DateTime(2023, 12, 1), ("USD", 1.25m), ("BRL", 6m)); // longe: sem cotação exata

            var first = await _service.GetRateAsync("USD", "BRL", date, CancellationToken.None);
            var second = await _service.GetRateAsync("USD", "BRL", date, CancellationToken.None);

            first!.Approximate.Should().BeTrue();
            second!.Approximate.Should().BeTrue();
            _sourceMock.Verify(x => x.GetForDateAsync(date, It.IsAny<CancellationToken>()), Times.Once);
        }

        // ── GetRateAsync ─────────────────────────────────────────────────────

        [Fact]
        public async Task GetRateAsync_WhenSameCurrency_ShouldReturnOneWithoutTouchingCacheOrSource()
        {
            var result = await _service.GetRateAsync("BRL", "BRL", new DateTime(2024, 1, 5), CancellationToken.None);

            result.Should().Be(new FamilyVaultApi.Models.Internal.ExchangeRateResult(1m, false));
            _repositoryMock.VerifyNoOtherCalls();
            _sourceMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task GetRateAsync_CrossRate_ShouldBeTargetOverSourcePerEur()
        {
            Cache(new DateTime(2024, 1, 5), ("USD", 1.25m), ("BRL", 6m));

            var usdToBrl = await _service.GetRateAsync("USD", "BRL", new DateTime(2024, 1, 5), CancellationToken.None);
            var eurToBrl = await _service.GetRateAsync("EUR", "BRL", new DateTime(2024, 1, 5), CancellationToken.None);
            var brlToEur = await _service.GetRateAsync("BRL", "EUR", new DateTime(2024, 1, 5), CancellationToken.None);

            usdToBrl!.Rate.Should().Be(4.8m);
            usdToBrl.Approximate.Should().BeFalse();
            eurToBrl!.Rate.Should().Be(6m);
            brlToEur!.Rate.Should().Be(1m / 6m);
            _sourceMock.Verify(x => x.GetForDateAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task GetRateAsync_OnASaturday_ShouldUseTheFridayRateWithoutCallingTheSource()
        {
            Cache(new DateTime(2024, 1, 5), ("USD", 1.20m), ("BRL", 6m)); // sexta
            Cache(new DateTime(2024, 1, 4), ("USD", 9m), ("BRL", 9m));    // quinta: não pode valer

            var result = await _service.GetRateAsync("USD", "BRL", new DateTime(2024, 1, 6), CancellationToken.None); // sábado

            result!.Rate.Should().Be(5m);
            _sourceMock.Verify(x => x.GetForDateAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task GetRateAsync_WhenCacheIsEmpty_ShouldFetchTheDateFromTheSourceAndStoreIt()
        {
            var friday = new DateTime(2024, 1, 5);
            _sourceMock
                .Setup(x => x.GetForDateAsync(new DateTime(2024, 1, 20), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<ExchangeRate> { Rate(friday, "USD", 1.25m), Rate(friday, "BRL", 6m) });

            var result = await _service.GetRateAsync("USD", "BRL", new DateTime(2024, 1, 20), CancellationToken.None);

            result!.Rate.Should().Be(4.8m);
            result.Approximate.Should().BeFalse();
            _cache.Should().HaveCount(2); // gravou no cache para a próxima
        }

        [Fact]
        public async Task GetRateAsync_WhenSourceIsDown_ShouldUseTheNearestCachedAndBeApproximate()
        {
            Cache(new DateTime(2024, 1, 5), ("USD", 1.25m), ("BRL", 6m));

            var result = await _service.GetRateAsync("USD", "BRL", new DateTime(2024, 3, 20), CancellationToken.None);

            result.Should().NotBeNull();
            result!.Rate.Should().Be(4.8m);
            result.Approximate.Should().BeTrue();
        }

        [Fact]
        public async Task GetRateAsync_BeforeTheStartOfTheSeries_ShouldUseTheNearestAfterAndBeApproximate()
        {
            // 1999-01-04 é o primeiro dia da série do BCE; a fonte responde 404 (null) para antes dele
            Cache(new DateTime(1999, 1, 4), ("USD", 1.18m), ("GBP", 0.71m));

            var result = await _service.GetRateAsync("USD", "GBP", new DateTime(1998, 12, 15), CancellationToken.None);

            result.Should().NotBeNull();
            result!.Rate.Should().Be(0.71m / 1.18m);
            result.Approximate.Should().BeTrue();
        }

        [Fact]
        public async Task GetRateAsync_WhenTheDateIsInTheFuture_ShouldUseTheLatestAndBeApproximate()
        {
            Cache(new DateTime(2026, 11, 30), ("USD", 1.25m), ("BRL", 6m));

            var result = await _service.GetRateAsync("USD", "BRL", Today.AddDays(30), CancellationToken.None);

            result!.Rate.Should().Be(4.8m);
            result.Approximate.Should().BeTrue();
            _sourceMock.Verify(x => x.GetForDateAsync(It.Is<DateTime>(d => d > Today), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task GetRateAsync_WhenThereIsNoRateAnywhere_ShouldReturnNullInsteadOfThrowing()
        {
            var act = () => _service.GetRateAsync("USD", "BRL", new DateTime(2024, 1, 5), CancellationToken.None);

            (await act.Should().NotThrowAsync()).Subject.Should().BeNull();
        }

        [Fact]
        public async Task GetRateAsync_WhenOnlyOneOfTheCurrenciesHasRates_ShouldReturnNull()
        {
            Cache(new DateTime(2024, 1, 5), ("USD", 1.25m));

            var result = await _service.GetRateAsync("USD", "BRL", new DateTime(2024, 1, 5), CancellationToken.None);

            result.Should().BeNull();
        }

        [Fact]
        public async Task GetRateAsync_WhenTheSourceAnswersWithoutTheCurrency_ShouldFallBackToTheNearest()
        {
            Cache(new DateTime(2024, 1, 5), ("USD", 1.25m), ("BRL", 6m));
            _sourceMock
                .Setup(x => x.GetForDateAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<ExchangeRate> { Rate(new DateTime(2024, 3, 15), "GBP", 0.85m) });

            var result = await _service.GetRateAsync("USD", "BRL", new DateTime(2024, 3, 20), CancellationToken.None);

            result!.Rate.Should().Be(4.8m);
            result.Approximate.Should().BeTrue();
        }

        // ── GetBatchAsync (painel) ───────────────────────────────────────────

        [Fact]
        public async Task GetBatchAsync_ShouldResolveEachDateOfTheHistoryWithOneCacheRead()
        {
            Cache(new DateTime(2024, 1, 5), ("USD", 1.25m), ("BRL", 6m));
            Cache(new DateTime(2024, 2, 2), ("USD", 1.20m), ("BRL", 6m));

            var batch = await _service.GetBatchAsync("BRL", new[]
            {
                (new DateTime(2024, 1, 5), "USD"),
                (new DateTime(2024, 2, 2), "USD"),
                (new DateTime(2024, 2, 2), "BRL")
            }, CancellationToken.None);

            batch.TryGetRate("USD", new DateTime(2024, 1, 5), out var january).Should().BeTrue();
            batch.TryGetRate("USD", new DateTime(2024, 2, 2), out var february).Should().BeTrue();
            batch.TryGetRate("BRL", new DateTime(2024, 2, 2), out var sameCurrency).Should().BeTrue();
            january.Rate.Should().Be(4.8m);   // cada data com a cotação do dia
            february.Rate.Should().Be(5m);
            sameCurrency.Rate.Should().Be(1m);
            january.Approximate.Should().BeFalse();
            _repositoryMock.Verify(x => x.GetRatesForDatesAsync(It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<IReadOnlyCollection<DateTime>>()), Times.Once);
            _repositoryMock.Verify(x => x.GetLatestOnOrBeforeAsync(It.IsAny<string>(), It.IsAny<DateTime>()), Times.Never);
        }

        [Fact]
        public async Task GetBatchAsync_OnAWeekend_ShouldUseTheFridayRate()
        {
            Cache(new DateTime(2024, 1, 5), ("USD", 1.25m), ("BRL", 6m));

            var batch = await _service.GetBatchAsync("BRL", new[] { (new DateTime(2024, 1, 7), "USD") }, CancellationToken.None); // domingo

            batch.TryGetRate("USD", new DateTime(2024, 1, 7), out var rate).Should().BeTrue();
            rate.Rate.Should().Be(4.8m);
            rate.Approximate.Should().BeFalse();
        }

        [Fact]
        public async Task GetBatchAsync_WhenSourceIsDownAndCacheIsFar_ShouldUseTheNearestAndBeApproximate()
        {
            Cache(new DateTime(2024, 1, 5), ("USD", 1.25m), ("BRL", 6m));

            var batch = await _service.GetBatchAsync("BRL", new[] { (new DateTime(2024, 6, 3), "USD") }, CancellationToken.None);

            batch.TryGetRate("USD", new DateTime(2024, 6, 3), out var rate).Should().BeTrue();
            rate.Rate.Should().Be(4.8m);
            rate.Approximate.Should().BeTrue();
        }

        [Fact]
        public async Task GetBatchAsync_WhenTheGapIsFilledBySource_ShouldFetchOneRangeAndBeExact()
        {
            var published = new DateTime(2024, 6, 3);
            _sourceMock
                .Setup(x => x.GetRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<ExchangeRate> { Rate(published, "USD", 1.10m), Rate(published, "BRL", 5.5m) });

            var batch = await _service.GetBatchAsync("BRL", new[] { (published, "USD") }, CancellationToken.None);

            batch.TryGetRate("USD", published, out var rate).Should().BeTrue();
            rate.Rate.Should().Be(5m);
            rate.Approximate.Should().BeFalse();
            _sourceMock.Verify(x => x.GetRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task GetBatchAsync_WithFutureDate_ShouldBeApproximate()
        {
            Cache(Today, ("USD", 1.25m), ("BRL", 6m));

            var future = Today.AddDays(15);
            var batch = await _service.GetBatchAsync("BRL", new[] { (future, "USD") }, CancellationToken.None);

            batch.TryGetRate("USD", future, out var rate).Should().BeTrue();
            rate.Rate.Should().Be(4.8m);
            rate.Approximate.Should().BeTrue();
        }

        [Fact]
        public async Task GetBatchAsync_WhenACurrencyHasNoRateAnywhere_ShouldLeaveItOutWithoutThrowing()
        {
            Cache(new DateTime(2024, 1, 5), ("USD", 1.25m), ("BRL", 6m));

            var batch = await _service.GetBatchAsync("BRL", new[]
            {
                (new DateTime(2024, 1, 5), "USD"),
                (new DateTime(2024, 1, 5), "MXN")
            }, CancellationToken.None);

            batch.TryGetRate("USD", new DateTime(2024, 1, 5), out _).Should().BeTrue();
            batch.TryGetRate("MXN", new DateTime(2024, 1, 5), out _).Should().BeFalse();
        }

        [Fact]
        public async Task GetBatchAsync_WhenAllPairsAreTheTargetCurrency_ShouldNotTouchCacheOrSource()
        {
            var batch = await _service.GetBatchAsync("BRL", new[] { (new DateTime(2024, 1, 5), "BRL") }, CancellationToken.None);

            batch.TryGetRate("BRL", new DateTime(2024, 1, 5), out var rate).Should().BeTrue();
            rate.Rate.Should().Be(1m);
            _repositoryMock.VerifyNoOtherCalls();
            _sourceMock.VerifyNoOtherCalls();
        }

        // ── helpers ──────────────────────────────────────────────────────────

        private void Cache(DateTime date, params (string Currency, decimal Rate)[] rates) =>
            _cache.AddRange(rates.Select(r => Rate(date, r.Currency, r.Rate)));

        private static ExchangeRate Rate(DateTime date, string currency, decimal ratePerEur) =>
            new() { RateDate = date, Currency = currency, RatePerEur = ratePerEur };

        private sealed class FixedTimeProvider : TimeProvider
        {
            private readonly DateTimeOffset _now;

            public FixedTimeProvider(DateTime utcNow) => _now = new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));

            public override DateTimeOffset GetUtcNow() => _now;
        }
    }
}
