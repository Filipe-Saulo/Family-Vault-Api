using System.Net;
using FamilyVaultApi.Services.Service;
using FamilyVaultApi.UnitTests.Builders.Frankfurter;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FamilyVaultApi.UnitTests.Services
{
    public class FrankfurterExchangeRateSourceTests
    {
        private readonly FakeFrankfurterHandler _handler = new();
        private readonly FrankfurterExchangeRateSource _source;

        public FrankfurterExchangeRateSourceTests()
        {
            var factory = new Mock<IHttpClientFactory>();
            factory
                .Setup(x => x.CreateClient(FrankfurterExchangeRateSource.HttpClientName))
                .Returns(() => new HttpClient(_handler, disposeHandler: false) { BaseAddress = new Uri("https://api.frankfurter.dev/v1/") });

            _source = new FrankfurterExchangeRateSource(factory.Object, NullLogger<FrankfurterExchangeRateSource>.Instance);
        }

        [Fact]
        public async Task GetForDateAsync_WhenPublished_ShouldRequestTheDayFromEurAndParseTheRates()
        {
            _handler.Publish(new DateTime(2024, 1, 5), ("USD", 1.0921m), ("BRL", 5.3m), ("JPY", 157.5m));

            var result = await _source.GetForDateAsync(new DateTime(2024, 1, 5), CancellationToken.None);

            _handler.Requests.Should().Equal("2024-01-05?from=EUR");
            result.Should().NotBeNull();
            result!.Should().OnlyContain(r => r.RateDate == new DateTime(2024, 1, 5));
            result.Single(r => r.Currency == "USD").RatePerEur.Should().Be(1.0921m);
            result.Single(r => r.Currency == "BRL").RatePerEur.Should().Be(5.3m);
            result.Single(r => r.Currency == "JPY").RatePerEur.Should().Be(157.5m);
        }

        [Fact]
        public async Task GetForDateAsync_OnASaturday_ShouldKeepTheEffectiveDateOfTheResponse()
        {
            _handler.Publish(new DateTime(2024, 1, 5), ("USD", 1.0921m));

            var result = await _source.GetForDateAsync(new DateTime(2024, 1, 6), CancellationToken.None);

            result.Should().NotBeNull();
            result!.Should().OnlyContain(r => r.RateDate == new DateTime(2024, 1, 5)); // sexta
        }

        [Fact]
        public async Task GetForDateAsync_WithUnsupportedCurrenciesAndEur_ShouldStoreOnlyTheSupportedOnes()
        {
            _handler.Publish(new DateTime(2024, 1, 5), ("USD", 1.09m), ("ZAR", 20.1m), ("EUR", 1m), ("KRW", 1400m));

            var result = await _source.GetForDateAsync(new DateTime(2024, 1, 5), CancellationToken.None);

            result!.Select(r => r.Currency).Should().Equal("USD");
        }

        [Fact]
        public async Task GetRangeAsync_ShouldRequestTheRangeAndParseEachDay()
        {
            _handler
                .Publish(new DateTime(2024, 1, 2), ("USD", 1.10m))
                .Publish(new DateTime(2024, 1, 3), ("USD", 1.11m));

            var result = await _source.GetRangeAsync(new DateTime(2024, 1, 2), new DateTime(2024, 1, 5), CancellationToken.None);

            _handler.Requests.Should().Equal("2024-01-02..2024-01-05?from=EUR");
            result.Should().NotBeNull();
            result!.Should().HaveCount(2);
            result.Single(r => r.RateDate == new DateTime(2024, 1, 2)).RatePerEur.Should().Be(1.10m);
            result.Single(r => r.RateDate == new DateTime(2024, 1, 3)).RatePerEur.Should().Be(1.11m);
        }

        [Fact]
        public async Task GetLatestAsync_ShouldRequestLatestFromEur()
        {
            _handler.Publish(new DateTime(2024, 1, 5), ("USD", 1.0921m));

            var result = await _source.GetLatestAsync(CancellationToken.None);

            _handler.Requests.Should().Equal("latest?from=EUR");
            result.Should().ContainSingle().Which.Currency.Should().Be("USD");
        }

        [Fact]
        public async Task GetForDateAsync_BeforeTheStartOfTheSeries_ShouldReturnNull()
        {
            _handler.Publish(new DateTime(1999, 1, 4), ("USD", 1.18m));

            var result = await _source.GetForDateAsync(new DateTime(1999, 1, 2), CancellationToken.None);

            result.Should().BeNull(); // 404 da fonte: quem chama usa a cotação mais próxima
        }

        [Fact]
        public async Task GetForDateAsync_WhenTheSourceIsDown_ShouldReturnNullInsteadOfThrowing()
        {
            _handler.Down = true;

            var result = await _source.GetForDateAsync(new DateTime(2024, 1, 5), CancellationToken.None);

            result.Should().BeNull();
        }

        [Fact]
        public async Task GetForDateAsync_WhenTheRequestTimesOut_ShouldReturnNull()
        {
            _handler.TimesOut = true;

            var result = await _source.GetForDateAsync(new DateTime(2024, 1, 5), CancellationToken.None);

            result.Should().BeNull();
        }

        [Theory]
        [InlineData(HttpStatusCode.InternalServerError)]
        [InlineData(HttpStatusCode.BadGateway)]
        [InlineData(HttpStatusCode.TooManyRequests)]
        public async Task GetForDateAsync_WhenTheSourceAnswersAnError_ShouldReturnNull(HttpStatusCode status)
        {
            _handler.ForcedStatus = status;

            var result = await _source.GetForDateAsync(new DateTime(2024, 1, 5), CancellationToken.None);

            result.Should().BeNull();
        }

        [Theory]
        [InlineData("isto não é json")]
        [InlineData("{}")]
        [InlineData("{\"rates\":[]}")]
        [InlineData("{\"date\":\"ontem\",\"rates\":{\"USD\":1.1}}")]
        public async Task GetForDateAsync_WhenTheBodyIsInvalid_ShouldReturnNull(string body)
        {
            _handler.ForcedBody = body;

            var result = await _source.GetForDateAsync(new DateTime(2024, 1, 5), CancellationToken.None);

            result.Should().BeNull();
        }

        [Fact]
        public async Task GetForDateAsync_WhenTheCallerCancels_ShouldPropagateTheCancellation()
        {
            _handler.TimesOut = true;
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var act = () => _source.GetForDateAsync(new DateTime(2024, 1, 5), cts.Token);

            await act.Should().ThrowAsync<OperationCanceledException>();
        }

        [Fact]
        public async Task FakeHandler_WithAnUnexpectedUrl_ShouldFailLoudly()
        {
            using var client = new HttpClient(_handler, disposeHandler: false) { BaseAddress = new Uri("https://api.frankfurter.dev/v1/") };

            var act = () => client.GetAsync("outra-coisa?x=1");

            await act.Should().ThrowAsync<UnexpectedFrankfurterRequestException>();
        }
    }
}
