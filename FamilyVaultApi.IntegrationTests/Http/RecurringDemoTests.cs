using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FamilyVaultApi.Middleware;
using FluentAssertions;
using static FamilyVaultApi.IntegrationTests.Http.RecurringApi;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // A conta demo é somente leitura também para a recorrência
    public class RecurringDemoTests : IClassFixture<DemoApiFixture>
    {
        private readonly DemoApiFixture _api;

        public RecurringDemoTests(DemoApiFixture api) => _api = api;

        [Theory]
        [InlineData("POST", "/api/recurring-transaction")]
        [InlineData("PUT", "/api/recurring-transaction/1")]
        [InlineData("DELETE", "/api/recurring-transaction/1")]
        [InlineData("POST", "/api/recurring-transaction/1/pause")]
        [InlineData("POST", "/api/recurring-transaction/1/resume")]
        [InlineData("POST", "/api/recurring-transaction/1/replace")]
        public async Task Writes_WhenCallerIsDemo_ShouldAnswer403ReadOnly(string method, string path)
        {
            var demo = await DemoClientAsync();

            var response = await demo.SendAsync(new HttpRequestMessage(new HttpMethod(method), path)
            {
                Content = JsonContent.Create(Body("Demo", "2026-12-10"))
            });

            response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await response.ReadEnvelopeAsync<object>()).Message.Should().Be(DemoReadOnlyMiddleware.Message);
        }

        [Fact]
        public async Task List_WhenCallerIsDemo_ShouldAnswer200ButNeverShowARealUsersRecurring()
        {
            var (_, user) = await _api.UserClientAsync(0);
            var real = await CreateAsync(user, $"Real-{Guid.NewGuid():N}", DateTime.UtcNow.Date.AddDays(1).ToString("yyyy-MM-dd"));
            var demo = await DemoClientAsync();

            var response = await demo.GetAsync("/api/recurring-transaction?pageSize=100");

            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var page = (await response.ReadEnvelopeAsync<PagedPart<RecurringData>>()).Data!;
            page.Items.Should().NotContain(r => r.RecurringTransactionId == real.RecurringTransactionId);
        }

        private async Task<HttpClient> DemoClientAsync()
        {
            var response = await _api.AnonymousClient().PostAsJsonAsync("/api/app/login",
                new { email = DemoApiFixture.DemoEmail, password = DemoApiFixture.DemoPassword });
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var token = (await response.ReadEnvelopeAsync<AuthData>()).Data!.Token;
            var client = _api.AnonymousClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client;
        }

        private sealed record AuthData(string UserId, string Token);
    }
}
