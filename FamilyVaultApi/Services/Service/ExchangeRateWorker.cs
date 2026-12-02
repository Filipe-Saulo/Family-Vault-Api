using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Services.IService;

namespace FamilyVaultApi.Services.Service
{
    // Uma vez na subida e depois uma vez por dia: busca os últimos 30 dias (preenche buracos e traz o último dia
    // publicado). Só liga com ExchangeRates:WorkerEnabled=true; falha só loga, a busca sob demanda cobre o resto.
    public class ExchangeRateWorker : BackgroundService
    {
        public const int BackfillDays = 30;
        private static readonly TimeSpan Period = TimeSpan.FromHours(24);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IConfiguration _configuration;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<ExchangeRateWorker> _logger;

        public ExchangeRateWorker(IServiceScopeFactory scopeFactory, IConfiguration configuration, TimeProvider timeProvider, ILogger<ExchangeRateWorker> logger)
        {
            _scopeFactory = scopeFactory;
            _configuration = configuration;
            _timeProvider = timeProvider;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_configuration.GetValue("ExchangeRates:WorkerEnabled", false))
                return;

            using var timer = new PeriodicTimer(Period);

            do
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Falha ao atualizar as cotações.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }

        public async Task RunOnceAsync(CancellationToken cancellationToken)
        {
            using var scope = _scopeFactory.CreateScope();
            var source = scope.ServiceProvider.GetRequiredService<IExchangeRateSource>();
            var repository = scope.ServiceProvider.GetRequiredService<IExchangeRateRepository>();

            var today = _timeProvider.GetUtcNow().UtcDateTime.Date;
            var rates = await source.GetRangeAsync(today.AddDays(-BackfillDays), today, cancellationToken);

            if (rates is not { Count: > 0 })
            {
                _logger.LogWarning("A fonte de cotações não devolveu dados; tenta de novo no próximo ciclo.");
                return;
            }

            await repository.UpsertAsync(rates);
        }
    }
}
