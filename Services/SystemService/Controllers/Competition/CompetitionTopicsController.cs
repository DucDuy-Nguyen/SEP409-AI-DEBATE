using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Topics;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.Controllers.Competition
{
    /// <summary>A competition's own topics: the organizer writes them; judges and admins read them.</summary>
    [ApiController]
    [Authorize]
    [Route("api/competitions/{id:int}/topics")]
    public class CompetitionTopicsController : ControllerBase
    {
        private readonly ICompetitionTopicService _service;

        public CompetitionTopicsController(ICompetitionTopicService service) => _service = service;

        private int? UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var v) ? v : null;
        private IActionResult NoUser() => Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));

        [HttpGet]
        public async Task<IActionResult> List(int id, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.ListAsync(userId, User.IsInRole("Admin"), id, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpPost]
        public async Task<IActionResult> Create(int id, [FromBody] SaveCompetitionTopicRequest request, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.CreateAsync(userId, id, request, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpPut("{topicId:int}")]
        public async Task<IActionResult> Update(int id, int topicId, [FromBody] SaveCompetitionTopicRequest request, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.UpdateAsync(userId, id, topicId, request, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpDelete("{topicId:int}")]
        public async Task<IActionResult> Delete(int id, int topicId, CancellationToken ct)
        {
            if (UserId is not int userId) return NoUser();
            var r = await _service.DeleteAsync(userId, id, topicId, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }
    }

    /// <summary>Admins may take a competition topic down (and back). They never edit it.</summary>
    [ApiController]
    [Authorize(Roles = "Admin")]
    [Route("api/admin/competitions/{id:int}/topics/{topicId:int}")]
    public class AdminCompetitionTopicsController : ControllerBase
    {
        private readonly ICompetitionTopicService _service;

        public AdminCompetitionTopicsController(ICompetitionTopicService service) => _service = service;

        private int? UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var v) ? v : null;

        [HttpPost("block")]
        public async Task<IActionResult> Block(int id, int topicId, [FromBody] BlockTopicRequest? request, CancellationToken ct)
        {
            if (UserId is not int adminId) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            var r = await _service.BlockAsync(adminId, id, topicId, request?.Reason, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }

        [HttpPost("unblock")]
        public async Task<IActionResult> Unblock(int id, int topicId, CancellationToken ct)
        {
            if (UserId is not int adminId) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
            var r = await _service.UnblockAsync(adminId, id, topicId, ct);
            return r.Success ? Ok(r) : CompetitionHttpErrors.Map(this, r);
        }
    }
}
