using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.Controllers.Competition
{
    /// <summary>How much (percent) each scoring criterion counts in the matches of a competition.</summary>
    [ApiController]
    [Route("api/competitions/{id:int}/criteria-weights")]
    public class CompetitionCriteriaWeightController : ControllerBase
    {
        private readonly ICompetitionCriteriaWeightService _service;

        public CompetitionCriteriaWeightController(ICompetitionCriteriaWeightService service) => _service = service;

        private int? UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var v) ? v : null;

        /// <summary>Public for a published competition (participants see how they are scored); a draft only for its organizer.</summary>
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> Get(int id, CancellationToken ct)
        {
            var r = await _service.GetAsync(id, UserId, User.IsInRole("Admin"), ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        /// <summary>The organizer, before the competition starts: every active criterion once, percents adding up to 100.</summary>
        [HttpPut]
        [Authorize]
        public async Task<IActionResult> Update(int id, [FromBody] UpdateCompetitionCriteriaWeightsRequest request, CancellationToken ct)
        {
            if (UserId is not int userId) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            var r = await _service.UpdateAsync(userId, id, request, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        /// <summary>Back to the system defaults.</summary>
        [HttpDelete]
        [Authorize]
        public async Task<IActionResult> Reset(int id, CancellationToken ct)
        {
            if (UserId is not int userId) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            var r = await _service.ResetAsync(userId, id, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }
    }
}
