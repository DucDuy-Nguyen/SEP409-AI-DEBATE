using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.DTOs.Competition.Match;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.Controllers.Competition
{
    [ApiController]
    [Route("api/[controller]")]
    public class CompetitionsController : ControllerBase
    {
        private readonly ICompetitionService _competitionService;
        private readonly ICompetitionDebateBridgeService _bridgeService;
        private readonly ICompetitionDraftService _draftService;

        public CompetitionsController(
            ICompetitionService competitionService,
            ICompetitionDebateBridgeService bridgeService,
            ICompetitionDraftService draftService)
        {
            _competitionService = competitionService;
            _bridgeService = bridgeService;
            _draftService = draftService;
        }

        [Authorize]
        [HttpPost("matches/{matchId:int}/prepare-debate")]
        public async Task<IActionResult> PrepareMatchDebate(
            int matchId, [FromBody] PrepareMatchDebateRequest request, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _bridgeService.PrepareMatchDebateAsync(userId, matchId, request.TopicId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreateCompetitionRequest request, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<CompetitionResponse>.FailureResponse("Unauthorized access."));
            }

            if (request != null && string.IsNullOrWhiteSpace(request.RequestId)
                && Request.Headers.TryGetValue("X-Idempotency-Key", out var headerKey))
            {
                request.RequestId = headerKey.ToString();
            }

            var result = await _competitionService.CreateAsync(userId, request!, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        [HttpGet]
        public async Task<IActionResult> GetList([FromQuery] CompetitionQueryRequest query, CancellationToken cancellationToken)
        {
            // The organizers' management page lists their past competitions too
            if (string.IsNullOrWhiteSpace(query.Scope) && User.IsInRole("Organizer")) query.Scope = "all";
            var result = await _competitionService.GetListAsync(query, cancellationToken, User.IsInRole("Admin"));
            return result.Success ? Ok(result) : BadRequest(result);
        }

        [HttpGet("{id}")]
        public async Task<IActionResult> GetById(int id, CancellationToken cancellationToken)
        {
            int? viewerId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null;
            var result = await _competitionService.GetByIdAsync(id, cancellationToken, viewerId, User.IsInRole("Admin"));
            if (!result.Success)
            {
                return NotFound(result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpPatch("{id}")]
        public async Task<IActionResult> Patch(int id, [FromBody] PatchCompetitionRequest request, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<CompetitionResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _competitionService.PatchAsync(id, userId, request, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpPost("{id}/open-registration")]
        public async Task<IActionResult> OpenRegistration(int id, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _competitionService.OpenRegistrationAsync(id, userId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpPost("{id}/close-registration")]
        public async Task<IActionResult> CloseRegistration(int id, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _competitionService.CloseRegistrationAsync(id, userId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpPost("{id}/start")]
        public async Task<IActionResult> Start(int id, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _competitionService.StartCompetitionAsync(id, userId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpPost("{id}/complete")]
        public async Task<IActionResult> Complete(int id, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _competitionService.CompleteCompetitionAsync(id, userId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpPost("{id}/cancel")]
        public async Task<IActionResult> Cancel(int id, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _competitionService.CancelCompetitionAsync(id, userId, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        /// <summary>
        /// Deletes a draft that was never sent for review or was rejected. Rights are charged on approval, so it costs
        /// nothing; a right charged on an older draft, when it was created, is refunded.
        /// </summary>
        [Authorize]
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> DeleteDraft(int id, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            }

            var result = await _draftService.DeleteDraftAsync(userId, id, cancellationToken);
            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }
    }
}
