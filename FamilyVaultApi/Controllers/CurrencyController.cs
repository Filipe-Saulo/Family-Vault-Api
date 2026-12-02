using FamilyVaultApi.Common;
using FamilyVaultApi.Models.Dto.Responses;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FamilyVaultApi.Controllers
{
    [ApiController]
    [Route("api/currency")]
    public class CurrencyController : ControllerBase
    {
        [HttpGet]
        [Authorize]
        public ActionResult<ApiResponse<List<CurrencyResponseDto>>> GetAll()
        {
            var result = Currencies.Supported
                .Select(c => new CurrencyResponseDto { Code = c.Key, Decimals = c.Value })
                .ToList();

            return Ok(ApiResponse<List<CurrencyResponseDto>>.Ok(result));
        }
    }
}
