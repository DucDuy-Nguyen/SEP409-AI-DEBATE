using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore.Storage;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;

namespace SystemService.DAL.Repositories.Debate.Interfaces
{
    public interface IDebateRepository
    {
        Task<DebateSession> AddSessionAsync(DebateSession session, CancellationToken cancellationToken = default);
        Task<DebateSession?> GetSessionByIdAsync(int debateSessionId, CancellationToken cancellationToken = default);
        Task<DebateSession?> GetSessionByRoomCodeAsync(string roomCode, CancellationToken cancellationToken = default);
        Task<bool> RoomCodeExistsAsync(string roomCode, CancellationToken cancellationToken = default);
        Task<DebateSession?> GetSessionWithDetailsAsync(int debateSessionId, CancellationToken cancellationToken = default);
        Task<List<DebateSession>> GetUserSessionsAsync(int userId, CancellationToken cancellationToken = default);
        Task<List<DebateSession>> GetWaitingP2pSessionsAsync(CancellationToken cancellationToken = default);
        Task<List<int>> GetExpiredAbandonmentSessionIdsAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(new List<int>());
        Task UpdateSessionAsync(DebateSession session, CancellationToken cancellationToken = default);
        Task LockSessionForUpdateAsync(int debateSessionId, CancellationToken cancellationToken = default);
        Task AddParticipantAsync(DebateParticipant participant, CancellationToken cancellationToken = default);
        Task UpdateParticipantAsync(DebateParticipant participant, CancellationToken cancellationToken = default);
        Task RemoveParticipantAsync(DebateParticipant participant, CancellationToken cancellationToken = default);
        Task ResetRoundsForWaitingLobbyAsync(int debateSessionId, CancellationToken cancellationToken = default);
        Task<DebateParticipant?> GetParticipantByUserAsync(int debateSessionId, int userId, CancellationToken cancellationToken = default);
        Task<DebateParticipant?> GetParticipantBySideAsync(int debateSessionId, DebateSide side, CancellationToken cancellationToken = default);
        Task AddArgumentAsync(Argument argument, CancellationToken cancellationToken = default);
        Task AddRoundAsync(DebateRound round, CancellationToken cancellationToken = default);
        Task UpdateRoundAsync(DebateRound round, CancellationToken cancellationToken = default);
        Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);
        Task<IDbContextTransaction> BeginTransactionAsync(IsolationLevel isolationLevel, CancellationToken cancellationToken = default);
        void ClearChangeTracker();
        Task<Topic?> GetTopicByIdAsync(int topicId, CancellationToken cancellationToken = default);
        Task<Topic> GetOrCreateTopicAsync(string title, string? description, string category, string difficulty, int createdBy, CancellationToken cancellationToken = default);
        Task<DebateFormat?> GetFormatByIdAsync(int formatId, CancellationToken cancellationToken = default);
        Task<DebateFormat?> GetFormatByNameAsync(string formatName, CancellationToken cancellationToken = default);
        Task<DebateFormat> GetOrCreateFormatAsync(string formatName, int maxParticipants, int totalRounds = 3, int roundDurationSeconds = 180, CancellationToken cancellationToken = default);
        Task<int> GetTotalDebateSessionsCountAsync(CancellationToken cancellationToken = default);

        bool IsSessionInCompetition(int debateSessionId);
        Task<bool> IsSessionInCompetitionAsync(int debateSessionId, CancellationToken cancellationToken = default);
        Task<CompetitionMatch?> GetLinkedCompetitionMatchAsync(int debateSessionId, CancellationToken cancellationToken = default);
        Task UpdateLinkedMatchStatusOnSessionCompleteAsync(int debateSessionId, DateTime completedAt, CancellationToken cancellationToken = default);
        Task ResetLinkedMatchOnSessionCancelAsync(int debateSessionId, DateTime cancelledAt, CancellationToken cancellationToken = default);
        // firstRoundStartTime: Round 1 starts after the preparation (later than startTime).
        /// <param name="judgeUserId">Competition match: becomes its judge when it has none yet.</param>
        /// <param name="roundDurationSeconds">Stored as the session's round length when given.</param>
        /// <param name="turnPrepSeconds">Stored as the session's preparation before each speaker turn when given.</param>
        Task<bool> ClaimAndStartSessionAsync(int debateSessionId, DateTime startTime, DateTime firstRoundStartTime, int? linkedMatchId = null, CancellationToken cancellationToken = default, int? judgeUserId = null, int? roundDurationSeconds = null, int? turnPrepSeconds = null);

        /// <summary>
        /// Competition match room: its ids, and whether the topic is hidden from this user (the debate has not started,
        /// i.e. the topic is not revealed yet, and the user is not the organizer, a judge of the competition or an admin).
        /// Null for a practice room.
        /// </summary>
        /// <summary>Of these waiting rooms, the competition matches whose topic is hidden from this user (same rule, in one go).</summary>
        Task<HashSet<int>> GetHiddenTopicSessionIdsAsync(IReadOnlyCollection<int> waitingSessionIds, int userId, CancellationToken cancellationToken = default);
        /// <summary>Returns the subset of sessionIds that belong to a CompetitionMatch.</summary>
        Task<HashSet<int>> GetCompetitionSessionIdsAsync(IReadOnlyCollection<int> sessionIds, CancellationToken cancellationToken = default)
            => Task.FromResult(new HashSet<int>());

        Task<(int CompetitionId, int CompetitionMatchId, bool TopicHidden)?> GetCompetitionTopicViewAsync(int debateSessionId, int userId, CancellationToken cancellationToken = default);
        /// <summary>The user is on the judge panel of the competition.</summary>
        Task<bool> IsCompetitionJudgeAsync(int competitionId, int userId, CancellationToken cancellationToken = default);
        /// <summary>
        /// A competition match room may be watched by its players, the organizer and the judges; others only when the
        /// competition allows spectators (and is public, or they take part in it). Rooms outside competitions: true.
        /// </summary>
        /// <summary>Status of a debate session, null when it does not exist (light query for the hub).</summary>
        Task<SessionStatus?> GetSessionStatusAsync(int debateSessionId, CancellationToken cancellationToken = default);
        /// <summary>The match of this debate when it is over (Evaluating or Completed) and userId plays in it (not as staff); otherwise null.</summary>
        Task<CompetitionMatch?> GetEndedMatchForPlayerAsync(int debateSessionId, int userId, CancellationToken cancellationToken = default);
        Task<bool> CanWatchSessionAsync(int debateSessionId, int userId, CancellationToken cancellationToken = default);
        /// <summary>Human debaters of the session (users who speak in it).</summary>
        Task<List<int>> GetDebaterUserIdsAsync(int debateSessionId, CancellationToken cancellationToken = default);
        /// <summary>The competition match of a room, with who follows it (players, organizer, judges); null outside competitions.</summary>
        Task<CompetitionMatchAudience?> GetCompetitionMatchAudienceAsync(int debateSessionId, CancellationToken cancellationToken = default);
        /// <summary>Every player of both sides (players, or team captains and members) has checked in.</summary>
        Task<bool> AreMatchPlayersCheckedInAsync(int competitionMatchId, CancellationToken cancellationToken = default);

        Task AddAIJudgementAsync(AIJudgement judgement, CancellationToken cancellationToken = default);
        Task<AIJudgement?> GetLatestAIJudgementAsync(int debateSessionId, CancellationToken cancellationToken = default);

        Task<List<DebateCriteria>> GetActiveCriteriaAsync(CancellationToken cancellationToken = default);
        Task AddJudgeScoresAsync(IEnumerable<JudgeScore> scores, CancellationToken cancellationToken = default);
        Task DeleteAiJudgeScoresAsync(int matchId, CancellationToken cancellationToken = default);
        Task DeleteAIJudgementsBySessionIdAsync(int sessionId, CancellationToken cancellationToken = default);
        Task UpdateMatchEvaluationStartedAsync(int matchId, DateTime startedAt, CancellationToken cancellationToken = default);
        Task UpdateMatchEvaluationStatusAsync(int matchId, string status, string? error = null, CancellationToken cancellationToken = default);
    }
}
