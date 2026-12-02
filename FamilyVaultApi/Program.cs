using Anthropic;
using AspNetCoreRateLimit;
using FamilyVaultApi.Common;
using FamilyVaultApi.Data;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Mcp;
using FamilyVaultApi.Mapping;
using FamilyVaultApi.Middleware;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Repositories.Repository;
using FamilyVaultApi.Services.IService;
using FamilyVaultApi.Services.Service;
using FamilyVaultApi.Resources;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Serilog;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Fail fast, before anything touches the database.
var jwtKey = builder.Configuration["JwtSettings:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
    throw new InvalidOperationException(
        "JwtSettings:Key ausente ou com menos de 32 bytes. Em desenvolvimento use 'dotnet user-secrets set \"JwtSettings:Key\" \"<32+ caracteres>\"'; nos demais ambientes, a variável JwtSettings__Key.");

// Em Development e Testing o código fica no log; nos demais ambientes a API não sobe sem os provedores de SMS e de e-mail
var useRealDelivery = !builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing");
if (useRealDelivery && new[] { "AccountSid", "AuthToken", "From" }.Any(name => string.IsNullOrWhiteSpace(builder.Configuration[$"Sms:Twilio:{name}"])))
    throw new InvalidOperationException(
        "Credenciais da Twilio ausentes. Defina as variáveis Sms__Twilio__AccountSid, Sms__Twilio__AuthToken e Sms__Twilio__From.");
if (useRealDelivery && new[] { "ApiKey", "From" }.Any(name => string.IsNullOrWhiteSpace(builder.Configuration[$"Email:Resend:{name}"])))
    throw new InvalidOperationException(
        "Credenciais do Resend ausentes. Defina as variáveis Email__Resend__ApiKey e Email__Resend__From.");


// Add services to the container.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
// No ambiente "Testing" o teste de integração registra o próprio banco (SQLite em memória).
if (!builder.Environment.IsEnvironment("Testing"))
{
    if (string.IsNullOrWhiteSpace(connectionString))
        throw new InvalidOperationException(
            "ConnectionStrings:DefaultConnection ausente. Em desenvolvimento use 'dotnet user-secrets set \"ConnectionStrings:DefaultConnection\" \"...\"'; nos demais ambientes, a variável ConnectionStrings__DefaultConnection.");

    builder.Services.AddDbContext<DatabaseContext>(options => SqlServerSetup.Configure(options, connectionString));
}

builder.Services.AddHttpContextAccessor();

// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options => {
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "Family Vault", Version = "v1" });
    options.AddSecurityDefinition(JwtBearerDefaults.AuthenticationScheme, new OpenApiSecurityScheme
    {
        Description = @"JWT Authorization header using the Bearer scheme. 
                      Enter 'Bearer' [space] and then your token in the text input below.
                      Example: 'Bearer 12345abcdef'",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Scheme = JwtBearerDefaults.AuthenticationScheme
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference {
                                Type = ReferenceType.SecurityScheme,
                                Id = JwtBearerDefaults.AuthenticationScheme
                            },
                Scheme = "0auth2",
                Name = JwtBearerDefaults.AuthenticationScheme,
                In = ParameterLocation.Header
            },
            new List<string>()
        }
    });
});

// Origens do painel em Cors:AllowedOrigins (Development: o Vite em localhost:5173). Em produção o painel chama a API
// pela mesma origem (o nginx repassa /api/*), então a lista pode ficar vazia.
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(options =>
{
    options.AddPolicy("WebClient", policy =>
    {
        policy
        .WithOrigins(corsOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials();
    });
});

// Atrás do ingress do Container Apps (e do nginx do painel), o IP do cliente e o https chegam em X-Forwarded-For e
// X-Forwarded-Proto. Ligado por ForwardedHeaders:Enabled (a imagem Docker já liga). Os proxies não têm IP fixo, por
// isso a lista de redes conhecidas fica vazia e o ForwardLimit diz quantos saltos confiar (o ingress e, pelo painel, o nginx).
var forwardedHeadersEnabled = builder.Configuration.GetValue("ForwardedHeaders:Enabled", false);
if (forwardedHeadersEnabled)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = builder.Configuration.GetValue("ForwardedHeaders:ForwardLimit", 1);
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();
    });
}

builder.Host.UseSerilog((ctx, lc) => lc.WriteTo.Console().ReadFrom.Configuration(ctx.Configuration));

builder.Services.AddIdentity<User, IdentityRole>(options =>
{
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequiredLength = 6;

    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Lockout.AllowedForNewUsers = true;
})
.AddErrorDescriber<LocalizedIdentityErrorDescriber>()
.AddEntityFrameworkStores<DatabaseContext>()
.AddDefaultTokenProviders();

builder.Services.AddAutoMapper(typeof(AutoMapperProfile));
//account
builder.Services.AddScoped<IAccountRepository, AccountRepository>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IIdentityService, IdentityService>();
builder.Services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
builder.Services.AddScoped<IRefreshTokenService, RefreshTokenService>();
builder.Services.AddSingleton<IPhoneNumberService, PhoneNumberService>();
builder.Services.AddScoped<IPasswordService, PasswordService>();
// Login com Google (só no app): client IDs em user-secrets ou GoogleSignIn__ClientIds__0...; sem eles, a rota responde 503
builder.Services.Configure<GoogleSignInOptions>(builder.Configuration.GetSection("GoogleSignIn"));
builder.Services.AddSingleton<IGoogleIdTokenValidator, GoogleIdTokenValidator>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<VerificationSendLimitOptions>(builder.Configuration.GetSection("VerificationCode:SendLimit"));
builder.Services.AddScoped<IVerificationSendLimiter, DbVerificationSendLimiter>();
builder.Services.AddScoped<IRegistrationCodeStore, DbRegistrationCodeStore>();
builder.Services.AddScoped<VerificationDataCleaner>();
builder.Services.AddHostedService<VerificationDataCleanupService>();
if (useRealDelivery)
{
    builder.Services.Configure<TwilioSmsOptions>(builder.Configuration.GetSection("Sms:Twilio"));
    builder.Services.AddHttpClient(TwilioVerificationCodeSender.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
    builder.Services.AddKeyedSingleton<IVerificationCodeSender, TwilioVerificationCodeSender>(VerificationCodeQueue.SmsDeliveryKey);

    builder.Services.Configure<ResendEmailOptions>(builder.Configuration.GetSection("Email:Resend"));
    builder.Services.AddHttpClient(ResendVerificationCodeSender.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
    builder.Services.AddKeyedSingleton<IVerificationCodeSender, ResendVerificationCodeSender>(VerificationCodeQueue.EmailDeliveryKey);
}
else
{
    builder.Services.AddKeyedSingleton<IVerificationCodeSender, LoggingVerificationCodeSender>(VerificationCodeQueue.SmsDeliveryKey);
    builder.Services.AddKeyedSingleton<IVerificationCodeSender, LoggingVerificationCodeSender>(VerificationCodeQueue.EmailDeliveryKey);
}
builder.Services.AddSingleton<VerificationCodeQueue>();
builder.Services.AddSingleton<IVerificationCodeSender>(provider => provider.GetRequiredService<VerificationCodeQueue>());
builder.Services.AddHostedService<VerificationCodeDispatcher>();
//user
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
//category
builder.Services.AddScoped<ICategoryService, CategoryService>();
builder.Services.AddScoped<ICategoryRepository, CategoryRepository>();
//category purpose
builder.Services.AddScoped<ICategoryPurposeService, CategoryPurposeService>();
builder.Services.AddScoped<ICategoryPurposeRepository, CategoryPurposeRepository>();
//transaction
builder.Services.AddScoped<ITransactionService, TransactionService>();
builder.Services.AddScoped<ITransactionRepository, TransactionRepository>();
//recurring transaction
builder.Services.AddScoped<IRecurringTransactionService, RecurringTransactionService>();
builder.Services.AddScoped<IRecurringTransactionRepository, RecurringTransactionRepository>();
builder.Services.AddScoped<RecurringTransactionProcessor>();
//transaction type
builder.Services.AddScoped<ITransactionTypeService, TransactionTypeService>();
builder.Services.AddScoped<ITransactionTypeRepository, TransactionTypeRepository>();
//charge
builder.Services.Configure<ChargeProcessingOptions>(builder.Configuration.GetSection("Charges"));
builder.Services.AddScoped<IChargeService, ChargeService>();
builder.Services.AddScoped<IChargeRepository, ChargeRepository>();
//gmail
// Client id, secret e chave do token em user-secrets ou nas variáveis Gmail__*. Sem os três, a integração fica
// desligada (rotas de conexão e verificação respondem 400) e o resto da API sobe normalmente.
builder.Services.Configure<GmailOptions>(builder.Configuration.GetSection("Gmail"));
builder.Services.AddScoped<IGmailRepository, GmailRepository>();
builder.Services.AddScoped<IGmailConnectionService, GmailConnectionService>();
var gmailOptions = builder.Configuration.GetSection("Gmail").Get<GmailOptions>() ?? new GmailOptions();
if (gmailOptions.IsConfigured)
{
    GmailTokenProtector.ParseKey(gmailOptions.TokenEncryptionKey);
    if (!Uri.TryCreate(gmailOptions.RedirectUri, UriKind.Absolute, out _))
        throw new InvalidOperationException("Gmail:RedirectUri ausente ou inválida: use a URI do GET /api/gmail/callback cadastrada no Google Cloud.");
    if (gmailOptions.AllowedReturnUrls.Count == 0)
        throw new InvalidOperationException("Gmail:AllowedReturnUrls vazia: informe para onde o callback volta (app e painel).");

    builder.Services.AddSingleton<Google.Apis.Http.IHttpClientFactory>(new Google.Apis.Http.HttpClientFactory());
    builder.Services.AddSingleton<GmailTokenProtector>();
    builder.Services.AddSingleton<IGmailApiClient, GoogleGmailApiClient>();
    builder.Services.AddScoped<GmailDocumentFetcher>();
    builder.Services.AddScoped<GmailScanProcessor>();
}
// Extrator real só com a chave configurada (user-secrets ou Ai__ApiKey). Sem ela, nada é registrado e os documentos
// ficam Pending, como antes.
builder.Services.Configure<AiOptions>(builder.Configuration.GetSection("Ai"));
var aiOptions = builder.Configuration.GetSection("Ai").Get<AiOptions>() ?? new AiOptions();
if (!string.IsNullOrWhiteSpace(aiOptions.ApiKey))
{
    AnthropicChargeExtractor.ValidateOptions(aiOptions);
    builder.Services.AddSingleton<IAnthropicClient>(new AnthropicClient
    {
        ApiKey = aiOptions.ApiKey,
        Timeout = TimeSpan.FromSeconds(aiOptions.TimeoutSeconds),
        MaxRetries = aiOptions.MaxRetries
    });
    builder.Services.AddScoped<IChargeExtractor, AnthropicChargeExtractor>();
    builder.Services.AddScoped<IAssistantInterpreter, AnthropicAssistantInterpreter>();
}
//assistant (cadastro por voz); sem Ai:ApiKey não há intérprete e a rota responde 503
builder.Services.AddScoped<IAssistantService, AssistantService>();
builder.Services.AddScoped<IAssistantRepository, AssistantRepository>();
// Por fábrica: sem chave não há IChargeExtractor, e a validação de DI do ambiente Development recusaria o registro
// direto. O worker só resolve o processador quando há extrator registrado.
builder.Services.AddScoped(sp => ActivatorUtilities.CreateInstance<ChargeDocumentProcessor>(sp));
builder.Services.AddScoped(sp => ActivatorUtilities.CreateInstance<ChargeCategorySuggestionProcessor>(sp));
builder.Services.AddHostedService<ChargeProcessingWorker>();
//exchange rates (BCE via Frankfurter); o worker só liga com ExchangeRates:WorkerEnabled e nunca no ambiente Testing
builder.Services.AddHttpClient(FrankfurterExchangeRateSource.HttpClientName, client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ExchangeRates:BaseUrl"] ?? "https://api.frankfurter.dev/v1/");
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddScoped<IExchangeRateSource, FrankfurterExchangeRateSource>();
builder.Services.AddScoped<IExchangeRateRepository, ExchangeRateRepository>();
builder.Services.AddScoped<IExchangeRateService, ExchangeRateService>();
if (!builder.Environment.IsEnvironment("Testing"))
    builder.Services.AddHostedService<ExchangeRateWorker>();
//dashboard
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IDashboardRepository, DashboardRepository>();
//mcp
builder.Services.AddScoped<IPersonalAccessTokenRepository, PersonalAccessTokenRepository>();
builder.Services.AddScoped<IMcpTokenService, McpTokenService>();
// Sem sessão no servidor: cada POST em /mcp é independente, e as ferramentas usam o escopo da própria requisição
builder.Services.AddMcpServer()
    .WithHttpTransport(options => options.Stateless = true)
    .WithTools<FamilyVaultTools>()
    .WithRequestFilters(filters => filters.AddCallToolFilter(McpToolLogging.Filter));

builder.Services.AddAuthentication(options =>
{    
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["JwtSettings:Issuer"],
            ValidAudience = builder.Configuration["JwtSettings:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtKey)
            ),
            RoleClaimType = ClaimTypes.Role,
        };

        options.Events = new JwtBearerEvents
        {
            OnChallenge = context =>
            {
                context.HandleResponse();
                return ApiResponseWriter.WriteAsync(context.HttpContext, StatusCodes.Status401Unauthorized, Messages.AccessDenied);
            },
            OnForbidden = context =>
                ApiResponseWriter.WriteAsync(context.HttpContext, StatusCodes.Status403Forbidden, Messages.ForbiddenResource)
        };
    })
    // Token pessoal do MCP: só a policy do /mcp usa este esquema
    .AddScheme<AuthenticationSchemeOptions, McpTokenAuthenticationHandler>(McpTokenAuthenticationHandler.SchemeName, null);

builder.Services.AddAuthorization(options =>
{
    // Só o token pessoal autentica em /mcp: o JWT não entra nesta policy
    options.AddPolicy(McpTokenAuthenticationHandler.PolicyName, p => p
        .AddAuthenticationSchemes(McpTokenAuthenticationHandler.SchemeName)
        .RequireAuthenticatedUser()
        .RequireClaim(McpTokenAuthenticationHandler.ScopeClaim, McpTokenService.ReadScope));
    options.AddPolicy(nameof(PermissionCode.ManageCategories), p => p.RequireClaim(AppClaimTypes.Permission, nameof(PermissionCode.ManageCategories)));
    options.AddPolicy(nameof(PermissionCode.ManageTransactionTypes), p => p.RequireClaim(AppClaimTypes.Permission, nameof(PermissionCode.ManageTransactionTypes)));
    options.AddPolicy(nameof(PermissionCode.ManageTransactions), p => p.RequireClaim(AppClaimTypes.Permission, nameof(PermissionCode.ManageTransactions)));
    options.AddPolicy(nameof(PermissionCode.ManageUsers), p => p.RequireClaim(AppClaimTypes.Permission, nameof(PermissionCode.ManageUsers)));
});

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var invalid = context.ModelState.Where(kvp => kvp.Value?.Errors.Count > 0).ToList();

            // Erro de conversão do JSON (chave "$" ou "$.campo"): a mensagem do System.Text.Json é em inglês e
            // vem acompanhada de um "The x field is required." do parâmetro; responde só a mensagem traduzida.
            var jsonErrors = invalid
                .Where(kvp => kvp.Key.StartsWith('$'))
                .Select(kvp => kvp.Key.TrimStart('$', '.'))
                .Select(field => field.Length == 0
                    ? Messages.InvalidRequestBody
                    : Messages.InvalidFieldValue(field))
                .ToList();

            var errors = jsonErrors.Count > 0
                ? jsonErrors
                : invalid.SelectMany(kvp => kvp.Value!.Errors.Select(e => e.ErrorMessage));

            var response = new ApiResponse<object>(string.Join(" | ", errors))
            {
                TraceId = context.HttpContext.TraceIdentifier
            };

            return new BadRequestObjectResult(response);
        };
    });

// "database" abre conexão com o banco: fica só em /health. A sonda do Container Apps usa /health/live, que não toca
// no banco, para não acordar nem manter acordado o Azure SQL serverless (cada minuto acordado gasta a cota grátis).
builder.Services.AddHealthChecks()
    .AddDbContextCheck<DatabaseContext>("database", tags: new[] { "database" });

builder.Services.AddMemoryCache();
builder.Services.Configure<IpRateLimitOptions>(builder.Configuration.GetSection("IpRateLimiting"));
builder.Services.AddInMemoryRateLimiting();
builder.Services.AddSingleton<IRateLimitConfiguration, RateLimitConfiguration>();

// Limite por token no /mcp (Mcp:CallsPerMinute, padrão 60), por requisição HTTP
var mcpCallsPerMinute = builder.Configuration.GetValue("Mcp:CallsPerMinute", 60);
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy(McpRateLimit.PolicyName, context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirst(McpTokenAuthenticationHandler.TokenIdClaim)?.Value ?? string.Empty,
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = mcpCallsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
    options.OnRejected = (context, _) =>
        new ValueTask(ApiResponseWriter.WriteAsync(context.HttpContext, StatusCodes.Status429TooManyRequests, "Limite de chamadas ao MCP excedido. Tente novamente em instantes."));
});

var app = builder.Build();

if (!app.Services.GetRequiredService<IGoogleIdTokenValidator>().IsConfigured)
    app.Logger.LogWarning("GoogleSignIn:ClientIds vazio: o login com Google (POST /api/app/google) responde 503.");

await app.SeedAdministratorAsync();
// Depois do administrador real: a conta demo não pode ser o primeiro Administrator
await app.SeedDemoAsync();

// Antes do limite por IP e do redirecionamento https, que dependem do IP e do esquema reais
if (forwardedHeadersEnabled)
    app.UseForwardedHeaders();

// Idioma da resposta pelo Accept-Language (só ele: sem query string nem cookie). pt-BR é o padrão; en-US, en-GB e
// qualquer en-* caem em "en" pelo fallback para a cultura pai. Fica antes do rate limit e do tratamento de exceções,
// para que todo texto (inclusive o 429 e os erros) saia no idioma certo. Cultura de formatação = a de texto: nada na API
// lê nem grava número ou data pela cultura corrente (JSON, banco e IA usam a cultura invariante).
var supportedCultures = new[] { new CultureInfo("pt-BR"), new CultureInfo("en") };
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture("pt-BR"),
    SupportedCultures = supportedCultures,
    SupportedUICultures = supportedCultures,
    FallBackToParentCultures = true,
    FallBackToParentUICultures = true,
    ApplyCurrentCultureToResponseHeaders = true,
    RequestCultureProviders = new List<IRequestCultureProvider> { new AcceptLanguageHeaderRequestCultureProvider() }
});

app.UseMiddleware<ApiIpRateLimitMiddleware>();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHsts();
}

app.UseSerilogRequestLogging();

app.UseMiddleware<ExceptionMiddleware>();

app.UseHttpsRedirection();

app.UseCors("WebClient");

app.Use(async (context, next) =>
{
    context.Response.Headers[Microsoft.Net.Http.Headers.HeaderNames.CacheControl] = "no-store";

    await next();
});

app.UseAuthentication();
// Conta demo: só leitura (precisa do usuário autenticado)
app.UseMiddleware<DemoReadOnlyMiddleware>();
app.UseAuthorization();
// Depois da autorização: a partição do limite usa o token que a policy do /mcp autenticou
app.UseRateLimiter();

app.MapControllers();
app.MapMcp("/mcp")
    .RequireAuthorization(McpTokenAuthenticationHandler.PolicyName)
    .RequireRateLimiting(McpRateLimit.PolicyName);
app.MapHealthChecks("/health");
app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = check => !check.Tags.Contains("database") });

app.Run();

// Expõe o Program para o WebApplicationFactory dos testes de integração.
public partial class Program { }
