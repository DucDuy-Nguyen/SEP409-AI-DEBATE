using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Payment.Interfaces;

namespace SystemService.Controllers.Payment
{
    [ApiController]
    [Route("api/me")]
    [Authorize]
    public class MeEntitlementsController : ControllerBase
    {
        private readonly IEntitlementService _entitlementService;

        public MeEntitlementsController(IEntitlementService entitlementService)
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

        [HttpGet("debate-passes")]
        public async Task<IActionResult> GetMyDebatePasses(CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (!userId.HasValue)
            {
                return Unauthorized(ApiResponse<DebatePassesSummaryResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _entitlementService.GetMyDebatePassesAsync(userId.Value, cancellationToken);
            return result.Success ? Ok(result) : BadRequest(result);
        }

        [HttpGet("organizer-entitlements")]
        public async Task<IActionResult> GetMyOrganizerEntitlements(CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (!userId.HasValue)
            {
                return Unauthorized(ApiResponse<OrganizerEntitlementsSummaryResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _entitlementService.GetMyOrganizerEntitlementsAsync(userId.Value, cancellationToken);
            return result.Success ? Ok(result) : BadRequest(result);
        }

        [HttpGet("package-usage-history")]
        public async Task<IActionResult> GetMyPackageUsageHistory(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            [FromQuery] string? usageType = null,
            CancellationToken cancellationToken = default)
        {
            var userId = GetCurrentUserId();
            if (!userId.HasValue)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _entitlementService.GetMyUsageHistoryAsync(userId.Value, page, pageSize, usageType, cancellationToken);
            return result.Success ? Ok(result) : BadRequest(result);
        }
    }
}
