using FamilyVaultApi.Common;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;

namespace FamilyVaultApi.Services.Service
{
    // Gera as transações das recorrências Active vencidas (next_occurrence_date <= hoje em São Paulo). Cada mês é uma
    // transação de banco que reserva a data, grava a ocorrência (índice único) e cria a transação; assim duas réplicas
    // ou um reinício não geram o mês duas vezes. Meses perdidos com a API parada saem na volta, cada um com a sua data,
    // até MaxOccurrencesPerTick por recorrência a cada tick. O log nunca leva descrição nem valor.
    public class RecurringTransactionProcessor
    {
        public const int MaxOccurrencesPerTick = 24;
        public const int MaxRecurringPerTick = 200;

        private readonly IRecurringTransactionRepository _repository;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<RecurringTransactionProcessor> _logger;

        public RecurringTransactionProcessor(IRecurringTransactionRepository repository, TimeProvider timeProvider, ILogger<RecurringTransactionProcessor> logger)
        {
            _repository = repository;
            _timeProvider = timeProvider;
            _logger = logger;
        }

        // Devolve quantas transações gerou
        public async Task<int> ProcessDueAsync(CancellationToken cancellationToken)
        {
            var today = RecurringDateCalculator.Today(_timeProvider);
            var generated = 0;

            var due = await _repository.GetDueAsync(today, MaxRecurringPerTick);
            foreach (var recurring in due)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    generated += await ProcessOneAsync(recurring, today);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Uma falha não trava as outras; o mês volta no próximo tick
                    _logger.LogError(ex, "Falha ao gerar a recorrência {RecurringTransactionId}.", recurring.RecurringTransactionId);
                }
            }

            // Depois de gerar o que ficou devendo: o que passou do end_date termina (Paused também)
            var ended = await _repository.EndFinishedAsync(today);
            if (ended > 0)
                _logger.LogInformation("{Count} recorrência(s) passaram do fim e terminaram.", ended);

            if (generated > 0)
                _logger.LogInformation("{Count} transação(ões) gerada(s) por recorrência.", generated);

            return generated;
        }

        // Gera na hora os meses já vencidos de uma recorrência recém-criada ou com o início recuado, para o app ver o
        // resultado sem esperar o tick. Falha não desfaz o cadastro: o worker tenta de novo no próximo tick
        public async Task<int> ProcessNowAsync(int recurringTransactionId)
        {
            var today = RecurringDateCalculator.Today(_timeProvider);

            try
            {
                var recurring = await _repository.GetForGenerationAsync(recurringTransactionId);
                if (recurring == null || recurring.Status != RecurringStatus.Active
                    || !recurring.NextOccurrenceDate.HasValue || recurring.NextOccurrenceDate.Value > today)
                    return 0;

                return await ProcessOneAsync(recurring, today);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Falha ao gerar na hora a recorrência {RecurringTransactionId}; fica para o worker.", recurringTransactionId);
                return 0;
            }
        }

        private async Task<int> ProcessOneAsync(RecurringTransaction recurring, DateOnly today)
        {
            var generated = 0;
            var date = recurring.NextOccurrenceDate;

            for (var i = 0; i < MaxOccurrencesPerTick && date.HasValue && date.Value <= today; i++)
            {
                var occurrence = date.Value;

                if (recurring.EndDate.HasValue && occurrence > recurring.EndDate.Value)
                {
                    await _repository.EndAsync(recurring.RecurringTransactionId, occurrence);
                    break;
                }

                if (!CategoryIsUsable(recurring))
                {
                    await _repository.PauseAsync(recurring.RecurringTransactionId, occurrence, PausedReason.CategoryUnavailable);
                    _logger.LogWarning("Recorrência {RecurringTransactionId} pausada: categoria indisponível.", recurring.RecurringTransactionId);
                    break;
                }

                var following = RecurringDateCalculator.DateInNextMonth(recurring.DayRule, recurring.DayValue, occurrence);
                RecurringStatus statusAfter = RecurringStatus.Active;
                DateOnly? followingDate = following;
                if (recurring.EndDate.HasValue && following > recurring.EndDate.Value)
                {
                    statusAfter = RecurringStatus.Ended;
                    followingDate = null;
                }

                var result = await _repository.GenerateAsync(recurring, occurrence, followingDate, statusAfter);
                if (result == RecurringGenerationResult.Stale)
                    break; // outra réplica ou uma edição já tratou esta data

                if (result == RecurringGenerationResult.Generated)
                    generated++;

                date = followingDate;
            }

            return generated;
        }

        // A categoria tem de existir, ser global ou do dono, e ter a finalidade do tipo (receita x despesa)
        private static bool CategoryIsUsable(RecurringTransaction recurring)
        {
            var category = recurring.Category;
            var type = recurring.TransactionType;
            if (category == null || type == null || category.Purpose == null)
                return false;

            if (category.UserId != null && category.UserId != recurring.UserId)
                return false;

            return string.Equals(category.Purpose.Code, type.Code, StringComparison.OrdinalIgnoreCase);
        }
    }
}
