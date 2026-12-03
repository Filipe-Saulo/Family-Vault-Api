using FamilyVaultApi.Common;
using FamilyVaultApi.Data;
using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using FamilyVaultApi.Repositories.IRepository;
using Microsoft.EntityFrameworkCore;

namespace FamilyVaultApi.Repositories.Repository
{
    public class AssistantRepository : IAssistantRepository
    {
        private readonly DatabaseContext _context;

        public AssistantRepository(DatabaseContext context)
        {
            _context = context;
        }

        public async Task<int> CountAsync(string userId, DateTime fromUtc, DateTime toUtc)
        {
            return await _context.AssistantRequests
                .AsNoTracking()
                .CountAsync(a => a.UserId == userId && a.CreatedAt >= fromUtc && a.CreatedAt < toUtc);
        }

        public async Task<int> AddAsync(string userId, DateTime createdAtUtc)
        {
            var request = new AssistantRequest { UserId = userId, CreatedAt = createdAtUtc };
            _context.AssistantRequests.Add(request);
            await _context.SaveChangesAsync();
            return request.AssistantRequestId;
        }

        public async Task RemoveAsync(int assistantRequestId)
        {
            await _context.AssistantRequests
                .Where(a => a.AssistantRequestId == assistantRequestId)
                .ExecuteDeleteAsync();
        }

        public async Task<List<AssistantCategoryOption>> GetCategoriesAsync(string userId)
        {
            var categories = await _context.Categories
                .AsNoTracking()
                .Where(c => c.UserId == null || c.UserId == userId)
                .OrderBy(c => c.Description)
                .Select(c => new { c.CategoryId, c.Description, Purpose = c.Purpose.Code })
                .ToListAsync();

            return categories.Select(c => new AssistantCategoryOption(c.CategoryId, c.Description, c.Purpose)).ToList();
        }

        public async Task<string> GetUserCurrencyAsync(string userId)
        {
            return await _context.Users
                .Where(x => x.Id == userId)
                .Select(x => x.Currency)
                .FirstOrDefaultAsync() ?? Currencies.Default;
        }

        public async Task<List<RecurringTransaction>> GetActiveRecurringsAsync(string userId)
        {
            return await _context.RecurringTransactions
                .AsNoTracking()
                .Where(r => r.UserId == userId && r.Status == RecurringStatus.Active)
                .ToListAsync();
        }
    }
}
