using FamilyVaultApi.Models.Dto.Requests.RecurringTransaction;
using FamilyVaultApi.Models.Dto.Responses.RecurringTransactionResponse;
using FamilyVaultApi.Models.Internal;
using System.Security.Claims;

namespace FamilyVaultApi.Services.IService
{
    public interface IRecurringTransactionService
    {
        Task<RecurringTransactionResponseDto> CreateAsync(CreateRecurringTransactionDto dto, ClaimsPrincipal userClaims);
        Task<PagedResult<RecurringTransactionResponseDto>> GetAllAsync(RecurringTransactionQueryRequestDto query, ClaimsPrincipal userClaims);
        Task<RecurringTransactionResponseDto> GetByIdAsync(int id, ClaimsPrincipal userClaims);
        Task<RecurringTransactionResponseDto> UpdateAsync(int id, UpdateRecurringTransactionDto dto, ClaimsPrincipal userClaims);
        Task<ReplaceRecurringTransactionResponseDto> ReplaceAsync(int id, ReplaceRecurringTransactionDto dto, ClaimsPrincipal userClaims);
        Task<RecurringTransactionResponseDto> PauseAsync(int id, ClaimsPrincipal userClaims);
        Task<RecurringTransactionResponseDto> ResumeAsync(int id, ClaimsPrincipal userClaims);
        Task DeleteAsync(int id, ClaimsPrincipal userClaims);
    }
}
