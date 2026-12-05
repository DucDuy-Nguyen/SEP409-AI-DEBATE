using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Repositories.Debate.Interfaces;

namespace SystemService.DAL.Repositories.Debate.Implementations
{
    public class DebateRepository : IDebateRepository
    {
        private readonly SystemDbContext _context;

        public DebateRepository(SystemDbContext context)
        {
            _context = context;
        }

        public async Task<DebateSession> AddSessionAsync(DebateSession session, CancellationToken cancellationToken = default)
        {
            await _context.DebateSessions.AddAsync(session, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return session;
        }

        public async Task<DebateSession?> GetSessionByIdAsync(int debateSessionId, CancellationToken cancellationToken = default)
        {
            return await _context.DebateSessions
                .FirstOrDefaultAsync(s => s.DebateSessionId == debateSessionId, cancellationToken);
        }

        public async Task<DebateSession?> GetSessionByRoomCodeAsync(string roomCode, CancellationToken cancellationToken = default)
        {
            var normalized = roomCode.Trim().ToUpperInvariant();
            return await _context.DebateSessions
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.RoomCode == normalized, cancellationToken);
        }

        public async Task<bool> RoomCodeExistsAsync(string roomCode, CancellationToken cancellationToken = default)
        {
            var normalized = roomCode.Trim().ToUpperInvariant();
            return await _context.DebateSessions
                .AsNoTracking()
                .AnyAsync(s => s.RoomCode == normalized, cancellationToken);
        }

        public async Task<DebateSession?> GetSessionWithDetailsAsync(int debateSessionId, CancellationToken cancellationToken = default)
        {
            return await _context.DebateSessions
                .AsSplitQuery()
                .Include(s => s.Topic)
                .Include(s => s.Format)
                .Include(s => s.CreatedByUser)
                .Include(s => s.Participants)
                    .ThenInclude(p => p.User)
                .Include(s => s.DebateRounds.OrderBy(r => r.RoundNumber))
                    .ThenInclude(r => r.Arguments)
                        .ThenInclude(a => a.Participant)
                            .ThenInclude(p => p.User)
                .Include(s => s.AIJudgements)
                .FirstOrDefaultAsync(s => s.DebateSessionId == debateSessionId, cancellationToken);
        }

        public async Task<List<DebateSession>> GetUserSessionsAsync(int userId, CancellationToken cancellationToken = default)
        {
            return await _context.DebateSessions
                .AsSplitQuery()
                .Include(s => s.Topic)
                .Include(s => s.Format)
                .Include(s => s.Participants)
                    .ThenInclude(p => p.User)
                .Include(s => s.DebateRounds)
                    .ThenInclude(r => r.Arguments)
                .Include(s => s.AIJudgements)
                .Where(s => s.CreatedBy == userId || s.Participants.Any(p => p.UserId == userId))
                .OrderByDescending(s => s.CreatedAt)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<DebateSession>> GetWaitingP2pSessionsAsync(CancellationToken cancellationToken = default)
        {
            return await _context.DebateSessions
                .AsSplitQuery()
                .Include(s => s.Topic)
                .Include(s => s.Format)
                .Include(s => s.CreatedByUser)
                .Include(s => s.Participants)
                    .ThenInclude(p => p.User)
                .Where(s => s.Status == SessionStatus.Waiting)
                .OrderByDescending(s => s.CreatedAt)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<int>> GetExpiredAbandonmentSessionIdsAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
        {
            return await _context.DebateSessions
                .AsNoTracking()
                .Where(s => s.Status == SessionStatus.InProgress
                    && s.AbandonmentType != AbandonmentConditionType.None
                    && s.AbandonmentDeadlineUtc.HasValue
                    && s.AbandonmentDeadlineUtc.Value <= nowUtc)
                .Select(s => s.DebateSessionId)
                .ToListAsync(cancellationToken);
        }

        public async Task UpdateSessionAsync(DebateSession session, CancellationToken cancellationToken = default)
        {
            _context.DebateSessions.Update(session);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task LockSessionForUpdateAsync(int debateSessionId, CancellationToken cancellationToken = default)
        {
            // Must run inside a transaction: the row update holds an exclusive lock on the session until commit,
            // so concurrent argument submissions for the same session run one after another and see each other's rows.
            // Non-relational providers (EF InMemory in tests) have no row locks.
            if (!_context.Database.IsRelational())
            {
                return;
            }

            await _context.DebateSessions
                .Where(s => s.DebateSessionId == debateSessionId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedAt, System.DateTime.UtcNow), cancellationToken);
        }

        public async Task AddParticipantAsync(DebateParticipant participant, CancellationToken cancellationToken = default)
        {
            await _context.DebateParticipants.AddAsync(participant, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task UpdateParticipantAsync(DebateParticipant participant, CancellationToken cancellationToken = default)
        {
            _context.DebateParticipants.Update(participant);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task RemoveParticipantAsync(DebateParticipant participant, CancellationToken cancellationToken = default)
        {
            _context.DebateParticipants.Remove(participant);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task ResetRoundsForWaitingLobbyAsync(int debateSessionId, CancellationToken cancellationToken = default)
        {
            var rounds = await _context.DebateRounds
                .Include(r => r.Arguments)
                .Where(r => r.DebateSessionId == debateSessionId)
                .ToListAsync(cancellationToken);

            foreach (var round in rounds)
            {
                if (round.Arguments != null && round.Arguments.Count > 0)
                {
                    _context.Arguments.RemoveRange(round.Arguments);
                }
                round.StartTime = null;
                round.EndTime = null;
            }

            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task<DebateParticipant?> GetParticipantByUserAsync(int debateSessionId, int userId, CancellationToken cancellationToken = default)
        {
            return await _context.DebateParticipants
                .FirstOrDefaultAsync(p => p.DebateSessionId == debateSessionId && p.UserId == userId, cancellationToken);
        }

        public async Task<DebateParticipant?> GetParticipantBySideAsync(int debateSessionId, DebateSide side, CancellationToken cancellationToken = default)
        {
            return await _context.DebateParticipants
                .FirstOrDefaultAsync(p => p.DebateSessionId == debateSessionId && p.Side == side, cancellationToken);
        }

        public async Task AddArgumentAsync(Argument argument, CancellationToken cancellationToken = default)
        {
            await _context.Arguments.AddAsync(argument, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task AddRoundAsync(DebateRound round, CancellationToken cancellationToken = default)
        {
            await _context.DebateRounds.AddAsync(round, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task UpdateRoundAsync(DebateRound round, CancellationToken cancellationToken = default)
        {
            _context.DebateRounds.Update(round);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
        {
            return await _context.Database.BeginTransactionAsync(cancellationToken);
        }

        public async Task<Topic?> GetTopicByIdAsync(int topicId, CancellationToken cancellationToken = default)
        {
            // Practice, challenges and rooms pick from the catalogue only, never a competition's private topic
            return await _context.Topics.FirstOrDefaultAsync(t => t.TopicId == topicId && t.CompetitionId == null, cancellationToken);
        }

        /// <summary>
        /// A topic found by its text, or created in <paramref name="category"/> (a category code). A found topic still
        /// in the old catch-all "General" / "Chung" category takes the given one.
        /// </summary>
        public async Task<Topic> GetOrCreateTopicAsync(string title, string? description, string category, string difficulty, int createdBy, CancellationToken cancellationToken = default)
        {
            var existing = await _context.Topics.FirstOrDefaultAsync(
                t => t.CompetitionId == null && t.Title.ToLower() == title.ToLower() && (description == null || t.Description == description), cancellationToken);
            if (existing != null)
            {
                if (string.IsNullOrWhiteSpace(existing.Category) || existing.Category.Trim().ToLower() == "general" || existing.Category.Trim().ToLower() == "chung")
                {
                    existing.Category = category;
                    existing.UpdatedAt = System.DateTime.UtcNow;
                    await _context.SaveChangesAsync(cancellationToken);
                }
                return existing;
            }

            var newTopic = new Topic
            {
                Title = title,
                Description = description,
                Category = category,
                Difficulty = string.IsNullOrWhiteSpace(difficulty) ? "Medium" : difficulty,
                CreatedBy = createdBy,
                // Learner-entered custom motions stay private (not published to the public Topic Bank unless an Admin activates them)
                IsActive = false,
                CreatedAt = System.DateTime.UtcNow
            };

            await _context.Topics.AddAsync(newTopic, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return newTopic;
        }

        public async Task<DebateFormat?> GetFormatByIdAsync(int formatId, CancellationToken cancellationToken = default)
        {
            return await _context.DebateFormats.FirstOrDefaultAsync(f => f.FormatId == formatId, cancellationToken);
        }

        public async Task<DebateFormat?> GetFormatByNameAsync(string formatName, CancellationToken cancellationToken = default)
        {
            return await _context.DebateFormats.FirstOrDefaultAsync(f => f.FormatName.ToLower() == formatName.ToLower(), cancellationToken);
        }

        public async Task<DebateFormat> GetOrCreateFormatAsync(string formatName, int maxParticipants, int totalRounds = 3, int roundDurationSeconds = 180, CancellationToken cancellationToken = default)
        {
            var format = await _context.DebateFormats.FirstOrDefaultAsync(f => f.FormatName.ToLower() == formatName.ToLower(), cancellationToken);
            if (format != null)
            {
                return format;
            }

            var newFormat = new DebateFormat
            {
                FormatName = formatName,
                MaxParticipants = maxParticipants,
                TotalRounds = totalRounds,
                RoundDurationSeconds = roundDurationSeconds,
                IsActive = true,
                CreatedAt = System.DateTime.UtcNow
            };

            await _context.DebateFormats.AddAsync(newFormat, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return newFormat;
        }

        public async Task<int> GetTotalDebateSessionsCountAsync(CancellationToken cancellationToken = default)
        {
            return await _context.DebateSessions.CountAsync(s => s.Status == SessionStatus.Completed, cancellationToken);
        }

        public async Task<IDbContextTransaction> BeginTransactionAsync(IsolationLevel isolationLevel, CancellationToken cancellationToken = default)
        {
            return await _context.Database.BeginTransactionAsync(isolationLevel, cancellationToken);
        }

        public void ClearChangeTracker()
        {
            _context.ChangeTracker.Clear();
        }

        public bool IsSessionInCompetition(int debateSessionId)
        {
            return _context.CompetitionMatches.Any(m => m.DebateSessionId == debateSessionId);
        }

        public async Task<bool> IsSessionInCompetitionAsync(int debateSessionId, CancellationToken cancellationToken = default)
        {
            return await _context.CompetitionMatches.AnyAsync(m => m.DebateSessionId == debateSessionId, cancellationToken);
        }

        public async Task<CompetitionMatch?> GetLinkedCompetitionMatchAsync(int debateSessionId, CancellationToken cancellationToken = default)
        {
            return await _context.CompetitionMatches
                .Include(m => m.Competition)
                .Include(m => m.Participants)
                .FirstOrDefaultAsync(m => m.DebateSessionId == debateSessionId, cancellationToken);
        }

        public async Task UpdateLinkedMatchStatusOnSessionCompleteAsync(int debateSessionId, DateTime completedAt, CancellationToken cancellationToken = default)
        {
            var linkedMatch = await _context.CompetitionMatches
                .FirstOrDefaultAsync(m => m.DebateSessionId == debateSessionId && m.Status == "Ongoing", cancellationToken);
            if (linkedMatch != null)
            {
                linkedMatch.Status = "Evaluating";
                linkedMatch.EvaluationStatus = "Pending";
                linkedMatch.UpdatedAt = completedAt;
                await _context.SaveChangesAsync(cancellationToken);
            }
        }

        public async Task ResetLinkedMatchOnSessionCancelAsync(int debateSessionId, DateTime cancelledAt, CancellationToken cancellationToken = default)
        {
            var linkedMatch = await _context.CompetitionMatches
                .FirstOrDefaultAsync(
                    m => m.DebateSessionId == debateSessionId && (m.Status == "Ready" || m.Status == "Ongoing"),
                    cancellationToken);
            if (linkedMatch != null)
            {
                linkedMatch.DebateSessionId = null;
                linkedMatch.Status = "Ready";
                linkedMatch.StartedAt = null;
                linkedMatch.EvaluationStatus = "Pending";
                linkedMatch.EvaluationError = null;
                linkedMatch.UpdatedAt = cancelledAt;
                await _context.SaveChangesAsync(cancellationToken);
            }
        }

        public async Task<HashSet<int>> GetCompetitionSessionIdsAsync(IReadOnlyCollection<int> sessionIds, CancellationToken cancellationToken = default)
        {
            if (sessionIds == null || sessionIds.Count == 0) return new HashSet<int>();
            var ids = await _context.CompetitionMatches.AsNoTracking()
                .Where(m => m.DebateSessionId != null && sessionIds.Contains(m.DebateSessionId.Value))
                .Select(m => m.DebateSessionId!.Value)
                .Distinct()
                .ToListAsync(cancellationToken);
            return ids.ToHashSet();
        }

        public async Task<HashSet<int>> GetHiddenTopicSessionIdsAsync(IReadOnlyCollection<int> waitingSessionIds, int userId, CancellationToken cancellationToken = default)
        {
            if (waitingSessionIds.Count == 0) return new HashSet<int>();
            var matches = await _context.CompetitionMatches.AsNoTracking()
                .Where(m => m.DebateSessionId != null && waitingSessionIds.Contains(m.DebateSessionId.Value)
                    && m.DebateSession!.Status == SessionStatus.Waiting)
                .Select(m => new { SessionId = m.DebateSessionId!.Value, m.CompetitionId, m.Competition.CreatedBy })
                .ToListAsync(cancellationToken);
            if (matches.Count == 0) return new HashSet<int>();
            if (await _context.UserRoles.AnyAsync(ur => ur.UserId == userId && ur.Role.RoleName == "Admin", cancellationToken))
                return new HashSet<int>();
            var competitionIds = matches.Select(m => m.CompetitionId).Distinct().ToList();
            var judging = (await _context.CompetitionJudges
                .Where(j => j.UserId == userId && competitionIds.Contains(j.CompetitionId))
                .Select(j => j.CompetitionId).ToListAsync(cancellationToken)).ToHashSet();
            return matches.Where(m => m.CreatedBy != userId && !judging.Contains(m.CompetitionId)).Select(m => m.SessionId).ToHashSet();
        }

        public async Task<(int CompetitionId, int CompetitionMatchId, bool TopicHidden)?> GetCompetitionTopicViewAsync(int debateSessionId, int userId, CancellationToken cancellationToken = default)
        {
            var match = await _context.CompetitionMatches.AsNoTracking()
                .Where(m => m.DebateSessionId == debateSessionId)
                .Select(m => new { m.CompetitionId, m.CompetitionMatchId, m.Competition.CreatedBy, Waiting = m.DebateSession!.Status == SessionStatus.Waiting })
                .FirstOrDefaultAsync(cancellationToken);
            if (match == null) return null;
            bool hidden = match.Waiting && match.CreatedBy != userId
                && !await _context.CompetitionJudges.AnyAsync(j => j.CompetitionId == match.CompetitionId && j.UserId == userId, cancellationToken)
                && !await _context.UserRoles.AnyAsync(ur => ur.UserId == userId && ur.Role.RoleName == "Admin", cancellationToken);
            return (match.CompetitionId, match.CompetitionMatchId, hidden);
        }

        public async Task<bool> ClaimAndStartSessionAsync(int debateSessionId, DateTime startTime, DateTime firstRoundStartTime, int? linkedMatchId = null, CancellationToken cancellationToken = default, int? judgeUserId = null, int? roundDurationSeconds = null, int? turnPrepSeconds = null)
        {
            if (!_context.Database.IsRelational())
            {
                var session = await _context.DebateSessions
                    .FirstOrDefaultAsync(s => s.DebateSessionId == debateSessionId && s.Status == SessionStatus.Waiting, cancellationToken);
                if (session == null)
                {
                    return false;
                }

                session.Status = SessionStatus.InProgress;
                session.StartTime = startTime;
                if (roundDurationSeconds.HasValue) session.RoundDurationSeconds = roundDurationSeconds;
                if (turnPrepSeconds.HasValue) session.TurnPrepSeconds = turnPrepSeconds;

                var firstRoundInMemory = await _context.DebateRounds
                    .FirstOrDefaultAsync(r => r.DebateSessionId == debateSessionId && r.RoundNumber == 1, cancellationToken);
                if (firstRoundInMemory != null)
                {
                    firstRoundInMemory.StartTime = firstRoundStartTime;
                }

                if (linkedMatchId.HasValue)
                {
                    var match = await _context.CompetitionMatches
                        .FirstOrDefaultAsync(m => m.CompetitionMatchId == linkedMatchId.Value && m.Status == "Ready", cancellationToken);
                    if (match == null)
                    {
                        return false;
                    }

                    match.Status = "Ongoing";
                    match.StartedAt = startTime;
                    match.UpdatedAt = startTime;
                    if (judgeUserId.HasValue && match.AssignedJudgeUserId == null) match.AssignedJudgeUserId = judgeUserId;
                }

                await _context.SaveChangesAsync(cancellationToken);
                _context.ChangeTracker.Clear();
                return true;
            }

            var claimed = await _context.DebateSessions
                .Where(s => s.DebateSessionId == debateSessionId && s.Status == SessionStatus.Waiting)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(s => s.Status, SessionStatus.InProgress)
                    .SetProperty(s => s.StartTime, startTime)
                    .SetProperty(s => s.RoundDurationSeconds, s => roundDurationSeconds ?? s.RoundDurationSeconds)
                    .SetProperty(s => s.TurnPrepSeconds, s => turnPrepSeconds ?? s.TurnPrepSeconds), cancellationToken);

            if (claimed != 1)
            {
                return false;
            }

            var firstRound = await _context.DebateRounds
                .FirstOrDefaultAsync(r => r.DebateSessionId == debateSessionId && r.RoundNumber == 1, cancellationToken);
            if (firstRound != null)
            {
                firstRound.StartTime = firstRoundStartTime;
            }

            if (linkedMatchId.HasValue)
            {
                var matchClaimed = await _context.CompetitionMatches
                    .Where(m => m.CompetitionMatchId == linkedMatchId.Value && m.Status == "Ready")
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(m => m.Status, "Ongoing")
                        .SetProperty(m => m.StartedAt, startTime)
                        .SetProperty(m => m.UpdatedAt, startTime), cancellationToken);

                if (matchClaimed != 1)
                {
                    return false;
                }

                if (judgeUserId.HasValue) // the match has no judge yet: whoever starts it judges it
                {
                    await _context.CompetitionMatches
                        .Where(m => m.CompetitionMatchId == linkedMatchId.Value && m.AssignedJudgeUserId == null)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(m => m.AssignedJudgeUserId, judgeUserId), cancellationToken);
                }
            }

            await _context.SaveChangesAsync(cancellationToken);
            _context.ChangeTracker.Clear();
            return true;
        }

        public Task<bool> IsCompetitionJudgeAsync(int competitionId, int userId, CancellationToken cancellationToken = default)
            => _context.CompetitionJudges.AnyAsync(j => j.CompetitionId == competitionId && j.UserId == userId, cancellationToken);

        public async Task<CompetitionMatchAudience?> GetCompetitionMatchAudienceAsync(int debateSessionId, CancellationToken cancellationToken = default)
        {
            var match = await _context.CompetitionMatches.AsNoTracking()
                .Where(m => m.DebateSessionId == debateSessionId)
                .Select(m => new { m.CompetitionId, m.CompetitionMatchId, m.Status, m.EvaluationStatus, m.WinnerUserId, m.WinnerTeamId, m.Competition.CreatedBy })
                .FirstOrDefaultAsync(cancellationToken);
            if (match == null) return null;
            var sides = await _context.MatchParticipants.Where(p => p.CompetitionMatchId == match.CompetitionMatchId)
                .Select(p => new { p.UserId, p.TeamId }).ToListAsync(cancellationToken);
            var teamIds = sides.Where(s => s.TeamId.HasValue).Select(s => s.TeamId!.Value).ToList();
            var captains = await _context.CompetitionTeams.Where(t => teamIds.Contains(t.TeamId)).Select(t => t.CaptainUserId).ToListAsync(cancellationToken);
            var members = await _context.CompetitionTeamMembers.Where(m => teamIds.Contains(m.TeamId)).Select(m => m.UserId).ToListAsync(cancellationToken);
            var judges = await _context.CompetitionJudges.Where(j => j.CompetitionId == match.CompetitionId).Select(j => j.UserId).ToListAsync(cancellationToken);
            var users = sides.Where(s => s.UserId.HasValue).Select(s => s.UserId!.Value)
                .Concat(captains).Concat(members).Concat(judges).Append(match.CreatedBy).Distinct().ToList();
            return new CompetitionMatchAudience(match.CompetitionId, match.CompetitionMatchId, match.Status, match.EvaluationStatus,
                match.WinnerUserId, match.WinnerTeamId, users);
        }

        public Task<List<int>> GetDebaterUserIdsAsync(int debateSessionId, CancellationToken cancellationToken = default)
            => _context.DebateParticipants.Where(p => p.DebateSessionId == debateSessionId && p.UserId != null)
                .Select(p => p.UserId!.Value).Distinct().ToListAsync(cancellationToken);

        public async Task<SessionStatus?> GetSessionStatusAsync(int debateSessionId, CancellationToken cancellationToken = default)
        {
            return await _context.DebateSessions.AsNoTracking()
                .Where(s => s.DebateSessionId == debateSessionId)
                .Select(s => (SessionStatus?)s.Status)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<CompetitionMatch?> GetEndedMatchForPlayerAsync(int debateSessionId, int userId, CancellationToken cancellationToken = default)
        {
            var match = await _context.CompetitionMatches.AsNoTracking()
                .Include(m => m.Competition)
                .FirstOrDefaultAsync(m => m.DebateSessionId == debateSessionId && (m.Status == "Evaluating" || m.Status == "Completed"), cancellationToken);
            if (match == null || userId <= 0) return null;
            if (match.Competition.CreatedBy == userId || match.AssignedJudgeUserId == userId) return null;
            if (await _context.CompetitionJudges.AnyAsync(j => j.CompetitionId == match.CompetitionId && j.UserId == userId, cancellationToken)) return null;
            return await _context.DebateParticipants.AnyAsync(p => p.DebateSessionId == debateSessionId && p.UserId == userId, cancellationToken)
                ? match : null;
        }

        public async Task<bool> CanWatchSessionAsync(int debateSessionId, int userId, CancellationToken cancellationToken = default)
        {
            var match = await _context.CompetitionMatches.AsNoTracking()
                .Where(m => m.DebateSessionId == debateSessionId)
                .Select(m => new { m.CompetitionId, m.AssignedJudgeUserId, m.Competition.CreatedBy, m.Competition.AllowSpectators, m.Competition.IsPublic })
                .FirstOrDefaultAsync(cancellationToken);
            if (userId <= 0) return false;
            if (match == null) return await CanWatchPracticeSessionAsync(debateSessionId, userId, cancellationToken);
            if (match.CreatedBy == userId || match.AssignedJudgeUserId == userId) return true;
            if (await _context.DebateParticipants.AnyAsync(p => p.DebateSessionId == debateSessionId && p.UserId == userId, cancellationToken)) return true;
            if (await _context.CompetitionJudges.AnyAsync(j => j.CompetitionId == match.CompetitionId && j.UserId == userId, cancellationToken)) return true;
            if (!match.AllowSpectators) return false;
            if (match.IsPublic) return true;
            return await _context.CompetitionRegistrations.AnyAsync(r => r.CompetitionId == match.CompetitionId && r.UserId == userId && r.Status == "Approved", cancellationToken)
                || await _context.CompetitionTeams.AnyAsync(t => t.CompetitionId == match.CompetitionId && t.Status == "Active"
                    && (t.CaptainUserId == userId || t.TeamMembers.Any(tm => tm.UserId == userId)), cancellationToken);
        }

        /// <summary>
        /// A practice room (not a competition match) belongs to its creator and its debaters (FBK-07).
        /// The only exception is a P2P room still waiting for players: it is listed publicly, so anyone signed in may open its lobby.
        /// Reports are stricter: see DebateService.CanSeeReportAsync.
        /// </summary>
        private async Task<bool> CanWatchPracticeSessionAsync(int debateSessionId, int userId, CancellationToken cancellationToken)
        {
            var session = await _context.DebateSessions.AsNoTracking()
                .Where(s => s.DebateSessionId == debateSessionId)
                .Select(s => new
                {
                    s.CreatedBy,
                    s.Status,
                    IsMember = s.Participants.Any(p => p.UserId == userId),
                    HasAi = s.Participants.Any(p => p.ParticipantType == ParticipantType.AI)
                })
                .FirstOrDefaultAsync(cancellationToken);
            if (session == null) return false;
            if (session.CreatedBy == userId || session.IsMember) return true;
            return session.Status == SessionStatus.Waiting && !session.HasAi;
        }

        public async Task<bool> AreMatchPlayersCheckedInAsync(int competitionMatchId, CancellationToken cancellationToken = default)
        {
            var sides = await _context.MatchParticipants.Where(p => p.CompetitionMatchId == competitionMatchId)
                .Select(p => new { p.UserId, p.TeamId }).ToListAsync(cancellationToken);
            if (sides.Count != 2) return false;
            var teamIds = sides.Where(s => s.TeamId.HasValue).Select(s => s.TeamId!.Value).ToList();
            var captains = await _context.CompetitionTeams.Where(t => teamIds.Contains(t.TeamId)).Select(t => t.CaptainUserId).ToListAsync(cancellationToken);
            var members = await _context.CompetitionTeamMembers.Where(m => teamIds.Contains(m.TeamId)).Select(m => m.UserId).ToListAsync(cancellationToken);
            var required = sides.Where(s => s.UserId.HasValue && !s.TeamId.HasValue).Select(s => s.UserId!.Value)
                .Concat(captains).Concat(members).Distinct().ToList();
            var checkedIn = await _context.CompetitionMatchCheckIns.Where(c => c.CompetitionMatchId == competitionMatchId)
                .Select(c => c.UserId).ToListAsync(cancellationToken);
            return required.Count > 0 && required.All(checkedIn.Contains);
        }

        public async Task AddAIJudgementAsync(AIJudgement judgement, CancellationToken cancellationToken = default)
        {
            await _context.AIJudgements.AddAsync(judgement, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task<AIJudgement?> GetLatestAIJudgementAsync(int debateSessionId, CancellationToken cancellationToken = default)
        {
            return await _context.AIJudgements
                .Include(j => j.WinnerParticipant)
                .Where(j => j.DebateSessionId == debateSessionId)
                .OrderByDescending(j => j.CreatedAt)
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<List<DebateCriteria>> GetActiveCriteriaAsync(CancellationToken cancellationToken = default)
        {
            return await _context.DebateCriteria
                .Where(c => c.IsActive)
                .OrderBy(c => c.CriteriaId)
                .ToListAsync(cancellationToken);
        }

        public async Task AddJudgeScoresAsync(IEnumerable<JudgeScore> scores, CancellationToken cancellationToken = default)
        {
            await _context.JudgeScores.AddRangeAsync(scores, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task DeleteAiJudgeScoresAsync(int matchId, CancellationToken cancellationToken = default)
        {
            var oldAiScores = await _context.JudgeScores
                .Where(s => s.CompetitionMatchId == matchId && s.ScoreSource == "AI")
                .ToListAsync(cancellationToken);
            if (oldAiScores.Count > 0)
            {
                _context.JudgeScores.RemoveRange(oldAiScores);
                await _context.SaveChangesAsync(cancellationToken);
            }
        }

        public async Task DeleteAIJudgementsBySessionIdAsync(int sessionId, CancellationToken cancellationToken = default)
        {
            var oldJudgements = await _context.AIJudgements
                .Where(j => j.DebateSessionId == sessionId)
                .ToListAsync(cancellationToken);
            if (oldJudgements.Count > 0)
            {
                _context.AIJudgements.RemoveRange(oldJudgements);
                await _context.SaveChangesAsync(cancellationToken);
            }
        }

        public async Task UpdateMatchEvaluationStartedAsync(int matchId, DateTime startedAt, CancellationToken cancellationToken = default)
        {
            var match = await _context.CompetitionMatches.FindAsync(new object[] { matchId }, cancellationToken);
            if (match != null)
            {
                match.EvaluationStatus = "Running";
                match.EvaluationStartedAt = startedAt;
                match.UpdatedAt = startedAt;
                await _context.SaveChangesAsync(cancellationToken);
            }
        }

        public async Task UpdateMatchEvaluationStatusAsync(int matchId, string status, string? error = null, CancellationToken cancellationToken = default)
        {
            var match = await _context.CompetitionMatches.FindAsync(new object[] { matchId }, cancellationToken);
            if (match != null)
            {
                match.EvaluationStatus = status;
                match.EvaluationError = error;
                match.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync(cancellationToken);
            }
        }
    }
}
