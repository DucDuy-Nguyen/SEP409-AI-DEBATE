using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Identity;
using SystemService.BLL.Services.Identity.Interfaces;

namespace SystemService.Controllers.Identity
{
    [ApiController]
    [Route("api/admin/organizer-verifications")]
    [Authorize(Roles = "Admin")]
    public sealed class AdminOrganizerVerificationsController : ControllerBase
    {
        private readonly IOrganizerVerificationService _service;

        public AdminOrganizerVerificationsController(IOrganizerVerificationService service)
        {
            _service = service;
        }

        private int? CurrentAdminId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        [HttpGet]
        public async Task<IActionResult> List(
            [FromQuery] string? status = "Pending",
            [FromQuery] string? keyword = null,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            CancellationToken ct = default)
        {
            var res = await _service.AdminListAsync(status, keyword, page, pageSize, ct);
            return res.Success ? Ok(res) : BadRequest(res);
        }

        [HttpGet("{requestId:long}")]
        public async Task<IActionResult> Detail(long requestId, CancellationToken ct)
        {
            var res = await _service.AdminGetDetailAsync(requestId, ct);
            if (!res.Success) return res.Code == "NOT_FOUND" ? NotFound(res) : BadRequest(res);
            return Ok(res);
        }

        [HttpGet("{requestId:long}/documents/{documentId:long}")]
        public async Task<IActionResult> GetDocument(long requestId, long documentId, CancellationToken ct)
        {
            var res = await _service.AdminOpenDocumentAsync(requestId, documentId, ct);
            if (!res.Success) return NotFound(res);
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return File(res.Data!.Stream, res.Data.ContentType, res.Data.FileName);
        }

        [HttpPost("{requestId:long}/approve")]
        public async Task<IActionResult> Approve(long requestId, [FromBody] ApproveOrganizerVerificationRequest? request, CancellationToken ct)
        {
            if (CurrentAdminId is not int adminId)
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));

            var res = await _service.AdminApproveAsync(adminId, requestId, request ?? new ApproveOrganizerVerificationRequest(), ct);
            if (!res.Success) return res.Code == "NOT_FOUND" ? NotFound(res) : BadRequest(res);
            return Ok(res);
        }

        [HttpPost("{requestId:long}/request-revision")]
        public async Task<IActionResult> RequestRevision(long requestId, [FromBody] RejectOrReviseVerificationRequest request, CancellationToken ct)
        {
            if (CurrentAdminId is not int adminId)
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));

            var res = await _service.AdminRequestRevisionAsync(adminId, requestId, request, ct);
            if (!res.Success) return res.Code == "NOT_FOUND" ? NotFound(res) : BadRequest(res);
            return Ok(res);
        }

        [HttpPost("{requestId:long}/reject")]
        public async Task<IActionResult> Reject(long requestId, [FromBody] RejectOrReviseVerificationRequest request, CancellationToken ct)
        {
            if (CurrentAdminId is not int adminId)
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));

            var res = await _service.AdminRejectAsync(adminId, requestId, request, ct);
            if (!res.Success) return res.Code == "NOT_FOUND" ? NotFound(res) : BadRequest(res);
            return Ok(res);
        }

        [HttpPost("users/{userId:int}/revoke")]
        public async Task<IActionResult> RevokeUser(int userId, [FromBody] RevokeOrganizerVerificationRequest request, CancellationToken ct)
        {
            if (CurrentAdminId is not int adminId)
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));

            var res = await _service.AdminRevokeUserAsync(adminId, userId, request, ct);
            if (!res.Success) return res.Code == "NOT_FOUND" ? NotFound(res) : BadRequest(res);
            return Ok(res);
        }
    }
}

