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
        private const long MaxCoverMultipartBytes = 55L * 1024 * 1024;
        private readonly ICompetitionService _competitionService;
        private readonly ICompetitionDebateBridgeService _bridgeService;

        public CompetitionsController(
            ICompetitionService competitionService,
            ICompetitionDebateBridgeService bridgeService)
        {
            _competitionService = competitionService;
            _bridgeService = bridgeService;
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

        [Authorize]
        [HttpPut("{id:int}/image")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(MaxCoverMultipartBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxCoverMultipartBytes)]
        public async Task<IActionResult> UploadCoverImage(int id, IFormFile? file, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<CompetitionImageResult>.FailureResponse("Unauthorized access."));
            }

            if (file == null)
            {
                return BadRequest(ApiResponse<CompetitionImageResult>.FailureResponse("Vui lòng chọn tệp ảnh bìa."));
            }

            await using var stream = file.OpenReadStream();
            var result = await _competitionService.UploadCoverImageAsync(
                id, userId, file.FileName, file.ContentType, file.Length, stream, cancellationToken);

            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }

        [AllowAnonymous]
        [HttpGet("{id:int}/image")]
        public async Task<IActionResult> GetCoverImage(int id, CancellationToken cancellationToken)
        {
            var result = await _competitionService.OpenCoverImageAsync(id, cancellationToken);
            if (!result.Success)
            {
                return NotFound(ApiResponse<object>.FailureResponse(result.Message));
            }

            Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return File(result.Data.Stream, result.Data.ContentType);
        }

        [Authorize]
        [HttpDelete("{id:int}/image")]
        public async Task<IActionResult> DeleteCoverImage(int id, CancellationToken cancellationToken)
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(ApiResponse<CompetitionImageResult>.FailureResponse("Unauthorized access."));
            }

            var result = await _competitionService.DeleteCoverImageAsync(
                id, userId, User.IsInRole("Admin"), cancellationToken);

            if (!result.Success)
            {
                return CompetitionHttpErrors.Map(this, result);
            }
            return Ok(result);
        }
    }
}
