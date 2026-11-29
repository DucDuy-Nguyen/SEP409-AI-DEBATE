using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Payment.Interfaces;

namespace SystemService.Controllers.Payment
{
    [ApiController]
    [Route("api/admin/entitlements")]
    [Authorize(Roles = "Admin")]
    public class AdminEntitlementsController : ControllerBase
    {
        private readonly IEntitlementService _entitlementService;

        public AdminEntitlementsController(IEntitlementService entitlementService)
        {
            _entitlementService = entitlementService;
        }

        private int? GetCurrentUserId()
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (int.TryParse(userIdClaim, out int userId))
            {
                return userId;
            }
            return null;
        }

        [HttpPost("grant-debate-passes")]
        public async Task<IActionResult> GrantDebatePasses(
            [FromBody] AdminGrantDebatePassesRequest request,
            CancellationToken cancellationToken)
        {
            var adminUserId = GetCurrentUserId();
            if (!adminUserId.HasValue)
            {
                return Unauthorized(ApiResponse<AdminEntitlementGrantResponse>.FailureResponse("Unauthorized access."));
            }

            if (request != null && string.IsNullOrWhiteSpace(request.RequestId)
                && Request.Headers.TryGetValue("X-Idempotency-Key", out var headerKey))
            {
                request.RequestId = headerKey.ToString();
            }

            var result = await _entitlementService.AdminGrantDebatePassesAsync(adminUserId.Value, request!, cancellationToken);
            if (!result.Success)
            {
                if (result.Code == "FORBIDDEN")
                {
                    return StatusCode(StatusCodes.Status403Forbidden, result);
                }
                if (result.Code == "USER_NOT_FOUND")
                {
                    return NotFound(result);
                }
                return BadRequest(result);
            }
            return Ok(result);
        }

        [HttpGet("grants")]
        public async Task<IActionResult> GetGrants(
            [FromQuery] int? targetUserId = null,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            CancellationToken cancellationToken = default)
        {
            var result = await _entitlementService.GetAdminGrantsAsync(targetUserId, page, pageSize, cancellationToken);
            return result.Success ? Ok(result) : BadRequest(result);
        }
    }
}
