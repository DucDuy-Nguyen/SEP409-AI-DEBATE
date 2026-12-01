using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Organizer;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.Controllers.Competition
{
    /// <summary>
    /// Organiser workspace. The other organiser actions live in their own controllers:
    /// create / patch / open / close / start / complete / cancel (CompetitionsController), approve / reject / remove
    /// registrations (CompetitionRegistrationsController), bracket, assign a match judge, review and finalize
    /// (CompetitionTournamentController).
    /// </summary>
    [ApiController]
    [Authorize]
    public class CompetitionOrganizerController : ControllerBase
    {
        private readonly ICompetitionOrganizerService _service;

        public CompetitionOrganizerController(ICompetitionOrganizerService service) => _service = service;

        private int? ActorId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        private IActionResult NoUser() => Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));

        /// <summary>Competitions I created (MyRole "Owner") or judge (MyRole "Judge"), with to-do counts.</summary>
        [HttpGet("api/organizer/competitions")]
        public async Task<IActionResult> GetManagedCompetitions(CancellationToken ct)
        {
            if (ActorId is not int actor) return NoUser();
            return Ok(await _service.GetManagedCompetitionsAsync(actor, ct));
        }

        /// <summary>Matches I may judge: every match of my competitions, plus the matches assigned to me.
        /// GET api/organizer/matches?competitionId=&amp;status= (no status = Ready, Ongoing, Evaluating).</summary>
        [HttpGet("api/organizer/matches")]
        public async Task<IActionResult> GetMatchesToJudge([FromQuery] OrganizerMatchesQuery query, CancellationToken ct)
        {
            if (ActorId is not int actor) return NoUser();
            return Ok(await _service.GetMatchesToJudgeAsync(actor, query, ct));
        }

        /// <summary>Creator only: users to add. purpose=judge (organisers not taking part) or participant.
        /// Matches the keyword against name or email.</summary>
        [HttpGet("api/competitions/{id:int}/candidates")]
        public async Task<IActionResult> SearchCandidates(int id, [FromQuery] string? purpose, [FromQuery] string? keyword,
            [FromQuery] int limit = 20, CancellationToken ct = default)
        {
            if (ActorId is not int actor) return NoUser();
            var result = await _service.SearchCandidatesAsync(id, actor, purpose, keyword, limit, ct);
            return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
        }

        /// <summary>Creator only: add another organiser to the judge panel ({ userId } or { email }).</summary>
        [HttpPost("api/competitions/{id:int}/judges")]
        public async Task<IActionResult> AddJudge(int id, [FromBody] CompetitionUserRefRequest request, CancellationToken ct)
        {
            if (ActorId is not int actor) return NoUser();
            var result = await _service.AddJudgeAsync(id, actor, request, ct);
            return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
        }

        /// <summary>Creator only: remove a judge. Their unfinished matches go back to the creator.</summary>
        [HttpDelete("api/competitions/{id:int}/judges/{userId:int}")]
        public async Task<IActionResult> RemoveJudge(int id, int userId, CancellationToken ct)
        {
            if (ActorId is not int actor) return NoUser();
            var result = await _service.RemoveJudgeAsync(id, actor, userId, ct);
            return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
        }

        /// <summary>Organizer or panel judge: every match with its players' presence (room open) and readiness.</summary>
        [HttpGet("api/organizer/competitions/{id:int}/sessions")]
        public async Task<IActionResult> GetSessions(int id, CancellationToken ct)
        {
            if (ActorId is not int actor) return NoUser();
            var result = await _service.GetSessionsAsync(id, actor, ct);
            return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
        }

        /// <summary>The competition match of a debate room (data null for other rooms): my side, readiness, staff flag.</summary>
        [HttpGet("api/debate/{sessionId:int}/competition-match")]
        public async Task<IActionResult> GetMatchForSession(int sessionId, CancellationToken ct)
        {
            if (ActorId is not int actor) return NoUser();
            return Ok(await _service.GetMatchForSessionAsync(sessionId, actor, ct));
        }

        /// <summary>Creator only: set (or clear with null) the planned time of a match; its players are notified.</summary>
        [HttpPut("api/competitions/{id:int}/matches/{matchId:int}/schedule")]
        public async Task<IActionResult> ScheduleMatch(int id, int matchId, [FromBody] SystemService.BLL.DTOs.Competition.Tournament.ScheduleMatchRequest request, CancellationToken ct)
        {
            if (ActorId is not int actor) return NoUser();
            var result = await _service.ScheduleMatchAsync(id, matchId, actor, request?.ScheduledAt, ct);
            return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
        }

        /// <summary>
        /// Creator and judges: the teams of a TEAM competition with captain, teammate (name, userCode), pending invitation
        /// and status. Optional ?status=Pending|Active|Forming|Rejected|Withdrawn|Removed. Approve / reject a submitted team with
        /// PUT api/competitions/{id}/teams/{teamId}/approve|reject.
        /// </summary>
        [HttpGet("api/organizer/competitions/{id:int}/teams")]
        public async Task<IActionResult> GetTeams(int id, [FromQuery] string? status, CancellationToken ct)
        {
            if (ActorId is not int actor) return NoUser();
            var result = await _service.GetTeamsAsync(id, actor, status, ct);
            return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
        }

        /// <summary>Creator only: remove a team from the competition (before the bracket and the start).</summary>
        [HttpPut("api/competitions/{id:int}/teams/{teamId:int}/remove")]
        public async Task<IActionResult> RemoveTeam(int id, int teamId, CancellationToken ct)
        {
            if (ActorId is not int actor) return NoUser();
            var result = await _service.RemoveTeamAsync(id, teamId, actor, ct);
            return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
        }

        /// <summary>Creator only: add a participant to an INDIVIDUAL competition, approved at once
        /// ({ userId } or { email }, optional note). Allowed before the bracket exists.</summary>
        [HttpPost("api/competitions/{id:int}/participants")]
        public async Task<IActionResult> AddParticipant(int id, [FromBody] AddCompetitionParticipantRequest request, CancellationToken ct)
        {
            if (ActorId is not int actor) return NoUser();
            var result = await _service.AddParticipantAsync(id, actor, request, ct);
            return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
        }
    }
}
