using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.Services.Debate.Implementations;
using SystemService.BLL.Services.Debate.Interfaces;

namespace SystemService.Controllers.Debate
{
    /// <summary>Camera / voice recordings of the arguments (see DebateRecordingService for who may see them).</summary>
    [ApiController]
    [Authorize]
    [Route("api/debate")]
    public class DebateRecordingsController : ControllerBase
    {
        private readonly IDebateRecordingService _service;

        public DebateRecordingsController(IDebateRecordingService service) => _service = service;

        private int? UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        private IActionResult Fail<T>(ApiResponse<T> result) => (result.Errors as ApiErrorDetail)?.Code switch
        {
            DebateErrorCodes.SessionNotFound => NotFound(result),
            DebateErrorCodes.NotParticipant => StatusCode(StatusCodes.Status403Forbidden, result),
            _ => BadRequest(result),
        };

        public sealed class UploadDebateRecordingFormRequest
        {
            public IFormFile? File { get; set; }
            public string? Kind { get; set; }
            public int? DurationSeconds { get; set; }
        }

        /// <summary>The speaker uploads the recording of their argument: multipart "file", "kind" (video|audio), optional "durationSeconds".</summary>
        [HttpPost("{sessionId:int}/arguments/{argumentId:int}/recording")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(DebateRecordingService.MaxBytes + 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = DebateRecordingService.MaxBytes + 1024 * 1024)]
        public async Task<IActionResult> Upload(int sessionId, int argumentId, [FromForm] UploadDebateRecordingFormRequest form, CancellationToken ct)
        {
            if (UserId is not int userId) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            if (form.File == null) return BadRequest(ApiResponse<object>.FailureResponse("file is required.", new ApiErrorDetail(DebateErrorCodes.InvalidRequest)));
            await using var stream = form.File.OpenReadStream();
            var result = await _service.UploadAsync(userId, sessionId, argumentId, form.Kind ?? "video", form.File.ContentType, form.File.Length, stream, form.DurationSeconds, ct);
            return result.Success ? Ok(result) : Fail(result);
        }

        /// <summary>Recordings of a session, in speaking order.</summary>
        [HttpGet("{sessionId:int}/recordings")]
        public async Task<IActionResult> List(int sessionId, CancellationToken ct)
        {
            if (UserId is not int userId) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            var result = await _service.ListAsync(userId, sessionId, ct);
            return result.Success ? Ok(result) : Fail(result);
        }

        /// <summary>The file (range requests supported, for seeking in a player).</summary>
        [HttpGet("recordings/{recordingId:long}/content")]
        public async Task<IActionResult> Content(long recordingId, CancellationToken ct)
        {
            if (UserId is not int userId) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            var result = await _service.OpenAsync(userId, recordingId, ct);
            if (!result.Success) return Fail(result);
            return File(result.Data!.Stream, result.Data.ContentType, enableRangeProcessing: true);
        }
    }
}
