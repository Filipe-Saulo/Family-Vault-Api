using AutoMapper;
using AutoMapper.QueryableExtensions;
using FamilyVaultApi.Data;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Exceptions;
using FamilyVaultApi.Models.Dto.Requests.Category;
using FamilyVaultApi.Models.Dto.Responses.Category;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using FamilyVaultApi.Resources;
using Microsoft.EntityFrameworkCore;

namespace FamilyVaultApi.Repositories.Repository
{
    public class CategoryRepository : ICategoryRepository
    {
        private readonly DatabaseContext _context;
        private readonly IMapper _mapper;


        public CategoryRepository(DatabaseContext context, IMapper mapper)
        {
            _context = context;
            _mapper = mapper;
        }


        public async Task<CategoryResponseDto> AddAsync(CreateCategoryDto dto, string? userId)
        {
            var purposeExists = await _context.CategoryPurposes
            .AnyAsync(x => x.CategoryPurposeId == dto.CategoryPurposeId);


            if (!purposeExists)
                throw new NotFoundException(Messages.EntityPurpose, dto.CategoryPurposeId);


            var entity = _mapper.Map<Category>(dto);
            entity.UserId = userId;
            entity.CreatedAt = DateTime.UtcNow;


            _context.Categories.Add(entity);
            await _context.SaveChangesAsync();

            // a resposta traz o propósito aninhado, que não vem preenchido numa entidade recém-criada
            await _context.Entry(entity).Reference(x => x.Purpose).LoadAsync();


            return _mapper.Map<CategoryResponseDto>(entity);
        }


        public async Task<PagedResult<CategoryResponseDto>> GetAllAsync(CategoryQueryRequestDto query, string? ownerUserId)
        {
            var q = VisibleCategories(ownerUserId);


            if (!string.IsNullOrWhiteSpace(query.Description))
                q = q.Where(x => x.Description.Contains(query.Description));


            if (query.CategoryPurposeId.HasValue)
                q = q.Where(x => x.CategoryPurposeId == query.CategoryPurposeId);


            var total = await q.CountAsync();


            var items = await q
            .OrderBy(x => x.Description)
            .Skip((query.PageNumber - 1) * query.PageSize)
            .Take(query.PageSize)
            .ProjectTo<CategoryResponseDto>(_mapper.ConfigurationProvider)
            .ToListAsync();


            return new PagedResult<CategoryResponseDto>
            {
                TotalCount = total,
                PageNumber = query.PageNumber,
                PageSize = query.PageSize,
                Items = items
            };
        }


        public async Task<List<CategoryResponseDto>> GetLookupAsync(string? ownerUserId)
        {
            return await VisibleCategories(ownerUserId)
                .OrderBy(x => x.Description)
                .ProjectTo<CategoryResponseDto>(_mapper.ConfigurationProvider)
                .ToListAsync();
        }

        public async Task<CategoryResponseDto> UpdateAsync(int id, UpdateCategoryDto dto)
        {
            var entity = await _context.Categories.FindAsync(id);
            if (entity == null)
                throw new NotFoundException(Messages.EntityCategory, id);

            var purposeExists = await _context.CategoryPurposes
                .AnyAsync(x => x.CategoryPurposeId == dto.CategoryPurposeId);

            if (!purposeExists)
                throw new NotFoundException(Messages.EntityPurpose, dto.CategoryPurposeId);

            entity.Description = dto.Description;
            entity.CategoryPurposeId = dto.CategoryPurposeId;

            await _context.SaveChangesAsync();

            return _mapper.Map<CategoryResponseDto>(entity);
        }

        public async Task DeleteAsync(int id)
        {
            var entity = await _context.Categories.FindAsync(id);
            if (entity == null)
                throw new NotFoundException(Messages.EntityCategory, id);


            // fk_charges_suggested_category não tem SET NULL no banco (SQL Server): zera a sugestão antes, na mesma transação
            var strategy = _context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await _context.Database.BeginTransactionAsync();

                await _context.Charges
                    .Where(c => c.SuggestedCategoryId == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.SuggestedCategoryId, (int?)null));

                _context.Categories.Remove(entity);
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();
            });
        }

        public async Task MarkPendingChargesForCategorySuggestionAsync(int categoryId)
        {
            var category = await _context.Categories
                .AsNoTracking()
                .Where(c => c.CategoryId == categoryId)
                .Select(c => new { c.UserId, c.Description, PurposeCode = c.Purpose.Code })
                .FirstOrDefaultAsync();
            if (category == null || category.PurposeCode != "expense")
                return;

            var ownerUserId = category.UserId;

            // Conta que sugeria este mesmo nome como categoria nova passa a sugerir o id, sem IA
            var nameLower = category.Description.Trim().ToLower();
            await _context.Charges
                .Where(c => c.Status == ChargeStatus.PendingReview && c.SuggestedCategoryId == null
                    && (ownerUserId == null || c.UserId == ownerUserId)
                    && ((c.SuggestedNewCategoryNamePt != null && c.SuggestedNewCategoryNamePt.Trim().ToLower() == nameLower)
                        || (c.SuggestedNewCategoryNameEn != null && c.SuggestedNewCategoryNameEn.Trim().ToLower() == nameLower)))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.SuggestedCategoryId, (int?)categoryId)
                    .SetProperty(c => c.SuggestedNewCategoryNamePt, (string?)null)
                    .SetProperty(c => c.SuggestedNewCategoryNameEn, (string?)null));

            await _context.Charges
                .Where(c => c.Status == ChargeStatus.PendingReview && c.SuggestedCategoryId == null && c.SuggestedNewCategoryNamePt == null
                    && !c.NeedsCategorySuggestion && (ownerUserId == null || c.UserId == ownerUserId))
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.NeedsCategorySuggestion, true));
        }

        // ownerUserId nulo: só as globais; preenchido: as globais e as desse usuário
        private IQueryable<Category> VisibleCategories(string? ownerUserId)
        {
            if (ownerUserId == null)
                return _context.Categories.Where(x => x.UserId == null);

            return _context.Categories.Where(x => x.UserId == null || x.UserId == ownerUserId);
        }

        public async Task<CategoryAccessInfo?> GetAccessInfoAsync(int categoryId)
        {
            return await _context.Categories
                .Where(x => x.CategoryId == categoryId)
                .Select(x => new CategoryAccessInfo { UserId = x.UserId, CategoryPurposeId = x.CategoryPurposeId })
                .FirstOrDefaultAsync();
        }

        public async Task<int> CountTransactionsAsync(int categoryId)
        {
            return await _context.Transactions.CountAsync(x => x.CategoryId == categoryId);
        }

        public async Task<int> CountRecurringTransactionsAsync(int categoryId)
        {
            return await _context.RecurringTransactions.CountAsync(x => x.CategoryId == categoryId);
        }

        public async Task<bool> IsAvailableToUserAsync(int categoryId, string userId)
        {
            return await _context.Categories
                .AnyAsync(x => x.CategoryId == categoryId && (x.UserId == null || x.UserId == userId));
        }

        // Mesmo nome (sem diferenciar maiúsculas nem espaços nas pontas) entre as categorias que o dono enxerga
        public async Task<bool> DescriptionExistsAsync(string description, string? ownerUserId, int? ignoreCategoryId)
        {
            var descriptionLower = description.Trim().ToLower();

            return await VisibleCategories(ownerUserId)
                .AnyAsync(x => x.CategoryId != ignoreCategoryId && x.Description.Trim().ToLower() == descriptionLower);
        }

        public async Task<CategoryPurposeCode?> GetPurposeCodeAsync(int categoryId)
        {
            var code = await _context.Categories
                .Where(x => x.CategoryId == categoryId)
                .Select(x => x.Purpose.Code)
                .FirstOrDefaultAsync();

            if (code == null)
                return null;

            return Enum.Parse<CategoryPurposeCode>(code, true);
        }
    }
}
