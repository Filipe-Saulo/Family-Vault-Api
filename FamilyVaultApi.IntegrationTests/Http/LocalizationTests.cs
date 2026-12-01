using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FamilyVaultApi.Data;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Resources;
using FamilyVaultApi.Services.IService;
using FamilyVaultApi.Services.Service;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // Idioma da resposta pelo Accept-Language: pt-BR (padrão) e en
    public class LocalizationTests : IClassFixture<DemoApiFixture>
    {
        private static readonly CultureInfo English = new("en");
        private static readonly CultureInfo Portuguese = new("pt-BR");

        private readonly DemoApiFixture _api;

        public LocalizationTests(DemoApiFixture api) => _api = api;

        [Fact]
        public async Task Culture_WhenNoAcceptLanguage_ShouldAnswerInPortuguese()
        {
            var response = await _api.AnonymousClient().PostAsJsonAsync("/api/app/login", new { });

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await response.ReadEnvelopeAsync<object>()).Message.Should().Contain(Messages.Get("PasswordFieldRequired", Portuguese));
            ContentLanguage(response).Should().StartWith("pt");
        }

        [Theory]
        [InlineData("en-US")]
        [InlineData("en-GB")]
        [InlineData("en")]
        public async Task Culture_WhenAcceptLanguageIsEnglish_ShouldAnswerInEnglishWithContentLanguage(string language)
        {
            var response = await SendAsync(_api.AnonymousClient(), HttpMethod.Post, "/api/app/login", language, new { });

            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await response.ReadEnvelopeAsync<object>()).Message.Should().Contain(Messages.Get("PasswordFieldRequired", English));
            ContentLanguage(response).Should().Be("en");
        }

        [Theory]
        [InlineData("fr")]
        [InlineData("fr-FR,de;q=0.8")]
        public async Task Culture_WhenAcceptLanguageIsUnsupported_ShouldFallBackToPortuguese(string language)
        {
            var response = await SendAsync(_api.AnonymousClient(), HttpMethod.Post, "/api/app/login", language, new { });

            (await response.ReadEnvelopeAsync<object>()).Message.Should().Contain(Messages.Get("PasswordFieldRequired", Portuguese));
            ContentLanguage(response).Should().StartWith("pt");
        }

        [Fact]
        public async Task NotFound_WhenAcceptLanguageIsEnglish_ShouldAnswer404InEnglish()
        {
            var (_, user) = await _api.UserClientAsync(0);

            var english = await SendAsync(user, HttpMethod.Delete, "/api/transaction/987654", "en-US");
            var portuguese = await SendAsync(user, HttpMethod.Delete, "/api/transaction/987654", null);

            english.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await english.ReadEnvelopeAsync<object>()).Message.Should().Be(
                string.Format(English, Messages.Get("RecordNotFound", English), Messages.Get("EntityTransaction", English), 987654));
            (await portuguese.ReadEnvelopeAsync<object>()).Message.Should().Be(
                string.Format(Portuguese, Messages.Get("RecordNotFound", Portuguese), Messages.Get("EntityTransaction", Portuguese), 987654));
        }

        [Fact]
        public async Task Unauthorized_WhenAcceptLanguageIsEnglish_ShouldAnswer401InEnglish()
        {
            var response = await SendAsync(_api.AnonymousClient(), HttpMethod.Get, "/api/transaction", "en");

            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await response.ReadEnvelopeAsync<object>()).Message.Should().Be(Messages.Get("AccessDenied", English));
        }

        [Fact]
        public async Task DemoWrite_WhenAcceptLanguageIsEnglish_ShouldAnswer403ReadOnlyInEnglish()
        {
            var demo = await DemoClientAsync();

            var english = await SendAsync(demo, HttpMethod.Post, "/api/transaction", "en-US", new { });
            var portuguese = await SendAsync(demo, HttpMethod.Post, "/api/transaction", null, new { });

            english.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await english.ReadEnvelopeAsync<object>()).Message.Should().Be(Messages.Get("DemoReadOnly", English)).And.NotBe("Conta demo é somente leitura.");
            (await portuguese.ReadEnvelopeAsync<object>()).Message.Should().Be("Conta demo é somente leitura.");
        }

        [Fact]
        public async Task Failures_WhenReasonIsKnownPortuguese_ShouldBeTranslatedOnReadAndUnknownKeptAsIs()
        {
            var (userId, user) = await _api.UserClientAsync(1);
            var known = await AddFailedDocumentAsync(userId, "O PDF está protegido por senha.");
            var generic = await AddFailedDocumentAsync(userId, "Não foi possível processar o documento.");
            var unknown = await AddFailedDocumentAsync(userId, "Motivo que ninguém conhece.");

            var english = await FailuresAsync(user, "en-US");
            var portuguese = await FailuresAsync(user, null);

            english.Single(f => f.DocumentId == known).FailureReason.Should().Be(Messages.Get("ReasonPasswordProtected", English));
            english.Single(f => f.DocumentId == generic).FailureReason.Should().Be(Messages.Get("ReasonGenericFailure", English));
            english.Single(f => f.DocumentId == unknown).FailureReason.Should().Be("Motivo que ninguém conhece.");
            portuguese.Single(f => f.DocumentId == known).FailureReason.Should().Be("O PDF está protegido por senha.");
            portuguese.Single(f => f.DocumentId == unknown).FailureReason.Should().Be("Motivo que ninguém conhece.");
        }

        [Theory]
        [InlineData("en-US", true, false)]
        [InlineData(null, false, false)]
        [InlineData("en", true, true)]
        public async Task VerificationCode_ShouldBeWrittenInTheLanguageOfTheRequestThatAskedForIt(string? language, bool english, bool byEmail)
        {
            using var factory = new RecordingApiFactory();
            var client = factory.CreateClient();
            var destination = byEmail ? "codigo@exemplo.com" : "+5511987650999";
            var body = byEmail ? (object)new { email = destination } : new { phoneNumber = destination };

            var response = await SendAsync(client, HttpMethod.Post, "/api/register/code", language, body);

            response.IsSuccessStatusCode.Should().BeTrue();
            var sent = await factory.Sender.WaitForAsync(destination);
            var culture = english ? English : Portuguese;
            sent.Body.Should().Be(string.Format(culture, Messages.Get("VerificationBodyRegistration", culture), sent.Code));
            sent.Subject.Should().Be(Messages.Get("VerificationSubjectRegistration", culture));
            if (english)
                sent.Body.Should().NotContain("código");
            else
                sent.Body.Should().Contain("código");
        }

        private static string ContentLanguage(HttpResponseMessage response) =>
            response.Content.Headers.ContentLanguage.FirstOrDefault()
            ?? (response.Headers.TryGetValues("Content-Language", out var values) ? values.First() : string.Empty);

        private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, string? language, object? body = null)
        {
            var request = new HttpRequestMessage(method, path);
            if (body != null)
                request.Content = JsonContent.Create(body);
            if (language != null)
                request.Headers.TryAddWithoutValidation("Accept-Language", language);
            return await client.SendAsync(request);
        }

        private async Task<HttpClient> DemoClientAsync()
        {
            var login = await _api.AnonymousClient().PostAsJsonAsync("/api/app/login", new { email = DemoApiFixture.DemoEmail, password = DemoApiFixture.DemoPassword });
            login.StatusCode.Should().Be(HttpStatusCode.OK);
            var auth = (await login.ReadEnvelopeAsync<AuthData>()).Data!;
            var client = _api.AnonymousClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
            return client;
        }

        private async Task<int> AddFailedDocumentAsync(string userId, string reason)
        {
            using var scope = _api.Factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
            var document = new InboundDocument
            {
                UserId = userId,
                Source = InboundDocumentSource.Upload,
                ExternalId = $"upload:{Guid.NewGuid():N}",
                ReceivedAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow,
                Status = InboundDocumentStatus.Failed,
                FailureReason = reason
            };
            context.InboundDocuments.Add(document);
            await context.SaveChangesAsync();
            return document.InboundDocumentId;
        }

        private static async Task<List<FailureData>> FailuresAsync(HttpClient client, string? language)
        {
            var response = await SendAsync(client, HttpMethod.Get, "/api/charge/failures?PageSize=100", language);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await response.ReadEnvelopeAsync<PagedData<FailureData>>()).Data!.Items;
        }

        // Grava o texto no momento da entrega: o dispatcher entrega com a cultura da requisição que pediu o código
        private sealed class LanguageRecordingSender : IVerificationCodeSender
        {
            private readonly ConcurrentQueue<SentCode> _sent = new();

            public Task SendAsync(VerificationCodeMessage message)
            {
                _sent.Enqueue(new SentCode(message.Destination, message.Code,
                    VerificationCodeTexts.Body(message.Purpose, message.Code), VerificationCodeTexts.Subject(message.Purpose)));
                return Task.CompletedTask;
            }

            public async Task<SentCode> WaitForAsync(string destination)
            {
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline)
                {
                    var found = _sent.LastOrDefault(s => s.Destination == destination);
                    if (found != null)
                        return found;
                    await Task.Delay(25);
                }

                throw new TimeoutException($"Nenhum código entregue para {destination}.");
            }
        }

        private sealed record SentCode(string Destination, string Code, string Body, string Subject);

        private sealed class RecordingApiFactory : FamilyVaultApiFactory
        {
            public LanguageRecordingSender Sender { get; } = new();

            public RecordingApiFactory() : base(null, null) { }

            protected override void ConfigureWebHost(IWebHostBuilder builder)
            {
                base.ConfigureWebHost(builder);
                builder.UseSetting("VerificationCode:SendLimit:PerDay", "5");
                builder.ConfigureServices(services =>
                {
                    services.AddKeyedSingleton<IVerificationCodeSender>(VerificationCodeQueue.SmsDeliveryKey, Sender);
                    services.AddKeyedSingleton<IVerificationCodeSender>(VerificationCodeQueue.EmailDeliveryKey, Sender);
                });
            }
        }

        private sealed record AuthData(string UserId, string Token, string? RefreshToken);
        private sealed record PagedData<T>(int TotalCount, List<T> Items);
        private sealed record FailureData(int DocumentId, string? FailureReason);
    }
}
