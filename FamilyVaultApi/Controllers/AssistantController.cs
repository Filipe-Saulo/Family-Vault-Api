using FamilyVaultApi.Common;
using FamilyVaultApi.Models.Dto.Requests.Assistant;
using FamilyVaultApi.Models.Dto.Responses.Assistant;
using FamilyVaultApi.Services.IService;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FamilyVaultApi.Controllers
{
    [ApiController]
    [Route("api/assistant")]
    public class AssistantController : ControllerBase
    {
        private readonly IAssistantService _service;

        public AssistantController(IAssistantService service)
        {
            _service = service;
        }

        // Só interpreta: não grava lançamento nenhum (salvar usa as rotas de transação e recorrência)
        [HttpPost("interpret")]
        [Authorize(Roles = "User")]
        public async Task<ActionResult<ApiResponse<AssistantInterpretResponseDto>>> Interpret([FromBody] AssistantInterpretRequestDto dto, CancellationToken cancellationToken)
        {
            var result = await _service.InterpretAsync(dto, User, cancellationToken);
            return Ok(ApiResponse<AssistantInterpretResponseDto>.Ok(result));
        }
    }
}
