using AutoMapper;
using AutoMapper.QueryableExtensions;
using FamilyVaultApi.Common;
using FamilyVaultApi.Data;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Exceptions;
using FamilyVaultApi.Models.Dto.Requests.Transaction;
using FamilyVaultApi.Models.Dto.Responses.TransactionResponse;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Resources;
using Microsoft.EntityFrameworkCore;


namespace FamilyVaultApi.Repositories.Repository
{
    public class TransactionRepository : ITransactionRepository
    {
        private readonly DatabaseContext _context;
        private readonly IMapper _mapper;

        public TransactionRepository(DatabaseContext context, IMapper mapper)
        {
            _context = context;
            _mapper = mapper;
        }

        public async Task<TransactionResponseDto> AddAsync(CreateTransactionDto dto, string currency)
        {
            var entity = _mapper.Map<Transaction>(dto);
            entity.Currency = currency;
            entity.CreatedAt = DateTime.UtcNow;

            _context.Transactions.Add(entity);
            await _context.SaveChangesAsync();

            return await GetResponseByIdAsync(entity.TransactionId);
        }

        public async Task<PagedResult<TransactionResponseDto>> GetAllAsync(TransactionQueryRequestDto query)
        {
            var q = _context.Transactions.AsQueryable();

            if (query.DemoOnly)
                q = q.Where(x => x.User.IsDemo);

            if (!string.IsNullOrWhiteSpace(query.UserId))
                q = q.Where(x => x.UserId == query.UserId);

            if (query.CategoryId.HasValue)
                q = q.Where(x => x.CategoryId == query.CategoryId);

            if (query.TransactionTypeId.HasValue)
                q = q.Where(x => x.TransactionTypeId == query.TransactionTypeId);

            if (!string.IsNullOrWhiteSpace(query.Description))
                q = q.Where(x => x.Description.Contains(query.Description));

            if (query.StartDate.HasValue)
            {
                var startDate = query.StartDate.Value.ToDateTime(TimeOnly.MinValue);
                q = q.Where(x => x.TransactionDate >= startDate);
            }

            if (query.EndDate.HasValue)
            {
                var endDate = query.EndDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue);
                q = q.Where(x => x.TransactionDate < endDate);
            }

            if (query.MinAmount.HasValue)
                q = q.Where(x => x.Amount >= query.MinAmount.Value);

            if (query.MaxAmount.HasValue)
                q = q.Where(x => x.Amount <= query.MaxAmount.Value);

            var total = await q.CountAsync();

            var items = await q
                .OrderByDescending(x => x.TransactionDate)
                .Skip((query.PageNumber - 1) * query.PageSize)
                .Take(query.PageSize)
                .ProjectTo<TransactionResponseDto>(_mapper.ConfigurationProvider)
                .ToListAsync();

            return new PagedResult<TransactionResponseDto>
            {
                TotalCount = total,
                PageNumber = query.PageNumber,
                PageSize = query.PageSize,
                Items = items
            };
        }

        public async Task<TransactionResponseDto> UpdateAsync(int id, UpdateTransactionDto dto)
        {
            var entity = await _context.Transactions.FindAsync(id);
            if (entity == null)
                throw new NotFoundException(Messages.EntityTransaction, id);

            if (!await _context.Categories.AnyAsync(x => x.CategoryId == dto.CategoryId))
                throw new NotFoundException(Messages.EntityCategory, dto.CategoryId);

            if (!await _context.TransactionTypes.AnyAsync(x => x.TransactionTypeId == dto.TransactionTypeId))
                throw new NotFoundException(Messages.EntityTransactionType, dto.TransactionTypeId);

            // A moeda da transação não muda: o valor novo tem de caber nas casas dela
            if (!Currencies.HasValidDecimals(dto.Amount, entity.Currency))
                throw new BadRequestException(Messages.AmountDecimalsForCurrency(entity.Currency, Currencies.Decimals(entity.Currency)));

            entity.CategoryId = dto.CategoryId;
            entity.TransactionTypeId = dto.TransactionTypeId;
            entity.Description = dto.Description;
            // O usuário sobrescreveu o valor: o original da conta em outra moeda deixa de valer
            if (entity.Amount != dto.Amount)
            {
                entity.OriginalAmount = null;
                entity.OriginalCurrency = null;
            }
            entity.Amount = dto.Amount;
            entity.TransactionDate = dto.TransactionDate;

            await _context.SaveChangesAsync();

            return await GetResponseByIdAsync(entity.TransactionId);
        }

        public async Task DeleteAsync(int id)
        {
            var entity = await _context.Transactions.FindAsync(id);
            if (entity == null)
                throw new NotFoundException(Messages.EntityTransaction, id);

            // fk_charges_transaction e fk_charges_possible_duplicate_transaction não têm SET NULL no banco (SQL Server):
            // zera as referências antes, na mesma transação
            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();

                await _context.Charges
                    .Where(c => c.TransactionId == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.TransactionId, (int?)null));
                await _context.Charges
                    .Where(c => c.PossibleDuplicateTransactionId == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.PossibleDuplicateTransactionId, (int?)null));
                // O mês gerado não é recriado: a ocorrência fica, sem a transação
                await _context.RecurringOccurrences
                    .Where(o => o.TransactionId == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(o => o.TransactionId, (int?)null));

                _context.Transactions.Remove(entity);
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            });
        }

        // Recarrega pelo id com a mesma projeção da listagem (Category e TransactionType preenchidos)
        private async Task<TransactionResponseDto> GetResponseByIdAsync(int transactionId)
        {
            return await _context.Transactions
                .Where(x => x.TransactionId == transactionId)
                .ProjectTo<TransactionResponseDto>(_mapper.ConfigurationProvider)
                .FirstAsync();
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

        public async Task<string?> GetOwnerUserIdAsync(int transactionId)
        {
            return await _context.Transactions
                .Where(x => x.TransactionId == transactionId)
                .Select(x => x.UserId)
                .FirstOrDefaultAsync();
        }
    }
}
