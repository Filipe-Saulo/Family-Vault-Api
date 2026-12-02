using FamilyVaultApi.Data;
using FamilyVaultApi.Data.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using FamilyVaultApi.IntegrationTests.Http;
using FamilyVaultApi.Services.IService;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FamilyVaultApi.IntegrationTests
{
    // Sobe a API no ambiente "Testing" com SQLite em memória no lugar do SQL Server.
    // O schema (com os papéis do HasData) é criado antes da subida, porque o Program
    // roda o AdminSeeder logo depois do Build.
    public class FamilyVaultApiFactory : WebApplicationFactory<Program>
    {
        private const string JwtKey = "integration-tests-jwt-key-with-32-plus-bytes";
        // Chave fixa só dos testes (32 bytes em base64); a real fica em user-secrets ou Gmail__TokenEncryptionKey
        public const string GmailTokenKey = "dGVzdGVzLWRlLWludGVncmFjYW8tY2hhdmUtMzJieXQ=";
        public const string AppReturnUrl = "familyvault://gmail";
        public const string WebReturnUrl = "http://localhost:5173/gmail";

        // Conexão só para manter o banco em memória vivo; cada DbContext abre a própria
        private readonly SqliteConnection _keepAlive;
        private readonly string _connectionString;
        private readonly string? _adminEmail;
        private readonly string? _adminPassword;
        private readonly IDictionary<string, string?>? _settings;
        private readonly Action<DbContextOptionsBuilder>? _configureDatabase;

        // Extrator falso das contas por upload: o teste configura o resultado por marcador nos bytes
        public FakeChargeExtractor ChargeExtractor { get; } = new();

        // Intérprete falso do cadastro por voz (a API real só o registra com Ai:ApiKey)
        public FakeAssistantInterpreter AssistantInterpreter { get; } = new();

        // Gmail falso: o teste monta a caixa de e-mail e as autorizações
        public FakeGmailApiClient GmailClient { get; } = new();

        // Frankfurter falsa: nenhum teste chama a internet; URL fora do formato lança UnexpectedFrankfurterRequestException
        public FakeFrankfurterHandler Frankfurter { get; } = new();

        public FamilyVaultApiFactory(string? adminEmail, string? adminPassword, Action<DatabaseContext>? seedBeforeStartup = null,
            IDictionary<string, string?>? settings = null, Action<DbContextOptionsBuilder>? configureDatabase = null)
        {
            _settings = settings;
            _configureDatabase = configureDatabase;
            _adminEmail = adminEmail;
            _adminPassword = adminPassword;

            // Banco em memória nomeado e compartilhado: vive enquanto _keepAlive estiver aberta, e requisições
            // simultâneas usam conexões próprias (uma SqliteConnection não pode ser usada por duas threads ao mesmo tempo)
            _connectionString = $"DataSource=file:{Guid.NewGuid():N}?mode=memory&cache=shared";
            _keepAlive = new SqliteConnection(_connectionString);
            _keepAlive.Open();

            using var context = new DatabaseContext(BuildOptions());
            context.Database.EnsureCreated();
            seedBeforeStartup?.Invoke(context);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("JwtSettings:Key", JwtKey);
            builder.UseSetting("AdminSeed:Email", _adminEmail ?? string.Empty);
            builder.UseSetting("AdminSeed:Password", _adminPassword ?? string.Empty);

            // O worker concorreria com os requests no SQLite; os testes processam à mão.
            // Limites do dia folgados por padrão (usuários de teste são reaproveitados); o teste do limite sobrescreve.
            builder.UseSetting("Charges:Worker:Enabled", "false");
            builder.UseSetting("ExchangeRates:WorkerEnabled", "false");
            builder.UseSetting("Charges:Worker:RetryDelaySeconds", "0");
            builder.UseSetting("Charges:DailyLimits:PerUser", "1000");
            builder.UseSetting("Charges:DailyLimits:Total", "100000");
            // Gmail ligado com credenciais de mentira; o cliente do Google é trocado pelo falso abaixo
            builder.UseSetting("Gmail:ClientId", "test-client-id");
            builder.UseSetting("Gmail:ClientSecret", "test-client-secret");
            builder.UseSetting("Gmail:TokenEncryptionKey", GmailTokenKey);
            builder.UseSetting("Gmail:RedirectUri", "https://localhost/api/gmail/callback");
            builder.UseSetting("Gmail:AllowedReturnUrls:0", AppReturnUrl);
            builder.UseSetting("Gmail:AllowedReturnUrls:1", WebReturnUrl);
            builder.UseSetting("Gmail:ManualScanMinIntervalSeconds", "0");
            foreach (var (key, value) in _settings ?? new Dictionary<string, string?>())
                builder.UseSetting(key, value);

            builder.ConfigureServices(services =>
            {
                // configureDatabase: ajuste do teste por cima do SQLite (ex.: execution strategy e interceptor de falha)
                services.AddDbContext<DatabaseContext>(options =>
                {
                    options.UseSqlite(_connectionString);
                    options.ReplaceService<IModelCustomizer, SqliteDecimalAsDoubleCustomizer>();
                    _configureDatabase?.Invoke(options);
                });
                services.RemoveAll<IChargeExtractor>();
                services.AddSingleton<IChargeExtractor>(ChargeExtractor);
                services.AddHttpClient(FamilyVaultApi.Services.Service.FrankfurterExchangeRateSource.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => Frankfurter);
                services.RemoveAll<IAssistantInterpreter>();
                services.AddSingleton<IAssistantInterpreter>(AssistantInterpreter);
                services.RemoveAll<IGmailApiClient>();
                services.AddSingleton<IGmailApiClient>(GmailClient);
            });
        }

        public async Task<List<User>> GetAdministratorsAsync()
        {
            using var scope = Services.CreateScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            return (await userManager.GetUsersInRoleAsync("Administrator")).ToList();
        }

        public async Task<bool> CheckPasswordAsync(User user, string password)
        {
            using var scope = Services.CreateScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            return await userManager.CheckPasswordAsync(user, password);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
                _keepAlive.Dispose();
        }

        private DbContextOptions<DatabaseContext> BuildOptions() =>
            new DbContextOptionsBuilder<DatabaseContext>().UseSqlite(_connectionString)
                .ReplaceService<IModelCustomizer, SqliteDecimalAsDoubleCustomizer>().Options;
    }

    // O SQLite do EF não soma decimal (SUM do painel); só nos testes, as colunas decimal viram double no provedor
    public class SqliteDecimalAsDoubleCustomizer : ModelCustomizer
    {
        public SqliteDecimalAsDoubleCustomizer(ModelCustomizerDependencies dependencies) : base(dependencies) { }

        public override void Customize(ModelBuilder modelBuilder, DbContext context)
        {
            base.Customize(modelBuilder, context);

            foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetProperties()))
            {
                if (property.ClrType == typeof(decimal))
                    property.SetValueConverter(new ValueConverter<decimal, double>(v => (double)v, v => (decimal)v));
                else if (property.ClrType == typeof(decimal?))
                    property.SetValueConverter(new ValueConverter<decimal?, double?>(v => v == null ? null : (double?)v.Value, v => v == null ? null : (decimal?)v.Value));
            }
        }
    }
}
