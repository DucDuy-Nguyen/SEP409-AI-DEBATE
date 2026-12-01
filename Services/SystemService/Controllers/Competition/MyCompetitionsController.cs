using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Participation;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.Controllers.Competition
{
    [ApiController]
    [Authorize]
    [Route("api/me/competitions")]
    public class MyCompetitionsController : ControllerBase
    {
        private readonly ICompetitionParticipationService _service;

        public MyCompetitionsController(ICompetitionParticipationService service) => _service = service;

        /// <summary>
        /// Competitions I entered (registration or team), with my matches and result.
        /// GET api/me/competitions?scope=active|history|all (default all; active ones first).
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> GetMine([FromQuery] MyCompetitionsQuery query, CancellationToken ct)
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            var result = await _service.GetMyCompetitionsAsync(userId, query, ct);
            return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
        }
    }
}
