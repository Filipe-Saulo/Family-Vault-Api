using AutoMapper;
using FamilyVaultApi.Common;
using FamilyVaultApi.Data;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Exceptions;
using FamilyVaultApi.Models.Dto.Requests.RecurringTransaction;
using FamilyVaultApi.Models.Dto.Responses.RecurringTransactionResponse;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Resources;
using FamilyVaultApi.Services.Service;
using Microsoft.EntityFrameworkCore;

namespace FamilyVaultApi.Repositories.Repository
{
    public class RecurringTransactionRepository : IRecurringTransactionRepository
    {
        private readonly DatabaseContext _context;
        private readonly IMapper _mapper;

        public RecurringTransactionRepository(DatabaseContext context, IMapper mapper)
        {
            _context = context;
            _mapper = mapper;
        }

        public async Task<RecurringTransactionResponseDto> AddAsync(CreateRecurringTransactionDto dto, string currency, RecurringStatus status, DateOnly? nextOccurrenceDate)
        {
            var entity = _mapper.Map<RecurringTransaction>(dto);
            entity.Currency = currency;
            entity.Status = status;
            entity.NextOccurrenceDate = nextOccurrenceDate;
            entity.CreatedAt = DateTime.UtcNow;

            _context.RecurringTransactions.Add(entity);
            await _context.SaveChangesAsync();
            _context.ChangeTracker.Clear();

            return await GetByIdAsync(entity.RecurringTransactionId);
        }

        public async Task<PagedResult<RecurringTransactionResponseDto>> GetAllAsync(RecurringTransactionQueryRequestDto query)
        {
            var q = _context.RecurringTransactions.AsNoTracking().AsQueryable();

            if (query.DemoOnly)
                q = q.Where(x => x.User.IsDemo);

            if (!string.IsNullOrWhiteSpace(query.UserId))
                q = q.Where(x => x.UserId == query.UserId);

            if (query.Status.HasValue)
                q = q.Where(x => x.Status == query.Status.Value);

            var total = await q.CountAsync();

            // Ativas primeiro, as mais próximas de gerar no topo
            var items = await q
                .Include(x => x.Category).ThenInclude(c => c.Purpose)
                .Include(x => x.TransactionType)
                .OrderBy(x => x.Status == RecurringStatus.Active ? 0 : 1)
                .ThenBy(x => x.NextOccurrenceDate == null)
                .ThenBy(x => x.NextOccurrenceDate)
                .ThenBy(x => x.RecurringTransactionId)
                .Skip((query.PageNumber - 1) * query.PageSize)
                .Take(query.PageSize)
                .ToListAsync();

            return new PagedResult<RecurringTransactionResponseDto>
            {
                TotalCount = total,
                PageNumber = query.PageNumber,
                PageSize = query.PageSize,
                Items = _mapper.Map<List<RecurringTransactionResponseDto>>(items)
            };
        }

        public async Task<RecurringTransactionResponseDto> GetByIdAsync(int id)
        {
            var entity = await _context.RecurringTransactions
                .AsNoTracking()
                .Include(x => x.Category).ThenInclude(c => c.Purpose)
                .Include(x => x.TransactionType)
                .FirstOrDefaultAsync(x => x.RecurringTransactionId == id);
            if (entity == null)
                throw new NotFoundException(Messages.EntityRecurringTransaction, id);

            return _mapper.Map<RecurringTransactionResponseDto>(entity);
        }

        public async Task<RecurringTransactionResponseDto> UpdateAsync(int id, UpdateRecurringTransactionDto dto, RecurringStatus status, DateOnly? nextOccurrenceDate)
        {
            var entity = await _context.RecurringTransactions.FindAsync(id);
            if (entity == null)
                throw new NotFoundException(Messages.EntityRecurringTransaction, id);

            if (!await _context.Categories.AnyAsync(x => x.CategoryId == dto.CategoryId))
                throw new NotFoundException(Messages.EntityCategory, dto.CategoryId);

            if (!await _context.TransactionTypes.AnyAsync(x => x.TransactionTypeId == dto.TransactionTypeId))
                throw new NotFoundException(Messages.EntityTransactionType, dto.TransactionTypeId);

            // A moeda da recorrência não muda: o valor novo tem de caber nas casas dela
            if (!Currencies.HasValidDecimals(dto.Amount, entity.Currency))
                throw new BadRequestException(Messages.AmountDecimalsForCurrency(entity.Currency, Currencies.Decimals(entity.Currency)));

            entity.CategoryId = dto.CategoryId;
            entity.TransactionTypeId = dto.TransactionTypeId;
            entity.Description = dto.Description;
            entity.Amount = dto.Amount;
            entity.DayRule = dto.DayRule;
            entity.DayValue = dto.DayValue;
            entity.StartDate = dto.StartDate;
            entity.EndDate = dto.EndDate;
            entity.Status = status;
            entity.NextOccurrenceDate = nextOccurrenceDate;
            if (status != RecurringStatus.Paused)
                entity.PausedReason = null;

            await _context.SaveChangesAsync();
            _context.ChangeTracker.Clear();

            return await GetByIdAsync(id);
        }

        public async Task<RecurringReplaceResult> ReplaceAsync(int id, RecurringReplacePlan plan)
        {
            var amount = plan.Amount;
            var currency = plan.Currency;

            // EnableRetryOnFailure exige que a transação manual rode dentro da execution strategy
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();

                await using var transaction = await _context.Database.BeginTransactionAsync();

                // Trava a linha da antiga antes de ler: o worker que gera um mês dela espera o commit e depois vê a
                // próxima data mudada (Stale); o que ele já gerou antes aparece nas leituras abaixo
                var now = DateTime.UtcNow;
                var locked = await _context.RecurringTransactions
                    .Where(r => r.RecurringTransactionId == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.UpdatedAt, now));
                if (locked == 0)
                    throw new NotFoundException(Messages.EntityRecurringTransaction, id);

                var old = await _context.RecurringTransactions.AsNoTracking().FirstAsync(x => x.RecurringTransactionId == id);
                if (old.Status != RecurringStatus.Active)
                    throw new ConflictException(Messages.RecurringNotActive);

                var currentId = id;
                int? endedId = null;
                var corrected = 0;

                if (plan.Divide)
                {
                    // Ocorrências cuja data, pela regra da antiga, é da data da atualização em diante (a transação pode ter sido apagada)
                    var occurrences = await _context.RecurringOccurrences
                        .AsNoTracking()
                        .Where(o => o.RecurringTransactionId == id)
                        .Select(o => new { o.RecurringOccurrenceId, o.Period, o.TransactionId })
                        .ToListAsync();
                    var moved = occurrences
                        .Where(o => RecurringDateCalculator.DateInMonth(old.DayRule, old.DayValue,
                            int.Parse(o.Period[..4]), int.Parse(o.Period[5..])) >= plan.EffectiveDate)
                        .ToList();
                    var movedPeriods = moved.Select(o => o.Period).ToHashSet();
                    // O mês da data da atualização é da antiga quando a data dela nesse mês vem antes: a nova não o repete
                    var effectivePeriod = $"{plan.EffectiveDate.Year:D4}-{plan.EffectiveDate.Month:D2}";
                    if (RecurringDateCalculator.DateInMonth(old.DayRule, old.DayValue, plan.EffectiveDate.Year, plan.EffectiveDate.Month) < plan.EffectiveDate)
                        movedPeriods.Add(effectivePeriod);

                    var next = RecurringDateCalculator.NextOccurrence(plan.DayRule, plan.DayValue, plan.EffectiveDate, plan.EndDate, movedPeriods.Contains);
                    var created = new RecurringTransaction
                    {
                        UserId = old.UserId,
                        CategoryId = old.CategoryId,
                        TransactionTypeId = old.TransactionTypeId,
                        Description = plan.Description,
                        Amount = amount,
                        Currency = currency,
                        DayRule = plan.DayRule,
                        DayValue = plan.DayValue,
                        StartDate = plan.EffectiveDate,
                        EndDate = plan.EndDate,
                        Status = next.HasValue ? RecurringStatus.Active : RecurringStatus.Ended,
                        NextOccurrenceDate = next,
                        CreatedAt = now
                    };
                    _context.RecurringTransactions.Add(created);
                    await _context.SaveChangesAsync();
                    _context.ChangeTracker.Clear();

                    var newId = created.RecurringTransactionId;
                    var occurrenceIds = moved.Select(o => o.RecurringOccurrenceId).ToList();
                    var transactionIds = moved.Where(o => o.TransactionId.HasValue).Select(o => o.TransactionId!.Value).ToList();

                    await _context.RecurringOccurrences
                        .Where(o => occurrenceIds.Contains(o.RecurringOccurrenceId))
                        .ExecuteUpdateAsync(s => s.SetProperty(o => o.RecurringTransactionId, newId));

                    // Só conta as que mudaram de valor; data e descrição ficam
                    corrected = await _context.Transactions
                        .Where(t => transactionIds.Contains(t.TransactionId) && (t.Amount != amount || t.Currency != currency))
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(t => t.Amount, amount)
                            .SetProperty(t => t.Currency, currency)
                            .SetProperty(t => t.OriginalAmount, (decimal?)null)
                            .SetProperty(t => t.OriginalCurrency, (string?)null)
                            .SetProperty(t => t.UpdatedAt, now));
                    await _context.Transactions
                        .Where(t => transactionIds.Contains(t.TransactionId))
                        .ExecuteUpdateAsync(s => s.SetProperty(t => t.RecurringTransactionId, (int?)newId));

                    // A antiga termina na véspera: sem data livre até lá, Ended; senão segue Active com a próxima relida acima
                    var cutDate = plan.EffectiveDate.AddDays(-1);
                    var keepNext = old.NextOccurrenceDate.HasValue && old.NextOccurrenceDate.Value <= cutDate;
                    var oldStatus = keepNext ? RecurringStatus.Active : RecurringStatus.Ended;
                    var oldNext = keepNext ? old.NextOccurrenceDate : null;
                    await _context.RecurringTransactions
                        .Where(r => r.RecurringTransactionId == id)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(r => r.EndDate, (DateOnly?)cutDate)
                            .SetProperty(r => r.Status, oldStatus)
                            .SetProperty(r => r.NextOccurrenceDate, oldNext)
                            .SetProperty(r => r.UpdatedAt, now));

                    endedId = id;
                    currentId = newId;
                }
                else
                {
                    var description = plan.Description;
                    var rule = plan.DayRule;
                    var dayValue = plan.DayValue;
                    var endDate = plan.EndDate;
                    // Agenda igual: fica a próxima relida dentro da transação (o worker pode ter avançado)
                    var scheduleChanged = old.DayRule != rule || old.DayValue != dayValue || old.EndDate != endDate;
                    var status = scheduleChanged ? plan.Status : old.Status;
                    var next = scheduleChanged ? plan.NextOccurrenceDate : old.NextOccurrenceDate;
                    await _context.RecurringTransactions
                        .Where(r => r.RecurringTransactionId == id)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(r => r.Amount, amount)
                            .SetProperty(r => r.Currency, currency)
                            .SetProperty(r => r.Description, description)
                            .SetProperty(r => r.DayRule, rule)
                            .SetProperty(r => r.DayValue, dayValue)
                            .SetProperty(r => r.EndDate, endDate)
                            .SetProperty(r => r.Status, status)
                            .SetProperty(r => r.NextOccurrenceDate, next)
                            .SetProperty(r => r.UpdatedAt, now));

                    corrected = await _context.Transactions
                        .Where(t => t.RecurringTransactionId == id && (t.Amount != amount || t.Currency != currency))
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(t => t.Amount, amount)
                            .SetProperty(t => t.Currency, currency)
                            .SetProperty(t => t.OriginalAmount, (decimal?)null)
                            .SetProperty(t => t.OriginalCurrency, (string?)null)
                            .SetProperty(t => t.UpdatedAt, now));
                }

                await transaction.CommitAsync();
                _context.ChangeTracker.Clear();

                return new RecurringReplaceResult
                {
                    Ended = endedId.HasValue ? await GetByIdAsync(endedId.Value) : null,
                    Current = await GetByIdAsync(currentId),
                    CorrectedCount = corrected
                };
            });
        }

        public async Task<RecurringTransactionResponseDto> SetStateAsync(int id, RecurringStatus status, DateOnly? nextOccurrenceDate)
        {
            var entity = await _context.RecurringTransactions.FindAsync(id);
            if (entity == null)
                throw new NotFoundException(Messages.EntityRecurringTransaction, id);

            entity.Status = status;
            entity.NextOccurrenceDate = nextOccurrenceDate;
            entity.PausedReason = null;

            await _context.SaveChangesAsync();
            _context.ChangeTracker.Clear();

            return await GetByIdAsync(id);
        }

        public async Task DeleteAsync(int id)
        {
            var exists = await _context.RecurringTransactions.AnyAsync(x => x.RecurringTransactionId == id);
            if (!exists)
                throw new NotFoundException(Messages.EntityRecurringTransaction, id);

            // fk_transactions_recurring não tem SET NULL no banco (SQL Server): zera o vínculo antes, na mesma
            // transação. As ocorrências saem junto, pelo CASCADE.
            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();

                await _context.Transactions
                    .Where(t => t.RecurringTransactionId == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.RecurringTransactionId, (int?)null));
                await _context.RecurringTransactions
                    .Where(r => r.RecurringTransactionId == id)
                    .ExecuteDeleteAsync();

                await transaction.CommitAsync();
            });
        }

        public async Task<RecurringOwnerInfo?> GetOwnerAsync(int id)
        {
            return await _context.RecurringTransactions
                .Where(x => x.RecurringTransactionId == id)
                .Select(x => new RecurringOwnerInfo { UserId = x.UserId, IsDemo = x.User.IsDemo })
                .FirstOrDefaultAsync();
        }

        public async Task<RecurringTransaction?> GetScheduleAsync(int id)
        {
            return await _context.RecurringTransactions
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.RecurringTransactionId == id);
        }

        public async Task<HashSet<string>> GetOccurrencePeriodsAsync(int id)
        {
            var periods = await _context.RecurringOccurrences
                .Where(o => o.RecurringTransactionId == id)
                .Select(o => o.Period)
                .ToListAsync();

            return periods.ToHashSet();
        }

        public async Task<bool> UserExistsAsync(string userId)
        {
            return await _context.Users.AnyAsync(x => x.Id == userId);
        }

        public async Task<string> GetUserCurrencyAsync(string userId)
        {
            return await _context.Users
                .Where(x => x.Id == userId)
                .Select(x => x.Currency)
                .FirstOrDefaultAsync() ?? Currencies.Default;
        }

        public async Task<List<RecurringTransaction>> GetDueAsync(DateOnly today, int take)
        {
            return await _context.RecurringTransactions
                .AsNoTracking()
                .Include(x => x.Category).ThenInclude(c => c.Purpose)
                .Include(x => x.TransactionType)
                .Where(x => x.Status == RecurringStatus.Active && x.NextOccurrenceDate != null && x.NextOccurrenceDate <= today)
                .OrderBy(x => x.NextOccurrenceDate)
                .ThenBy(x => x.RecurringTransactionId)
                .Take(take)
                .ToListAsync();
        }

        public async Task<RecurringTransaction?> GetForGenerationAsync(int id)
        {
            return await _context.RecurringTransactions
                .AsNoTracking()
                .Include(x => x.Category).ThenInclude(c => c.Purpose)
                .Include(x => x.TransactionType)
                .FirstOrDefaultAsync(x => x.RecurringTransactionId == id);
        }

        public async Task<RecurringGenerationResult> GenerateAsync(RecurringTransaction recurring, DateOnly occurrenceDate, DateOnly? followingDate, RecurringStatus statusAfter)
        {
            var id = recurring.RecurringTransactionId;
            var period = RecurringDateCalculator.Period(occurrenceDate);

            // EnableRetryOnFailure exige que a transação manual rode dentro da execution strategy
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                // Numa nova tentativa, descarta o que a tentativa desfeita deixou no rastreamento
                _context.ChangeTracker.Clear();

                await using var transaction = await _context.Database.BeginTransactionAsync();

                // Reserva o mês: só uma réplica (ou o reinício) acerta a data esperada; as outras veem 0 linhas e param
                var claimed = await _context.RecurringTransactions
                    .Where(r => r.RecurringTransactionId == id && r.Status == RecurringStatus.Active && r.NextOccurrenceDate == occurrenceDate)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(r => r.NextOccurrenceDate, followingDate)
                        .SetProperty(r => r.Status, statusAfter)
                        .SetProperty(r => r.UpdatedAt, DateTime.UtcNow));
                if (claimed == 0)
                    return RecurringGenerationResult.Stale;

                // Mês que já tem ocorrência (mudança de regra, outra réplica): só avança
                if (await _context.RecurringOccurrences.AnyAsync(o => o.RecurringTransactionId == id && o.Period == period))
                {
                    await transaction.CommitAsync();
                    return RecurringGenerationResult.Skipped;
                }

                var now = DateTime.UtcNow;
                var generated = new Transaction
                {
                    UserId = recurring.UserId,
                    CategoryId = recurring.CategoryId,
                    TransactionTypeId = recurring.TransactionTypeId,
                    Description = recurring.Description,
                    Amount = recurring.Amount,
                    Currency = recurring.Currency,
                    TransactionDate = occurrenceDate.ToDateTime(TimeOnly.MinValue),
                    RecurringTransactionId = id,
                    CreatedAt = now
                };
                _context.RecurringOccurrences.Add(new RecurringOccurrence
                {
                    RecurringTransactionId = id,
                    Period = period,
                    Transaction = generated,
                    CreatedAt = now
                });

                try
                {
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateException)
                {
                    // O índice único barrou: outra escrita registrou o mês entre a conferência e o insert.
                    // Qualquer outra falha segue para o chamador.
                    _context.ChangeTracker.Clear();
                    if (!await _context.RecurringOccurrences.AnyAsync(o => o.RecurringTransactionId == id && o.Period == period))
                        throw;

                    await transaction.CommitAsync();
                    return RecurringGenerationResult.Skipped;
                }

                await transaction.CommitAsync();
                _context.ChangeTracker.Clear();
                return RecurringGenerationResult.Generated;
            });
        }

        public async Task<bool> EndAsync(int id, DateOnly expectedNextOccurrenceDate)
        {
            var updated = await _context.RecurringTransactions
                .Where(r => r.RecurringTransactionId == id && r.Status == RecurringStatus.Active && r.NextOccurrenceDate == expectedNextOccurrenceDate)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.Status, RecurringStatus.Ended)
                    .SetProperty(r => r.NextOccurrenceDate, (DateOnly?)null)
                    .SetProperty(r => r.UpdatedAt, DateTime.UtcNow));

            return updated > 0;
        }

        public async Task<bool> PauseAsync(int id, DateOnly expectedNextOccurrenceDate, PausedReason reason)
        {
            var updated = await _context.RecurringTransactions
                .Where(r => r.RecurringTransactionId == id && r.Status == RecurringStatus.Active && r.NextOccurrenceDate == expectedNextOccurrenceDate)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.Status, RecurringStatus.Paused)
                    .SetProperty(r => r.PausedReason, (PausedReason?)reason)
                    .SetProperty(r => r.NextOccurrenceDate, (DateOnly?)null)
                    .SetProperty(r => r.UpdatedAt, DateTime.UtcNow));

            return updated > 0;
        }

        public async Task<int> EndFinishedAsync(DateOnly today)
        {
            return await _context.RecurringTransactions
                .Where(r => r.EndDate != null && r.EndDate < today
                    && (r.Status == RecurringStatus.Paused || (r.Status == RecurringStatus.Active && (r.NextOccurrenceDate == null || r.NextOccurrenceDate > r.EndDate))))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.Status, RecurringStatus.Ended)
                    .SetProperty(r => r.PausedReason, (PausedReason?)null)
                    .SetProperty(r => r.NextOccurrenceDate, (DateOnly?)null)
                    .SetProperty(r => r.UpdatedAt, DateTime.UtcNow));
        }
    }
}
