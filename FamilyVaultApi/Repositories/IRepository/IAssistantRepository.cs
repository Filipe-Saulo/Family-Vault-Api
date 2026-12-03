using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Models.Internal;

namespace FamilyVaultApi.Repositories.IRepository
{
    public interface IAssistantRepository
    {
        // Falas aceitas do usuário no período [fromUtc, toUtc)
        Task<int> CountAsync(string userId, DateTime fromUtc, DateTime toUtc);
        Task<int> AddAsync(string userId, DateTime createdAtUtc);
        Task RemoveAsync(int assistantRequestId);
        // Categorias globais e as do usuário, com o propósito
        Task<List<AssistantCategoryOption>> GetCategoriesAsync(string userId);
        Task<string> GetUserCurrencyAsync(string userId);
        // Recorrentes Active do usuário (sem rastreamento), para casar com as falas
        Task<List<RecurringTransaction>> GetActiveRecurringsAsync(string userId);
    }
}
