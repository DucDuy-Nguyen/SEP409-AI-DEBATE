using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Judge;
using SystemService.BLL.DTOs.Competition.Organizer;
using SystemService.BLL.DTOs.Competition.Registration;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    /// <summary>Organiser workspace: the competitions and matches a user runs or judges, the judge panel, and participants added by hand.</summary>
    public interface ICompetitionOrganizerService
    {
        Task<ApiResponse<List<ManagedCompetitionDto>>> GetManagedCompetitionsAsync(int actorId, CancellationToken ct = default);
        Task<ApiResponse<List<OrganizerMatchDto>>> GetMatchesToJudgeAsync(int actorId, OrganizerMatchesQuery query, CancellationToken ct = default);
        Task<ApiResponse<List<CompetitionCandidateDto>>> SearchCandidatesAsync(int competitionId, int actorId, string? purpose, string? keyword, int limit, CancellationToken ct = default);
        Task<ApiResponse<CompetitionJudgeResponse>> AddJudgeAsync(int competitionId, int actorId, CompetitionUserRefRequest request, CancellationToken ct = default);
        Task<ApiResponse<object>> RemoveJudgeAsync(int competitionId, int actorId, int judgeUserId, CancellationToken ct = default);
        Task<ApiResponse<OrganizerMatchDto>> ScheduleMatchAsync(int competitionId, int matchId, int actorId, System.DateTime? scheduledAt, CancellationToken ct = default);
        Task<ApiResponse<CompetitionSessionsDto>> GetSessionsAsync(int competitionId, int actorId, CancellationToken ct = default);
        Task<ApiResponse<SessionCompetitionMatchDto?>> GetMatchForSessionAsync(int debateSessionId, int userId, CancellationToken ct = default);
        /// <summary>Sends "CompetitionMatchPresence" for a competition room (no-op for other rooms).</summary>
        Task NotifyRoomPresenceAsync(int debateSessionId, CancellationToken ct = default);
        Task<ApiResponse<OrganizerTeamsDto>> GetTeamsAsync(int competitionId, int actorId, string? status, CancellationToken ct = default);
        Task<ApiResponse<object>> RemoveTeamAsync(int competitionId, int teamId, int actorId, CancellationToken ct = default);
        Task<ApiResponse<CompetitionRegistrationResponse>> AddParticipantAsync(int competitionId, int actorId, AddCompetitionParticipantRequest request, CancellationToken ct = default);
    }
}
