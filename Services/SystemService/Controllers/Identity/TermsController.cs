using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Terms;
using SystemService.BLL.Services.Terms;

namespace SystemService.Controllers.Identity
{
    /// <summary>
    /// Participant and organizer terms: read them (anyone), see what I agreed to, agree to the current version.
    /// Agreeing is recorded; creating / submitting a competition and entering one check it.
    /// </summary>
    [ApiController]
    [Route("api/terms")]
    public class TermsController : ControllerBase
    {
        private readonly ITermsService _service;

        public TermsController(ITermsService service) => _service = service;

        private int? UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var v) ? v : null;

        /// <summary>The current terms: type = participant or organizer.</summary>
        [HttpGet("{type}")]
        [AllowAnonymous]
        public IActionResult Get(string type)
        {
            var r = _service.Get(type);
            return r.Success ? Ok(r) : NotFound(r);
        }

        [HttpGet("me")]
        [Authorize]
        public async Task<IActionResult> Mine(CancellationToken ct)
        {
            if (UserId is not int userId) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            return Ok(await _service.GetMyStatusAsync(userId, ct));
        }

        /// <summary>body { version, competitionId? }: competitionId is required for participant terms.</summary>
        [HttpPost("{type}/accept")]
        [Authorize]
        public async Task<IActionResult> Accept(string type, [FromBody] AcceptTermsRequest? request, CancellationToken ct)
        {
            if (UserId is not int userId) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            var r = await _service.AcceptAsync(userId, type, request ?? new AcceptTermsRequest(), ct);
            return r.Success ? Ok(r) : (r.Code == "TERMS_VERSION_OUTDATED" ? Conflict(r) : BadRequest(r));
        }
    }
}
