using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using static FamilyVaultApi.IntegrationTests.Http.RecurringApi;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // Ferramenta MCP só leitura list_recurring_transactions
    public class RecurringMcpTests : IClassFixture<McpApiFixture>
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

        private readonly McpApiFixture _api;

        public RecurringMcpTests(McpApiFixture api) => _api = api;

        [Fact]
        public async Task ListRecurringTransactions_ShouldBeReadOnlyAndReturnOnlyTheTokenOwnersRecurring()
        {
            var (_, owner) = await _api.NewUserClientAsync();
            var (_, other) = await _api.NewUserClientAsync();
            var marker = Guid.NewGuid().ToString("N")[..8];
            var start = DateTime.UtcNow.Date.AddDays(1).ToString("yyyy-MM-dd");
            await CreateAsync(owner, $"dono {marker}", start);
            await CreateAsync(other, $"outro {marker}", start);
            await using var mcp = await ConnectAsync(await CreateTokenAsync(owner));

            var tools = await mcp.ListToolsAsync();
            var result = await CallAsync(mcp, "list_recurring_transactions", new());

            var tool = tools.Single(t => t.Name == "list_recurring_transactions");
            tool.ProtocolTool.Annotations!.ReadOnlyHint.Should().BeTrue();
            var descriptions = result.EnumerateArray().Select(i => i.GetProperty("description").GetString()).ToList();
            descriptions.Should().Contain($"dono {marker}");
            descriptions.Should().NotContain($"outro {marker}");
        }

        private static async Task<string> CreateTokenAsync(HttpClient client)
        {
            var response = await client.PostAsJsonAsync("/api/user/me/mcp-tokens", new { name = "recorrencia" });
            response.StatusCode.Should().Be(HttpStatusCode.Created);
            return (await response.ReadEnvelopeAsync<TokenData>()).Data!.Token;
        }

        private async Task<McpClient> ConnectAsync(string token)
        {
            var http = _api.AnonymousClient();
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(http.BaseAddress!, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp
            }, http, ownsHttpClient: true);

            return await McpClient.CreateAsync(transport);
        }

        private static async Task<JsonElement> CallAsync(McpClient mcp, string tool, Dictionary<string, object?> arguments)
        {
            var result = await mcp.CallToolAsync(tool, arguments);
            result.IsError.Should().NotBe(true, string.Join(" ", result.Content.OfType<TextContentBlock>().Select(c => c.Text)));
            var text = result.Content.OfType<TextContentBlock>().Single().Text;
            return JsonSerializer.Deserialize<JsonElement>(text, JsonOptions);
        }

        private sealed record TokenData(string Token);
    }
}
