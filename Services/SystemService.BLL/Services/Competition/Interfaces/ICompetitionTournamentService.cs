using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Tournament;

namespace SystemService.BLL.Services.Competition.Interfaces;

public interface ICompetitionTournamentService
{
    Task<ApiResponse<BracketResponse>> GenerateBracketAsync(int competitionId, int actorId, CancellationToken ct = default, IReadOnlyList<BracketSeatInput?>? seats = null);
    Task<ApiResponse<object>> DeleteBracketAsync(int competitionId, int actorId, CancellationToken ct = default);
    Task<ApiResponse<MatchCheckInResponse>> CheckInAsync(int competitionId, int matchId, int userId, CancellationToken ct = default);
    Task<ApiResponse<object>> ForfeitMatchAsync(int competitionId, int matchId, int? actorId, string forfeitSide, string? reason, CancellationToken ct = default);
    Task<ApiResponse<object>> ForfeitLeavingPlayerAsync(int debateSessionId, int userId, CancellationToken ct = default);
    Task<int> ProcessNoShowsAsync(System.DateTime now, CancellationToken ct = default);
    Task<MatchCheckInResponse?> GetCheckInAsync(int competitionId, int matchId, CancellationToken ct = default);
    Task<ApiResponse<BracketResponse>> GetBracketAsync(int competitionId, CancellationToken ct = default, int? actorId = null, bool preview = false);
    Task<ApiResponse<MatchDetailResponse>> GetMatchDetailAsync(int competitionId, int matchId, int? actorId, CancellationToken ct = default);
    /// <summary>Owner or panel judge: preparation / turn time of one match (null = competition default), until the topic is revealed.</summary>
    Task<ApiResponse<MatchTimingResponse>> SetMatchTimingAsync(int competitionId, int matchId, int actorId, int? prepSeconds, int? turnSeconds,
        int? turnPrepSeconds = null, CancellationToken ct = default);
    Task<ApiResponse<object>> AssignJudgeAsync(int competitionId, int matchId, int actorId, int judgeUserId, CancellationToken ct = default);
    Task<ApiResponse<MatchResultResponse>> GetMatchResultAsync(int competitionId, int matchId, int? actorId, CancellationToken ct = default);
    Task<ApiResponse<MatchReviewResponse>> GetReviewAsync(int competitionId, int matchId, int actorId, CancellationToken ct = default);
    Task<ApiResponse<object>> FinalizeMatchAsync(int competitionId, int matchId, int actorId, FinalizeMatchRequest request, CancellationToken ct = default);
}
