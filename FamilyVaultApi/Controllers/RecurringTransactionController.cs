using FamilyVaultApi.Common;
using FamilyVaultApi.Models.Dto.Requests.RecurringTransaction;
using FamilyVaultApi.Models.Dto.Responses.RecurringTransactionResponse;
using FamilyVaultApi.Models.Internal;
using FamilyVaultApi.Resources;
using FamilyVaultApi.Services.IService;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FamilyVaultApi.Controllers
{
    [ApiController]
    [Route("api/recurring-transaction")]
    public class RecurringTransactionController : ControllerBase
    {
        private readonly IRecurringTransactionService _service;

        public RecurringTransactionController(IRecurringTransactionService service)
        {
            _service = service;
        }

        [HttpPost]
        [Authorize(Roles = "Administrator,User")]
        public async Task<ActionResult<ApiResponse<RecurringTransactionResponseDto>>> Post([FromBody] CreateRecurringTransactionDto dto)
        {
            var result = await _service.CreateAsync(dto, User);
            return CreatedAtAction(nameof(GetById), new { id = result.RecurringTransactionId },
                ApiResponse<RecurringTransactionResponseDto>.Created(result));
        }

        [HttpGet]
        [Authorize(Roles = "Administrator,User")]
        public async Task<ActionResult<ApiResponse<PagedResult<RecurringTransactionResponseDto>>>> GetAll([FromQuery] RecurringTransactionQueryRequestDto query)
        {
            var result = await _service.GetAllAsync(query, User);
            return Ok(ApiResponse<PagedResult<RecurringTransactionResponseDto>>.Ok(result));
        }

        [HttpGet("{id:int}")]
        [Authorize(Roles = "Administrator,User")]
        public async Task<ActionResult<ApiResponse<RecurringTransactionResponseDto>>> GetById(int id)
        {
            var result = await _service.GetByIdAsync(id, User);
            return Ok(ApiResponse<RecurringTransactionResponseDto>.Ok(result));
        }

        [HttpPut("{id:int}")]
        [Authorize(Roles = "Administrator,User")]
        public async Task<ActionResult<ApiResponse<RecurringTransactionResponseDto>>> Put(int id, [FromBody] UpdateRecurringTransactionDto dto)
        {
            var result = await _service.UpdateAsync(id, dto, User);
            return Ok(ApiResponse<RecurringTransactionResponseDto>.Ok(result, Messages.RecurringTransactionUpdated));
        }

        [HttpPost("{id:int}/replace")]
        [Authorize(Roles = "Administrator,User")]
        public async Task<ActionResult<ApiResponse<ReplaceRecurringTransactionResponseDto>>> Replace(int id, [FromBody] ReplaceRecurringTransactionDto dto)
        {
            var result = await _service.ReplaceAsync(id, dto, User);
            return Ok(ApiResponse<ReplaceRecurringTransactionResponseDto>.Ok(result, Messages.RecurringTransactionReplaced));
        }

        [HttpPost("{id:int}/pause")]
        [Authorize(Roles = "Administrator,User")]
        public async Task<ActionResult<ApiResponse<RecurringTransactionResponseDto>>> Pause(int id)
        {
            var result = await _service.PauseAsync(id, User);
            return Ok(ApiResponse<RecurringTransactionResponseDto>.Ok(result, Messages.RecurringTransactionPaused));
        }

        [HttpPost("{id:int}/resume")]
        [Authorize(Roles = "Administrator,User")]
        public async Task<ActionResult<ApiResponse<RecurringTransactionResponseDto>>> Resume(int id)
        {
            var result = await _service.ResumeAsync(id, User);
            return Ok(ApiResponse<RecurringTransactionResponseDto>.Ok(result, Messages.RecurringTransactionResumed));
        }

        [HttpDelete("{id:int}")]
        [Authorize(Roles = "Administrator,User")]
        public async Task<IActionResult> Delete(int id)
        {
            await _service.DeleteAsync(id, User);
            return NoContent();
        }
    }
}
