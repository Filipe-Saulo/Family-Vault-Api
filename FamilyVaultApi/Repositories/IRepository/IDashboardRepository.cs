using FamilyVaultApi.Models.Dto.Requests.Dashboard;
using FamilyVaultApi.Models.Internal;

namespace FamilyVaultApi.Repositories.IRepository
{
    public interface IDashboardRepository
    {
        // Totais agregados por (data, moeda, categoria, tipo), sem converter
        Task<List<DashboardAggregate>> GetAggregatesAsync(DashboardQueryRequestDto query);
        // Moeda atual do usuário; BRL se não existe
        Task<string> GetUserCurrencyAsync(string userId);
    }
}
