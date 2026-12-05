using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Tournament;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.Controllers.Competition;

[ApiController]
[Route("api/competitions/{competitionId:int}")]
public sealed class CompetitionTournamentController : ControllerBase
{
    private readonly ICompetitionTournamentService _service;
    public CompetitionTournamentController(ICompetitionTournamentService service) => _service = service;

    private int? ActorId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    /// <summary>GET bracket?preview=true: before the draw, the tree sized for the approved entrants (IsPreview).</summary>
    [HttpGet("bracket")]
    public async Task<IActionResult> GetBracket(int competitionId, [FromQuery] bool preview, CancellationToken ct)
    {
        var result = await _service.GetBracketAsync(competitionId, ct, ActorId, preview);
        return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
    }

    [HttpGet("matches/{matchId:int}")]
    public async Task<IActionResult> GetMatchDetail(int competitionId, int matchId, CancellationToken ct)
    {
        var result = await _service.GetMatchDetailAsync(competitionId, matchId, ActorId, ct);
        return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
    }

    /// <summary>
    /// The official result of a decided match (Status Completed): winner, total per side, score of each criterion in each
    /// round with feedback, and the AI analysis. 409 until the result is published. Same audience as the bracket,
    /// plus the match's players, the judges and the organiser.
    /// </summary>
    [HttpGet("matches/{matchId:int}/result")]
    public async Task<IActionResult> GetMatchResult(int competitionId, int matchId, CancellationToken ct)
    {
        var result = await _service.GetMatchResultAsync(competitionId, matchId, ActorId, ct);
        return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
    }

    /// <summary>Creates the bracket: random draw without a body, or the owner's placement with { seats: [...] }.</summary>
    [Authorize]
    [HttpPost("bracket")]
    public async Task<IActionResult> GenerateBracket(int competitionId,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] GenerateBracketRequest? request,
        CancellationToken ct)
    {
        if (ActorId is not int actor) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
        var result = await _service.GenerateBracketAsync(competitionId, actor, ct, request?.Seats);
        return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
    }

    /// <summary>Owner only, before the start and before any debate: removes the bracket so it can be placed again.</summary>
    [Authorize]
    [HttpDelete("bracket")]
    public async Task<IActionResult> DeleteBracket(int competitionId, CancellationToken ct)
    {
        if (ActorId is not int actor) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
        var result = await _service.DeleteBracketAsync(competitionId, actor, ct);
        return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
    }

    [Authorize]
    [HttpPut("matches/{matchId:int}/judge")]
    public async Task<IActionResult> AssignJudge(int competitionId, int matchId, [FromBody] AssignJudgeRequest? request, CancellationToken ct)
    {
        if (ActorId is not int actor) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
        // null or <= 0 hands the match back to the competition creator (actor)
        var targetJudgeId = request?.JudgeUserId is > 0 ? request.JudgeUserId.Value : actor;
        var result = await _service.AssignJudgeAsync(competitionId, matchId, actor, targetJudgeId, ct);
        return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
    }

    /// <summary>
    /// Organizer or panel judge: preparation time (topic reveal to round 1) and speaker-turn time of this match, in
    /// seconds, and the preparation before each speaker turn (between and within rounds). Body { prepSeconds, turnSeconds,
    /// turnPrepSeconds }: null = the competition's default. 409 once the topic is revealed.
    /// </summary>
    [Authorize]
    [HttpPut("matches/{matchId:int}/timing")]
    public async Task<IActionResult> SetMatchTiming(int competitionId, int matchId, [FromBody] SetMatchTimingRequest request, CancellationToken ct)
    {
        if (ActorId is not int actor) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
        var result = await _service.SetMatchTimingAsync(competitionId, matchId, actor, request?.PrepSeconds, request?.TurnSeconds,
            request?.TurnPrepSeconds, ct);
        return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
    }

    /// <summary>
    /// A player of the match presses "Ready" (check-in, one-way). When every player of both sides is ready and the
    /// debate is prepared, the topic is revealed and the preparation time starts ("MatchTopicRevealed").
    /// </summary>
    [Authorize]
    [HttpPost("matches/{matchId:int}/check-in")]
    public async Task<IActionResult> CheckIn(int competitionId, int matchId, CancellationToken ct)
    {
        if (ActorId is not int actor) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
        var result = await _service.CheckInAsync(competitionId, matchId, actor, ct);
        return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
    }

    /// <summary>Organizer or panel judge: a side forfeits (absent, withdrew...); the other side wins.</summary>
    [Authorize]
    [HttpPost("matches/{matchId:int}/forfeit")]
    public async Task<IActionResult> Forfeit(int competitionId, int matchId, [FromBody] ForfeitMatchRequest request, CancellationToken ct)
    {
        if (ActorId is not int actor) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
        var result = await _service.ForfeitMatchAsync(competitionId, matchId, actor, request?.ForfeitSide ?? "", request?.Reason, ct);
        return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
    }

    [Authorize]
    [HttpGet("matches/{matchId:int}/review")]
    public async Task<IActionResult> GetReview(int competitionId, int matchId, CancellationToken ct)
    {
        if (ActorId is not int actor) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
        var result = await _service.GetReviewAsync(competitionId, matchId, actor, ct);
        return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
    }

    [Authorize]
    [HttpPost("matches/{matchId:int}/finalize")]
    public async Task<IActionResult> Finalize(int competitionId, int matchId, [FromBody] FinalizeMatchRequest request, CancellationToken ct)
    {
        if (ActorId is not int actor) return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));
        var result = await _service.FinalizeMatchAsync(competitionId, matchId, actor, request, ct);
        return result.Success ? Ok(result) : CompetitionHttpErrors.Map(this, result);
    }
}
