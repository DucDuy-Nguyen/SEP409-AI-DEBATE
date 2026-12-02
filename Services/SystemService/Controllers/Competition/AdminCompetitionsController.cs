using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Admin;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.Controllers.Competition
{
    /// <summary>
    /// Admin competition management: view every competition, hide it from the public lists, block it. There is no edit
    /// endpoint on purpose: the organizer is responsible for the content (approval goes through /api/admin/competition-reviews).
    /// </summary>
    [ApiController]
    [Authorize(Roles = "Admin")]
    [Route("api/admin/competitions")]
    public class AdminCompetitionsController : ControllerBase
    {
        private readonly IAdminCompetitionService _service;

        public AdminCompetitionsController(IAdminCompetitionService service) => _service = service;

        private int? UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var v) ? v : null;
        private IActionResult NoUser() => Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));

        /// <summary>keyword, status, approvalStatus, competitionType, visibility (all|visible|hidden|blocked), page, pageSize.</summary>
        [HttpGet]
        public async Task<IActionResult> List([FromQuery] AdminCompetitionQuery query, CancellationToken ct)
            => Ok(await _service.ListAsync(query, ct));

        [HttpGet("{id:int}")]
        public async Task<IActionResult> Get(int id, CancellationToken ct)
        {
            var r = await _service.GetAsync(id, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpPost("{id:int}/block")]
        public async Task<IActionResult> Block(int id, [FromBody] AdminModerationRequest? request, CancellationToken ct)
        {
            if (UserId is not int adminId) return NoUser();
            var r = await _service.BlockAsync(adminId, id, request?.Reason, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpPost("{id:int}/unblock")]
        public async Task<IActionResult> Unblock(int id, CancellationToken ct)
        {
            if (UserId is not int adminId) return NoUser();
            var r = await _service.UnblockAsync(adminId, id, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpPost("{id:int}/hide")]
        public async Task<IActionResult> Hide(int id, [FromBody] AdminModerationRequest? request, CancellationToken ct)
        {
            if (UserId is not int adminId) return NoUser();
            var r = await _service.HideAsync(adminId, id, request?.Reason, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpPost("{id:int}/unhide")]
        public async Task<IActionResult> Unhide(int id, CancellationToken ct)
        {
            if (UserId is not int adminId) return NoUser();
            var r = await _service.UnhideAsync(adminId, id, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }
    }
}
