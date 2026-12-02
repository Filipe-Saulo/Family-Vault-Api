using FamilyVaultApi.Data.Entities;
using FamilyVaultApi.Models.Dto.Requests.User;
using FamilyVaultApi.Models.Dto.Responses.User;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;

namespace FamilyVaultApi.Repositories.IRepository
{
    public interface IUserRepository
    {
        Task<PagedResult<UserResponseDto>> GetAllUsersAsync(UserQueryRequestDto query);
        Task<UserResponseDto> GetByIdAsync(string userId);
        Task<UserResponseDto> UpdateAsync(string userId, UpdateUserDto dto);
        Task SetCurrencyAsync(string userId, string currency);
        Task DeleteAsync(string userId);
        Task ChangeRoleAsync(User user, string role, string userName, string? email, string? phoneNumber);
        Task<bool> IsLastAdministratorAsync(string userId);
        Task<bool> IsAdministratorAsync(string userId);
        Task<List<PermissionCode>> GetPermissionsAsync(string userId);
        Task<bool> IsDemoUserAsync(string userId);
        Task GrantPermissionAsync(string userId, PermissionCode permission);
        Task RevokePermissionAsync(string userId, PermissionCode permission);
    }
}
