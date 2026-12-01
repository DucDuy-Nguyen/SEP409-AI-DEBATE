using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Team;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.Controllers.Competition
{
    [ApiController]
    [Route("api/competitions/{id}")]
    public class CompetitionTeamRequestsController : ControllerBase
    {
        private readonly ICompetitionTeamRequestService _requestService;

        public CompetitionTeamRequestsController(ICompetitionTeamRequestService requestService)
        {
            _requestService = requestService;
        }

        [Authorize]
        [HttpPost("teams/{teamId}/invitations")]
        public async Task<IActionResult> SendInvitation(int id, int teamId, [FromBody] SendTeamInvitationRequest request, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int captainUserId))
            {
                return Unauthorized(ApiResponse<CompetitionTeamRequestResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _requestService.SendInvitationAsync(id, teamId, captainUserId, request, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        /// <summary>Captain looks up who to invite: q is part of a name or an exact user id. Returns at most 10 users.</summary>
        [Authorize]
        [HttpGet("teams/{teamId}/invitation-candidates")]
        public async Task<IActionResult> SearchInvitationCandidates(int id, int teamId, [FromQuery] string? q, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int captainUserId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _requestService.SearchInvitationCandidatesAsync(id, teamId, captainUserId, q, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        /// <summary>The invitation the captain's team is waiting on (data = null when none).</summary>
        [Authorize]
        [HttpGet("teams/{teamId}/invitations/pending")]
        public async Task<IActionResult> GetTeamPendingInvitation(int id, int teamId, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int captainUserId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _requestService.GetTeamPendingInvitationAsync(id, teamId, captainUserId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        /// <summary>The captain cancels the pending invitation so another user can be invited.</summary>
        [Authorize]
        [HttpPost("teams/{teamId}/invitations/{requestId}/cancel")]
        public async Task<IActionResult> CancelInvitation(int id, int teamId, long requestId, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int captainUserId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _requestService.CancelInvitationAsync(id, teamId, requestId, captainUserId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpGet("teams/invitations/me")]
        public async Task<IActionResult> GetMyInvitations(int id, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int currentUserId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _requestService.GetMyInvitationsAsync(id, currentUserId, cancellationToken);
            return Ok(result);
        }

        [Authorize]
        [HttpPost("teams/invitations/{requestId}/accept")]
        public async Task<IActionResult> AcceptInvitation(int id, long requestId, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int currentUserId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _requestService.AcceptInvitationAsync(id, requestId, currentUserId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpPost("teams/invitations/{requestId}/reject")]
        public async Task<IActionResult> RejectInvitation(int id, long requestId, [FromBody] RejectTeamRequestDto request, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int currentUserId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _requestService.RejectInvitationAsync(id, requestId, currentUserId, request, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }
    }
}
