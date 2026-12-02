using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.KnowledgeBase;
using SystemService.BLL.Services.KnowledgeBase.Interfaces;

namespace SystemService.Controllers
{
    /// <summary>
    /// Evidence bank (Ngân hàng dẫn chứng) for every signed-in user: approved evidence with its publisher and the link
    /// to the original article, search by keyword or by meaning, a per-user saved list, and suggestions for the motion
    /// of a practice session. Managing the evidence stays in api/knowledge-base (Organizer, Admin).
    /// </summary>
    [ApiController]
    [Route("api/evidence-bank")]
    [Authorize]
    public class EvidenceBankController : ControllerBase
    {
        private readonly IEvidenceBankService _service;

        public EvidenceBankController(IEvidenceBankService service)
        {
            _service = service;
        }

        /// <summary>Topics (education, technology, environment, society) with their number of pieces of evidence.</summary>
        [HttpGet("topics")]
        public async Task<IActionResult> GetTopics(CancellationToken ct)
            => Map(await _service.GetTopicsAsync(ct));

        /// <summary>Search: ?topic=&amp;q=&amp;mode=keyword|semantic&amp;page=1&amp;pageSize=20. "semantic" needs q.</summary>
        [HttpGet("facts")]
        public async Task<IActionResult> Search(
            [FromQuery] string? topic, [FromQuery] string? q, [FromQuery] string? mode,
            [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        {
            if (CurrentUserId is not int userId) return NoUser();
            return Map(await _service.SearchAsync(userId, topic, q, mode, page, pageSize, ct));
        }

        /// <summary>
        /// Evidence for the motion of a practice session the user plays in (the room panel). Optional ?q= replaces the
        /// motion as the search text. Refused in a competition match.
        /// </summary>
        [HttpGet("sessions/{sessionId:int}/suggestions")]
        public async Task<IActionResult> GetSessionSuggestions(
            int sessionId, [FromQuery] string? q, [FromQuery] int limit = 8, CancellationToken ct = default)
        {
            if (CurrentUserId is not int userId) return NoUser();
            return Map(await _service.GetSessionSuggestionsAsync(userId, sessionId, q, limit, ct));
        }

        [HttpGet("saved")]
        public async Task<IActionResult> ListSaved(
            [FromQuery] string? topic, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        {
            if (CurrentUserId is not int userId) return NoUser();
            return Map(await _service.ListSavedAsync(userId, topic, page, pageSize, ct));
        }

        /// <summary>Save a piece of evidence (body: { "factId": "..." }). Saving it again returns the saved copy.</summary>
        [HttpPost("saved")]
        public async Task<IActionResult> Save([FromBody] SaveEvidenceRequest request, CancellationToken ct)
        {
            if (CurrentUserId is not int userId) return NoUser();
            return Map(await _service.SaveAsync(userId, request?.FactId ?? Guid.Empty, ct));
        }

        [HttpDelete("saved/{factId:guid}")]
        public async Task<IActionResult> RemoveSaved(Guid factId, CancellationToken ct)
        {
            if (CurrentUserId is not int userId) return NoUser();
            return Map(await _service.RemoveSavedAsync(userId, factId, ct));
        }

        private int? CurrentUserId =>
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        private IActionResult NoUser() => Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));

        private IActionResult Map<T>(ApiResponse<T> result)
        {
            if (result.Success) return Ok(result);
            var code = (result.Errors as ApiErrorDetail)?.Code ?? result.Code;
            return code switch
            {
                EvidenceBankErrorCodes.NotFound => NotFound(result),
                EvidenceBankErrorCodes.NotParticipant => StatusCode(StatusCodes.Status403Forbidden, result),
                EvidenceBankErrorCodes.NotAllowedInCompetition => StatusCode(StatusCodes.Status403Forbidden, result),
                EvidenceBankErrorCodes.SavedLimitReached => Conflict(result),
                EvidenceBankErrorCodes.Unavailable => StatusCode(StatusCodes.Status503ServiceUnavailable, result),
                _ => BadRequest(result),
            };
        }
    }
}
