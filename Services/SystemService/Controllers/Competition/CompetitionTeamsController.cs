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
    [Route("api/competitions/{id}/teams")]
    public class CompetitionTeamsController : ControllerBase
    {
        private readonly ICompetitionTeamService _teamService;

        public CompetitionTeamsController(ICompetitionTeamService teamService)
        {
            _teamService = teamService;
        }

        [Authorize]
        [HttpPost]
        public async Task<IActionResult> CreateTeam(int id, [FromBody] CreateCompetitionTeamRequest request, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<CompetitionTeamResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _teamService.CreateTeamAsync(id, userId, request, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        /// <summary>Captain sends the team registration (roster must be full) to the organizer.</summary>
        [Authorize]
        [HttpPost("{teamId}/submit")]
        public async Task<IActionResult> SubmitRegistration(int id, int teamId, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<CompetitionTeamResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _teamService.SubmitRegistrationAsync(id, teamId, userId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        /// <summary>Competition creator approves a submitted team.</summary>
        [Authorize]
        [HttpPut("{teamId}/approve")]
        public async Task<IActionResult> ApproveTeam(int id, int teamId, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<CompetitionTeamResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _teamService.ApproveTeamAsync(id, teamId, userId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        /// <summary>Competition creator rejects a submitted team.</summary>
        [Authorize]
        [HttpPut("{teamId}/reject")]
        public async Task<IActionResult> RejectTeam(int id, int teamId, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<CompetitionTeamResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _teamService.RejectTeamAsync(id, teamId, userId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        [HttpGet]
        public async Task<IActionResult> GetList(int id, CancellationToken cancellationToken)
        {
            var result = await _teamService.GetListAsync(id, cancellationToken);
            return Ok(result);
        }

        [HttpGet("{teamId}")]
        public async Task<IActionResult> GetById(int id, int teamId, CancellationToken cancellationToken)
        {
            var result = await _teamService.GetByIdAsync(id, teamId, cancellationToken);
            if (!result.Success)
            {
                return NotFound(result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpDelete("{teamId}/members/me")]
        public async Task<IActionResult> LeaveTeam(int id, int teamId, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _teamService.LeaveTeamAsync(id, teamId, userId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpDelete("{teamId}/members/{userId}")]
        public async Task<IActionResult> RemoveMember(int id, int teamId, int userId, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int currentUserId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _teamService.RemoveMemberAsync(id, teamId, userId, currentUserId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpPost("{teamId}/withdraw")]
        public async Task<IActionResult> WithdrawTeam(int id, int teamId, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _teamService.WithdrawTeamAsync(id, teamId, userId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }
    }
}
