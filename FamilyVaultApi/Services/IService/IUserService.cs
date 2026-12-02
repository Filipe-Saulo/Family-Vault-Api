using FamilyVaultApi.Models.Dto.Requests.User;
using FamilyVaultApi.Models.Dto.Responses.User;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Models.Internal.Enums;
using System.Security.Claims;

namespace FamilyVaultApi.Services.IService
{
    public interface IUserService
    {
        Task<PagedResult<UserResponseDto>> GetUsersAsync(UserQueryRequestDto query, ClaimsPrincipal? userClaims = null);
        Task<UserResponseDto> GetMeAsync(ClaimsPrincipal userClaims);
        Task<UserResponseDto> CreateUserAsync(CreateUserRequestDto dto);
        Task<UserResponseDto> UpdateUserAsync(string userId, UpdateUserDto dto, ClaimsPrincipal userClaims);
        Task UpdateMyCurrencyAsync(UpdateCurrencyDto dto, ClaimsPrincipal userClaims);
        Task DeleteUserAsync(string userId, ClaimsPrincipal userClaims);
        Task<UserResponseDto> ChangeRoleAsync(string userId, ChangeUserRoleDto dto, ClaimsPrincipal userClaims);
        Task<List<PermissionCode>> GetPermissionsAsync(string userId, ClaimsPrincipal? userClaims = null);
        Task GrantPermissionAsync(string userId, PermissionCode permission);
        Task RevokePermissionAsync(string userId, PermissionCode permission);
    }
}
