using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.Services.Debate.Interfaces;

namespace SystemService.Controllers.Debate
{
    [ApiController]
    [Authorize]
    [Route("api/debate/{sessionId:int}")]
    public sealed class DebateIntegrityController : ControllerBase
    {
        private readonly IDebateIntegrityService _integrityService;

        public DebateIntegrityController(IDebateIntegrityService integrityService)
        {
            _integrityService = integrityService;
        }

        private int? GetUserId()
            => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        private bool IsAdmin()
            => User.IsInRole("Admin") || User.IsInRole("Administrator");

        /// <summary>
        /// Idempotently records or updates a confirmed camera integrity event for the current participant.
        /// Never called per-frame; keyed by ClientEventKey to prevent duplicates on F5/retry.
        /// </summary>
        [HttpPost("integrity-events")]
        public async Task<IActionResult> RecordEvent(
            int sessionId,
            [FromBody] RecordIntegrityEventRequest request,
            CancellationToken cancellationToken)
        {
            var userId = GetUserId();
            if (!userId.HasValue) return Unauthorized(ApiResponse<object>.FailureResponse("Phiên đăng nhập không hợp lệ."));

            var res = await _integrityService.RecordEventAsync(sessionId, userId.Value, request, cancellationToken);
            return res.Success ? Ok(res) : BadRequest(res);
        }

        /// <summary>
        /// Returns session integrity summary & timeline for participants, assigned competition judges, organizers, or admins.
        /// </summary>
        [HttpGet("integrity-summary")]
        public async Task<IActionResult> GetSummary(int sessionId, CancellationToken cancellationToken)
        {
            var userId = GetUserId();
            if (!userId.HasValue) return Unauthorized(ApiResponse<object>.FailureResponse("Phiên đăng nhập không hợp lệ."));

            var res = await _integrityService.GetSessionSummaryAsync(sessionId, userId.Value, IsAdmin(), cancellationToken);
            if (!res.Success)
            {
                return res.Message.Contains("không có quyền") ? Forbid() : NotFound(res);
            }
            return Ok(res);
        }

        /// <summary>
        /// Allows an assigned competition judge, organizer, or admin to confirm or dismiss an integrity event with a note.
        /// </summary>
        [HttpPatch("integrity-events/{eventId:long}/review")]
        public async Task<IActionResult> ReviewEvent(
            int sessionId,
            long eventId,
            [FromBody] ReviewIntegrityEventRequest request,
            CancellationToken cancellationToken)
        {
            var userId = GetUserId();
            if (!userId.HasValue) return Unauthorized(ApiResponse<object>.FailureResponse("Phiên đăng nhập không hợp lệ."));

            var res = await _integrityService.ReviewEventAsync(sessionId, eventId, userId.Value, IsAdmin(), request, cancellationToken);
            if (!res.Success)
            {
                return res.Message.Contains("mới có quyền") ? Forbid() : BadRequest(res);
            }
            return Ok(res);
        }
    }
}
