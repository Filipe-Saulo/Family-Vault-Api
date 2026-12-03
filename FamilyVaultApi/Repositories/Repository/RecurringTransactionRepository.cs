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
