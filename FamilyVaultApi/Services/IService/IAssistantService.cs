using FamilyVaultApi.Models.Dto.Requests.Assistant;
using FamilyVaultApi.Models.Dto.Responses.Assistant;
using System.Security.Claims;

namespace FamilyVaultApi.Services.IService
{
    public interface IAssistantService
    {
        Task<AssistantInterpretResponseDto> InterpretAsync(AssistantInterpretRequestDto dto, ClaimsPrincipal userClaims, CancellationToken cancellationToken);
    }
}
