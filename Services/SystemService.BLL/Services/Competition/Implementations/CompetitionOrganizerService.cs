using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Identity;
using SystemService.BLL.DTOs.Competition.Judge;
using SystemService.BLL.DTOs.Competition.Organizer;
using SystemService.BLL.DTOs.Competition.Tournament;
using SystemService.BLL.DTOs.Competition.Registration;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate.Enums;
using System.Collections.Generic;
using SystemService.DAL.Entities.Identity;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.BLL.Services.Competition.Implementations
{
    public sealed class CompetitionOrganizerService : ICompetitionOrganizerService
    {
        private static readonly string[] OpenMatchStatuses = { "Scheduled", "Ready", "Ongoing", "Evaluating" };
        private static readonly string[] FinishedCompetitionStatuses = { "Completed", "Cancelled" };
        private static readonly string[] ParticipantAddStatuses = { "Draft", "OpenRegistration", "RegistrationClosed" };
        private const int NoteMaxLength = 500;
        private const int MaxCandidates = 50;

        private readonly SystemDbContext _db;
        private readonly ICompetitionRealtimeNotifier? _notifier;
        private readonly IDebateRoomPresence? _presence;
        private readonly INotificationService? _notifications;

        public CompetitionOrganizerService(SystemDbContext db, ICompetitionRealtimeNotifier? notifier = null, IDebateRoomPresence? presence = null,
            INotificationService? notifications = null)
        {
            _db = db;
            _notifications = notifications;
            _notifier = notifier;
            _presence = presence;
        }

        private IReadOnlyCollection<int> Online(int? sessionId)
            => sessionId.HasValue && _presence != null ? _presence.OnlineUserIds(sessionId.Value) : Array.Empty<int>();

        // ---------------------------------------------------------------- session manager

        public async Task<ApiResponse<CompetitionSessionsDto>> GetSessionsAsync(int competitionId, int actorId, CancellationToken ct = default)
        {
            var competition = await _db.Competitions.AsNoTracking().SingleOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return Fail<CompetitionSessionsDto>("Competition not found.", CompetitionErrorCodes.NotFound);
            bool isOwner = competition.CreatedBy == actorId;
            if (!isOwner && !await _db.CompetitionJudges.AnyAsync(j => j.CompetitionId == competitionId && j.UserId == actorId, ct))
                return Fail<CompetitionSessionsDto>("Only the organizer or a judge of the competition may manage its sessions.", CompetitionErrorCodes.Forbidden);

            // The owner watches every match; a judge only the matches assigned to them
            var matches = await _db.CompetitionMatches.AsNoTracking()
                .Where(m => m.CompetitionId == competitionId && m.Status != "Bye" && (isOwner || m.AssignedJudgeUserId == actorId))
                .Include(m => m.Round).Include(m => m.DebateSession).Include(m => m.AssignedJudgeUser)
                .Include(m => m.Participants).ThenInclude(p => p.Team)
                .OrderBy(m => m.Round.RoundNumber).ThenBy(m => m.ScheduledAt == null).ThenBy(m => m.ScheduledAt).ThenBy(m => m.BracketPosition)
                .ToListAsync(ct);
            var matchIds = matches.Select(m => m.CompetitionMatchId).ToList();
            var checkIns = await _db.CompetitionMatchCheckIns.AsNoTracking().Where(c => matchIds.Contains(c.CompetitionMatchId)).ToListAsync(ct);
            var teamIds = matches.SelectMany(m => m.Participants).Where(p => p.TeamId.HasValue).Select(p => p.TeamId!.Value).Distinct().ToList();
            var teamMembers = await _db.CompetitionTeamMembers.AsNoTracking().Where(m => teamIds.Contains(m.TeamId))
                .Select(m => new { m.TeamId, m.UserId }).ToListAsync(ct);
            var userIds = matches.SelectMany(m => m.Participants).Where(p => p.UserId.HasValue && !p.TeamId.HasValue).Select(p => p.UserId!.Value)
                .Concat(matches.SelectMany(m => m.Participants).Where(p => p.Team != null).Select(p => p.Team!.CaptainUserId))
                .Concat(teamMembers.Select(m => m.UserId)).Distinct().ToList();
            var users = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.UserId))
                .Select(u => new { u.UserId, u.UserCode, u.FullName, u.AvatarUrl }).ToDictionaryAsync(u => u.UserId, ct);

            var now = DateTime.UtcNow;
            var result = matches.Select(m =>
            {
                var online = Online(m.DebateSessionId);
                SessionSideDto? Side(string side)
                {
                    var p = m.Participants.FirstOrDefault(x => x.Side == side);
                    if (p == null) return null;
                    var ids = p.Team != null
                        ? new[] { p.Team.CaptainUserId }.Concat(teamMembers.Where(t => t.TeamId == p.TeamId).Select(t => t.UserId)).Distinct().ToList()
                        : p.UserId.HasValue ? new List<int> { p.UserId.Value } : new List<int>();
                    var players = ids.Select(id =>
                    {
                        var ready = checkIns.FirstOrDefault(c => c.CompetitionMatchId == m.CompetitionMatchId && c.UserId == id);
                        return new SessionPlayerDto
                        {
                            UserId = id,
                            UserCode = users.TryGetValue(id, out var c) ? c.UserCode : null,
                            FullName = users.TryGetValue(id, out var u) ? u.FullName : string.Empty,
                            AvatarUrl = users.TryGetValue(id, out var a) ? a.AvatarUrl : null,
                            Online = online.Contains(id),
                            Ready = ready != null,
                            ReadyAt = ready?.CheckedInAt,
                        };
                    }).ToList();
                    return new SessionSideDto
                    {
                        Side = side,
                        TeamId = p.TeamId,
                        DisplayName = p.Team?.TeamName ?? players.FirstOrDefault()?.FullName,
                        Players = players,
                        Ready = players.Count > 0 && players.All(x => x.Ready),
                        Online = players.Count > 0 && players.All(x => x.Online),
                        // The result only once the match is decided
                        IsWinner = m.Status == "Completed" && p.IsWinner,
                        FinalScore = m.Status == "Completed" ? p.FinalScore : null,
                    };
                }
                var pro = Side("PRO");
                var con = Side("CON");
                bool bothKnown = pro != null && con != null;
                bool bothReady = bothKnown && pro!.Ready && con!.Ready;
                bool live = competition.Status == "Ongoing";
                return new MatchSessionDto
                {
                    MatchId = m.CompetitionMatchId,
                    RoundNumber = m.Round.RoundNumber,
                    RoundName = m.Round.RoundName,
                    BracketPosition = m.BracketPosition,
                    Status = m.Status,
                    ScheduledAt = m.ScheduledAt,
                    CheckInOpensAt = m.ScheduledAt - CompetitionStaff.CheckInOpensBefore,
                    CheckInDeadline = m.ScheduledAt?.AddMinutes(competition.ForfeitAfterMinutes),
                    DebateSessionId = m.DebateSessionId,
                    DebateSessionStatus = m.DebateSession?.Status.ToString(),
                    AssignedJudgeUserId = m.AssignedJudgeUserId,
                    AssignedJudgeName = m.AssignedJudgeUser?.FullName,
                    AssignedJudgeUserCode = m.AssignedJudgeUser?.UserCode,
                    DecisionType = m.DecisionType,
                    Pro = pro,
                    Con = con,
                    BothReady = bothReady,
                    BothOnline = bothKnown && pro!.Online && con!.Online,
                    CanPrepare = live && m.Status == "Ready" && bothKnown && (m.DebateSession == null || m.DebateSession.Status == SessionStatus.Cancelled),
                    CanStart = live && m.Status == "Ready" && bothReady && m.DebateSession?.Status == SessionStatus.Waiting,
                    CanForfeit = live && m.Status is "Ready" or "Ongoing" && bothKnown,
                    CanWatch = m.DebateSessionId.HasValue && m.DebateSession?.Status is SessionStatus.Waiting or SessionStatus.InProgress or SessionStatus.Completed,
                };
            }).ToList();

            return ApiResponse<CompetitionSessionsDto>.SuccessResponse(new CompetitionSessionsDto
            {
                CompetitionId = competition.CompetitionId,
                Title = competition.Title,
                Status = competition.Status,
                ForfeitAfterMinutes = competition.ForfeitAfterMinutes,
                MyRole = isOwner ? "Owner" : "Judge",
                ServerTime = now,
                Matches = result,
            });
        }

        public async Task<ApiResponse<SessionCompetitionMatchDto?>> GetMatchForSessionAsync(int debateSessionId, int userId, CancellationToken ct = default)
        {
            var match = await _db.CompetitionMatches.AsNoTracking().Include(m => m.Competition).Include(m => m.Round)
                .SingleOrDefaultAsync(m => m.DebateSessionId == debateSessionId, ct);
            if (match == null) return ApiResponse<SessionCompetitionMatchDto?>.SuccessResponse(null, "Not a competition room.");

            var players = await CompetitionStaff.MatchUserIdsAsync(_db, match.CompetitionMatchId, ct);
            var mySide = await _db.MatchParticipants.AsNoTracking()
                .Where(p => p.CompetitionMatchId == match.CompetitionMatchId
                    && (p.UserId == userId || (p.TeamId != null && (p.Team!.CaptainUserId == userId || p.Team.TeamMembers.Any(tm => tm.UserId == userId)))))
                .Select(p => p.Side).FirstOrDefaultAsync(ct);
            bool isStaff = CompetitionStaff.CanRunMatch(match.Competition, match, userId);
            var checkIn = match.Status == "Ready" ? await new CompetitionTournamentService(_db).GetCheckInAsync(match.CompetitionId, match.CompetitionMatchId, ct) : null;
            bool myReady = await _db.CompetitionMatchCheckIns.AnyAsync(c => c.CompetitionMatchId == match.CompetitionMatchId && c.UserId == userId, ct);
            var now = DateTime.UtcNow;

            return ApiResponse<SessionCompetitionMatchDto?>.SuccessResponse(new SessionCompetitionMatchDto
            {
                CompetitionId = match.CompetitionId,
                CompetitionTitle = match.Competition.Title,
                MatchId = match.CompetitionMatchId,
                RoundName = match.Round.RoundName,
                Status = match.Status,
                ScheduledAt = match.ScheduledAt,
                MySide = players.Contains(userId) ? mySide : null,
                IsStaff = isStaff,
                CheckIn = checkIn,
                MyReady = myReady,
                CanReady = players.Contains(userId) && !myReady && checkIn != null && match.Competition.Status == "Ongoing"
                    && (checkIn.OpensAt == null || now >= checkIn.OpensAt) && (checkIn.Deadline == null || now <= checkIn.Deadline),
            });
        }

        public async Task NotifyRoomPresenceAsync(int debateSessionId, CancellationToken ct = default)
        {
            if (_notifier == null) return;
            var match = await _db.CompetitionMatches.AsNoTracking().Include(m => m.Competition)
                .Where(m => m.DebateSessionId == debateSessionId)
                .Select(m => new { m.CompetitionId, m.CompetitionMatchId, m.Competition.CreatedBy })
                .SingleOrDefaultAsync(ct);
            if (match == null) return;
            var players = await CompetitionStaff.MatchUserIdsAsync(_db, match.CompetitionMatchId, ct);
            var judges = await _db.CompetitionJudges.Where(j => j.CompetitionId == match.CompetitionId).Select(j => j.UserId).ToListAsync(ct);
            var online = Online(debateSessionId);
            await _notifier.NotifyMatchEventAsync("CompetitionMatchPresence", new
            {
                competitionId = match.CompetitionId,
                matchId = match.CompetitionMatchId,
                debateSessionId,
                onlineUserIds = online.Where(players.Contains).ToList(),
            }, players.Concat(judges).Append(match.CreatedBy).Distinct().ToList(), ct);
        }

        public async Task<ApiResponse<List<ManagedCompetitionDto>>> GetManagedCompetitionsAsync(int actorId, CancellationToken ct = default)
        {
            var rows = await _db.Competitions.AsNoTracking()
                .Where(c => c.CreatedBy == actorId || c.Judges.Any(j => j.UserId == actorId))
                .OrderByDescending(c => c.CreatedAt)
                .Select(c => new
                {
                    Dto = new ManagedCompetitionDto
                    {
                        CompetitionId = c.CompetitionId,
                        Title = c.Title,
                        CompetitionType = c.CompetitionType,
                        Status = c.Status,
                        ApprovalStatus = c.ApprovalStatus,
                        ExpectedReviewBy = c.ExpectedReviewBy,
                        MyRole = c.CreatedBy == actorId ? "Owner" : "Judge",
                        MaxParticipants = c.MaxParticipants,
                        RegistrationStart = c.RegistrationStart,
                        RegistrationEnd = c.RegistrationEnd,
                        StartDate = c.StartDate,
                        EndDate = c.EndDate,
                        StartedAt = c.StartedAt,
                        CompletedAt = c.CompletedAt,
                        CreatedAt = c.CreatedAt,
                        PendingRegistrations = c.CompetitionType == "TEAM"
                            ? c.Teams.Count(t => t.Status == "Pending")
                            : c.Registrations.Count(r => r.Status == "Pending"),
                        Participants = c.CompetitionType == "TEAM"
                            ? c.Teams.Count(t => t.Status == "Active")
                            : c.Registrations.Count(r => r.Status == "Approved"),
                        JudgeCount = c.Judges.Count(),
                        MatchesAwaitingReview = c.Matches.Count(m => m.Status == "Evaluating"
                            && (c.CreatedBy == actorId || m.AssignedJudgeUserId == actorId)),
                        ImageUpdatedAt = c.ImageUpdatedAt,
                    },
                    c.ImageKey,
                })
                .ToListAsync(ct);

            foreach (var r in rows)
            {
                r.Dto.ImageUrl = CompetitionImages.UrlOf(r.Dto.CompetitionId, r.ImageKey, r.Dto.ImageUpdatedAt);
            }

            return ApiResponse<List<ManagedCompetitionDto>>.SuccessResponse(rows.Select(r => r.Dto).ToList());
        }

        public async Task<ApiResponse<List<OrganizerMatchDto>>> GetMatchesToJudgeAsync(int actorId, OrganizerMatchesQuery query, CancellationToken ct = default)
        {
            query ??= new OrganizerMatchesQuery();
            var matches = _db.CompetitionMatches.AsNoTracking()
                .Where(m => m.Competition.CreatedBy == actorId || m.AssignedJudgeUserId == actorId);
            if (query.CompetitionId.HasValue)
                matches = matches.Where(m => m.CompetitionId == query.CompetitionId.Value);
            var status = query.Status?.Trim();
            matches = string.IsNullOrEmpty(status)
                ? matches.Where(m => OpenMatchStatuses.Contains(m.Status))
                : matches.Where(m => m.Status == status);

            var rows = await matches
                .Include(m => m.Competition)
                .Include(m => m.Round)
                .Include(m => m.AssignedJudgeUser)
                .Include(m => m.DebateSession)
                .Include(m => m.Participants).ThenInclude(p => p.User)
                .Include(m => m.Participants).ThenInclude(p => p.Team)
                .ToListAsync(ct);
            // Soonest first: live matches, then the ones about to start by scheduled time (unscheduled last),
            // then those waiting for a score, then the finished ones
            rows = rows.OrderBy(m => QueueRank(m.Status))
                .ThenBy(m => m.ScheduledAt == null).ThenBy(m => m.ScheduledAt)
                .ThenBy(m => m.CompetitionId).ThenBy(m => m.Round.RoundNumber).ThenBy(m => m.BracketPosition)
                .ToList();

            var tournament = new CompetitionTournamentService(_db);
            var checkIns = new Dictionary<int, MatchCheckInResponse?>();
            foreach (var m in rows.Where(m => m.Status == "Ready" && m.Participants.Count == 2))
                checkIns[m.CompetitionMatchId] = await tournament.GetCheckInAsync(m.CompetitionId, m.CompetitionMatchId, ct);

            bool isJudgeAccount = await CompetitionStaff.IsJudgeAccountAsync(_db, actorId, ct);
            var result = rows.Select(m =>
            {
                bool isOwner = m.Competition.CreatedBy == actorId;
                bool canJudge = isJudgeAccount && CompetitionStaff.CanJudgeMatch(m.Competition, m, actorId);
                var checkIn = checkIns.GetValueOrDefault(m.CompetitionMatchId);
                bool completed = m.Status == "Completed";
                return new OrganizerMatchDto
                {
                    MatchId = m.CompetitionMatchId,
                    CompetitionId = m.CompetitionId,
                    CompetitionTitle = m.Competition.Title,
                    RoundNumber = m.Round.RoundNumber,
                    RoundName = m.Round.RoundName,
                    BracketPosition = m.BracketPosition,
                    Status = m.Status,
                    EvaluationStatus = m.EvaluationStatus,
                    DebateSessionId = m.DebateSessionId,
                    ProName = SideName(m, "PRO"),
                    ConName = SideName(m, "CON"),
                    AssignedJudgeUserId = m.AssignedJudgeUserId,
                    AssignedJudgeName = m.AssignedJudgeUser?.FullName,
                    MyRole = isOwner ? "Owner" : "Judge",
                    CanFinalize = canJudge && m.Status == "Evaluating" && m.Competition.Status == "Ongoing" && m.DebateSessionId.HasValue,
                    CompletedAt = m.CompletedAt,
                    DecisionType = m.DecisionType,
                    WinnerSide = completed ? m.Participants.FirstOrDefault(p => p.IsWinner)?.Side : null,
                    ProScore = completed ? m.Participants.FirstOrDefault(p => p.Side == "PRO")?.FinalScore : null,
                    ConScore = completed ? m.Participants.FirstOrDefault(p => p.Side == "CON")?.FinalScore : null,
                    ScheduledAt = m.ScheduledAt,
                    DebateSessionStatus = m.DebateSession?.Status.ToString(),
                    CheckIn = checkIn,
                    // Owner or the match's judge (all rows are one of them); both sides must have checked in
                    CanStart = m.Status == "Ready" && m.Competition.Status == "Ongoing"
                        && m.DebateSession != null && m.DebateSession.Status == SessionStatus.Waiting
                        && checkIn is { ProReady: true, ConReady: true },
                    CanForfeit = m.Status is "Ready" or "Ongoing" && m.Competition.Status == "Ongoing" && m.Participants.Count == 2,
                    // Owner or a judge of the competition: may open the live room (DebateRepository.CanWatchSessionAsync)
                    CanWatch = m.DebateSessionId.HasValue && (m.Status is "Ready" or "Ongoing"),
                };
            }).ToList();

            return ApiResponse<List<OrganizerMatchDto>>.SuccessResponse(result);
        }

        private static int QueueRank(string status) => status switch
        {
            "Ongoing" => 0,
            "Ready" or "Scheduled" => 1,
            "Evaluating" => 2,
            _ => 3,
        };

        private static string? SideName(CompetitionMatch match, string side)
        {
            var participant = match.Participants.FirstOrDefault(p => p.Side == side);
            return participant?.Team?.TeamName ?? participant?.User?.FullName;
        }

        public async Task<ApiResponse<List<CompetitionCandidateDto>>> SearchCandidatesAsync(
            int competitionId, int actorId, string? purpose, string? keyword, int limit, CancellationToken ct = default)
        {
            var competition = await _db.Competitions.AsNoTracking().SingleOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return Fail<List<CompetitionCandidateDto>>("Competition not found.", CompetitionErrorCodes.NotFound);
            if (competition.CreatedBy != actorId)
                return Fail<List<CompetitionCandidateDto>>("Only the competition creator may look up judges or participants.", CompetitionErrorCodes.Forbidden);

            var mode = (purpose ?? "participant").Trim().ToLowerInvariant();
            if (mode != "judge" && mode != "participant")
                return Fail<List<CompetitionCandidateDto>>("purpose must be 'judge' or 'participant'.", CompetitionErrorCodes.BadRequest);

            var users = _db.Users.AsNoTracking()
                .Where(u => u.IsActive && u.UserId != competition.CreatedBy
                    && !_db.CompetitionJudges.Any(j => j.CompetitionId == competitionId && j.UserId == u.UserId));

            var term = keyword?.Trim();
            if (!string.IsNullOrEmpty(term))
                users = users.Where(u => u.FullName.Contains(term) || u.Email.Contains(term));

            if (mode == "judge")
            {
                // Judge accounts only (JudgeOnly), not admins and not those taking part
                users = users.Where(u =>
                    !u.UserRoles.Any(ur => ur.Role.RoleName == "Admin")
                    && u.OrganizerVerificationStatus == OrganizerVerificationStatuses.JudgeOnly
                    && !_db.CompetitionRegistrations.Any(r => r.CompetitionId == competitionId && r.UserId == u.UserId
                        && CompetitionStaff.ActiveRegistrationStatuses.Contains(r.Status))
                    && !_db.CompetitionTeams.Any(t => t.CompetitionId == competitionId
                        && CompetitionStaff.ActiveTeamStatuses.Contains(t.Status)
                        && (t.CaptainUserId == u.UserId || t.TeamMembers.Any(tm => tm.UserId == u.UserId))));
            }
            else
            {
                users = users.Where(u => !_db.CompetitionRegistrations.Any(r => r.CompetitionId == competitionId
                    && r.UserId == u.UserId && r.Status == "Approved"));
            }

            var take = Math.Clamp(limit <= 0 ? 20 : limit, 1, MaxCandidates);
            var result = await users
                .OrderBy(u => u.FullName).ThenBy(u => u.UserId)
                .Take(take)
                .Select(u => new CompetitionCandidateDto { UserId = u.UserId, FullName = u.FullName, Email = u.Email, AvatarUrl = u.AvatarUrl })
                .ToListAsync(ct);

            return ApiResponse<List<CompetitionCandidateDto>>.SuccessResponse(result);
        }

        public async Task<ApiResponse<CompetitionJudgeResponse>> AddJudgeAsync(int competitionId, int actorId, CompetitionUserRefRequest request, CancellationToken ct = default)
        {
            if (await CompetitionStaff.IsBlockedAsync(_db, competitionId, ct))
                return ApiResponse<CompetitionJudgeResponse>.FailureResponse(CompetitionStaff.BlockedMessage, CompetitionErrorCodes.Conflict);

            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var competition = await LockCompetitionAsync(competitionId, ct);
            if (competition == null) return Fail<CompetitionJudgeResponse>("Competition not found.", CompetitionErrorCodes.NotFound);
            if (competition.CreatedBy != actorId)
                return Fail<CompetitionJudgeResponse>("Only the competition creator may manage judges.", CompetitionErrorCodes.Forbidden);
            if (FinishedCompetitionStatuses.Contains(competition.Status))
                return Fail<CompetitionJudgeResponse>("Judges cannot change after the competition has ended.", CompetitionErrorCodes.Conflict);

            var (user, error, code) = await ResolveUserAsync(request, ct);
            if (user == null) return Fail<CompetitionJudgeResponse>(error!, code);
            // A JudgeOnly account locked after its last competition comes back when it is invited again
            bool reopen = !user.IsActive && OrganizerVerificationStatuses.IsJudgeOnly(user.OrganizerVerificationStatus);
            if (reopen) user.IsActive = true;
            if (await CompetitionStaff.JudgeIneligibilityAsync(_db, competition, user, ct) is { } ineligible)
            {
                if (reopen) user.IsActive = false;
                return Fail<CompetitionJudgeResponse>(ineligible, CompetitionErrorCodes.Conflict);
            }
            if (reopen) user.UpdatedAt = DateTime.UtcNow;
            if (await _db.CompetitionJudges.AnyAsync(j => j.CompetitionId == competitionId && j.UserId == user.UserId, ct))
                return Fail<CompetitionJudgeResponse>("This user is already a judge of the competition.", CompetitionErrorCodes.Conflict);

            var judge = new CompetitionJudge { CompetitionId = competitionId, UserId = user.UserId, AssignedAt = DateTime.UtcNow };
            _db.CompetitionJudges.Add(judge);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if (_notifications != null)
            {
                await _notifications.NotifyAsync(user.UserId,
                    Notices.CompetitionJudgeAdded(competitionId, competition.Title), ct);
            }
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "judges", new { judgeUserId = user.UserId, action = "added" }, ct);

            return ApiResponse<CompetitionJudgeResponse>.SuccessResponse(new CompetitionJudgeResponse
            {
                CompetitionJudgeId = judge.CompetitionJudgeId,
                CompetitionId = competitionId,
                UserId = user.UserId,
                UserCode = user.UserCode,
                FullName = user.FullName,
                Email = user.Email,
                AssignedAt = judge.AssignedAt,
            }, "Judge added.");
        }

        public async Task<ApiResponse<object>> RemoveJudgeAsync(int competitionId, int actorId, int judgeUserId, CancellationToken ct = default)
        {
            if (await CompetitionStaff.IsBlockedAsync(_db, competitionId, ct))
                return ApiResponse<object>.FailureResponse(CompetitionStaff.BlockedMessage, CompetitionErrorCodes.Conflict);

            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var competition = await LockCompetitionAsync(competitionId, ct);
            if (competition == null) return Fail<object>("Competition not found.", CompetitionErrorCodes.NotFound);
            if (competition.CreatedBy != actorId)
                return Fail<object>("Only the competition creator may manage judges.", CompetitionErrorCodes.Forbidden);
            if (FinishedCompetitionStatuses.Contains(competition.Status))
                return Fail<object>("Judges cannot change after the competition has ended.", CompetitionErrorCodes.Conflict);

            var judges = await _db.CompetitionJudges
                .Where(j => j.CompetitionId == competitionId && j.UserId == judgeUserId).ToListAsync(ct);
            if (judges.Count == 0) return Fail<object>("This user is not a judge of the competition.", CompetitionErrorCodes.NotFound);

            // Their unfinished, unscored matches lose their judge (the owner assigns another). Finished or scored ones keep who judged them.
            var matches = await _db.CompetitionMatches
                .Where(m => m.CompetitionId == competitionId && m.AssignedJudgeUserId == judgeUserId
                    && !CompetitionStaff.ClosedMatchStatuses.Contains(m.Status)
                    && !m.JudgeScores.Any(s => s.ScoreSource == "JUDGE"))
                .ToListAsync(ct);
            var now = DateTime.UtcNow;
            foreach (var match in matches)
            {
                match.AssignedJudgeUserId = null;
                match.UpdatedAt = now;
            }
            _db.CompetitionJudges.RemoveRange(judges);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "judges", new { judgeUserId, action = "removed" }, ct);

            return ApiResponse<object>.SuccessResponse(new { judgeUserId, unassignedMatchIds = matches.Select(m => m.CompetitionMatchId).ToList() }, "Judge removed.");
        }

        public async Task<ApiResponse<CompetitionRegistrationResponse>> AddParticipantAsync(
            int competitionId, int actorId, AddCompetitionParticipantRequest request, CancellationToken ct = default)
        {
            if (await CompetitionStaff.IsBlockedAsync(_db, competitionId, ct))
                return ApiResponse<CompetitionRegistrationResponse>.FailureResponse(CompetitionStaff.BlockedMessage, CompetitionErrorCodes.Conflict);

            var note = request?.Note?.Trim();
            if (note?.Length > NoteMaxLength)
                return Fail<CompetitionRegistrationResponse>($"Note must not exceed {NoteMaxLength} characters.", CompetitionErrorCodes.BadRequest);

            await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var competition = await LockCompetitionAsync(competitionId, ct);
            if (competition == null) return Fail<CompetitionRegistrationResponse>("Competition not found.", CompetitionErrorCodes.NotFound);
            if (competition.CreatedBy != actorId)
                return Fail<CompetitionRegistrationResponse>("Only the competition creator may add participants.", CompetitionErrorCodes.Forbidden);
            if (competition.CompetitionType != "INDIVIDUAL")
                return Fail<CompetitionRegistrationResponse>("Participants can only be added to INDIVIDUAL competitions. TEAM competitions are joined through teams.", CompetitionErrorCodes.BadRequest);
            if (!ParticipantAddStatuses.Contains(competition.Status))
                return Fail<CompetitionRegistrationResponse>("Participants cannot be added in this competition state.", CompetitionErrorCodes.Conflict);
            if (await _db.CompetitionRounds.AnyAsync(r => r.CompetitionId == competitionId, ct))
                return Fail<CompetitionRegistrationResponse>("Participants cannot change after bracket creation.", CompetitionErrorCodes.Conflict);

            var (user, error, code) = await ResolveUserAsync(request, ct);
            if (user == null) return Fail<CompetitionRegistrationResponse>(error!, code);
            if (!user.IsActive) return Fail<CompetitionRegistrationResponse>("User account is inactive.", CompetitionErrorCodes.Conflict);
            if (user.UserId == competition.CreatedBy)
                return Fail<CompetitionRegistrationResponse>("The creator cannot take part in their own competition.", CompetitionErrorCodes.Conflict);
            if (await _db.CompetitionJudges.AnyAsync(j => j.CompetitionId == competitionId && j.UserId == user.UserId, ct))
                return Fail<CompetitionRegistrationResponse>("This user is a judge of the competition.", CompetitionErrorCodes.Conflict);

            var registration = await _db.CompetitionRegistrations
                .SingleOrDefaultAsync(r => r.CompetitionId == competitionId && r.UserId == user.UserId, ct);
            if (registration?.Status == "Approved")
                return Fail<CompetitionRegistrationResponse>("This user is already a participant.", CompetitionErrorCodes.Conflict);

            if (competition.MaxParticipants.HasValue)
            {
                int approved = await _db.CompetitionRegistrations.CountAsync(r => r.CompetitionId == competitionId && r.Status == "Approved", ct);
                if (approved >= competition.MaxParticipants.Value)
                    return Fail<CompetitionRegistrationResponse>("Competition has reached maximum participant capacity.", CompetitionErrorCodes.Conflict);
            }

            var now = DateTime.UtcNow;
            if (registration == null)
            {
                registration = new CompetitionRegistration { CompetitionId = competitionId, UserId = user.UserId, RegisteredAt = now };
                _db.CompetitionRegistrations.Add(registration);
            }
            registration.Status = "Approved";
            registration.Note = string.IsNullOrEmpty(note) ? "Added by the organizer." : note;
            registration.ReviewedBy = actorId;
            registration.ReviewedAt = now;
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (_notifications != null)
                await _notifications.NotifyAsync(user.UserId, Notices.ParticipantAdded(competitionId, competition.Title), ct);
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "slots", new { action = "participant_added" }, ct);

            var reviewerName = await _db.Users.Where(u => u.UserId == actorId).Select(u => u.FullName).SingleOrDefaultAsync(ct);
            return ApiResponse<CompetitionRegistrationResponse>.SuccessResponse(new CompetitionRegistrationResponse
            {
                RegistrationId = registration.RegistrationId,
                CompetitionId = competitionId,
                UserId = user.UserId,
                UserName = user.FullName,
                UserCode = user.UserCode,
                UserEmail = user.Email,
                Status = registration.Status,
                Note = registration.Note,
                RegisteredAt = registration.RegisteredAt,
                ReviewedBy = actorId,
                ReviewedByName = reviewerName,
                ReviewedAt = registration.ReviewedAt,
            }, "Participant added.");
        }

        public async Task<ApiResponse<OrganizerMatchDto>> ScheduleMatchAsync(int competitionId, int matchId, int actorId, DateTime? scheduledAt, CancellationToken ct = default)
        {
            if (await CompetitionStaff.IsBlockedAsync(_db, competitionId, ct))
                return ApiResponse<OrganizerMatchDto>.FailureResponse(CompetitionStaff.BlockedMessage, CompetitionErrorCodes.Conflict);

            var competition = await _db.Competitions.SingleOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return Fail<OrganizerMatchDto>("Competition not found.", CompetitionErrorCodes.NotFound);
            if (competition.CreatedBy != actorId)
                return Fail<OrganizerMatchDto>("Only the competition creator may schedule matches.", CompetitionErrorCodes.Forbidden);
            if (FinishedCompetitionStatuses.Contains(competition.Status))
                return Fail<OrganizerMatchDto>("Matches of an ended competition cannot be scheduled.", CompetitionErrorCodes.Conflict);
            var match = await _db.CompetitionMatches.SingleOrDefaultAsync(m => m.CompetitionMatchId == matchId && m.CompetitionId == competitionId, ct);
            if (match == null) return Fail<OrganizerMatchDto>("Match not found.", CompetitionErrorCodes.NotFound);
            if (CompetitionStaff.ClosedMatchStatuses.Contains(match.Status))
                return Fail<OrganizerMatchDto>("This match is already decided.", CompetitionErrorCodes.Conflict);

            DateTime? when = scheduledAt.HasValue
                ? (scheduledAt.Value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(scheduledAt.Value, DateTimeKind.Utc) : scheduledAt.Value.ToUniversalTime())
                : null;
            if (when.HasValue && when.Value < DateTime.UtcNow.AddMinutes(-1))
                return Fail<OrganizerMatchDto>("ScheduledAt must not be in the past.", CompetitionErrorCodes.BadRequest);

            bool scheduleChanged = match.ScheduledAt != when;
            if (scheduleChanged)
                _db.CompetitionMatchCheckIns.RemoveRange(await _db.CompetitionMatchCheckIns.Where(c => c.CompetitionMatchId == matchId).ToListAsync(ct));
            match.ScheduledAt = when;
            match.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);

            if (_notifier != null || _notifications != null)
            {
                var round = await _db.CompetitionRounds.Where(r => r.CompetitionRoundId == match.CompetitionRoundId)
                    .Select(r => r.RoundName).SingleOrDefaultAsync(ct);
                if (_notifier != null)
                    await _notifier.NotifyMatchEventAsync("CompetitionMatchScheduled", new
                    {
                        competitionId,
                        competitionTitle = competition.Title,
                        matchId,
                        roundName = round,
                        scheduledAt = when?.ToString("o"),
                    }, await CompetitionStaff.MatchUserIdsAsync(_db, matchId, ct), ct);
                // The bell only for a real change: saving the same time again must not notify the players twice
                if (_notifications != null && scheduleChanged)
                    await _notifications.NotifyMatchPlayersAsync(matchId,
                        Notices.MatchScheduled(competitionId, matchId, competition.Title, round, when), ct);
            }

            var row = (await GetMatchesToJudgeAsync(actorId, new OrganizerMatchesQuery { CompetitionId = competitionId, Status = match.Status }, ct))
                .Data!.Single(m => m.MatchId == matchId);
            return ApiResponse<OrganizerMatchDto>.SuccessResponse(row, when.HasValue ? "Match scheduled." : "Match schedule cleared.");
        }

        /// <summary>Teams of a TEAM competition with their players, for the creator and the judges.</summary>
        public async Task<ApiResponse<OrganizerTeamsDto>> GetTeamsAsync(int competitionId, int actorId, string? status, CancellationToken ct = default)
        {
            var competition = await _db.Competitions.AsNoTracking().SingleOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return Fail<OrganizerTeamsDto>("Competition not found.", CompetitionErrorCodes.NotFound);
            if (competition.CompetitionType != "TEAM")
                return Fail<OrganizerTeamsDto>("Only TEAM competitions have teams.", CompetitionErrorCodes.BadRequest);
            bool isOwner = competition.CreatedBy == actorId;
            if (!isOwner && !await _db.CompetitionJudges.AnyAsync(j => j.CompetitionId == competitionId && j.UserId == actorId, ct))
                return Fail<OrganizerTeamsDto>("Only the organizer and the judges of this competition can see its teams.", CompetitionErrorCodes.Forbidden);

            var teams = await _db.CompetitionTeams.AsNoTracking()
                .Include(t => t.Captain)
                .Include(t => t.TeamMembers).ThenInclude(m => m.User)
                .Where(t => t.CompetitionId == competitionId)
                .OrderBy(t => t.CreatedAt).ThenBy(t => t.TeamId)
                .ToListAsync(ct);
            var invitations = await _db.CompetitionTeamRequests.AsNoTracking()
                .Include(r => r.User)
                .Where(r => r.Team.CompetitionId == competitionId && r.RequestType == "Invitation" && r.Status == "Pending")
                .ToListAsync(ct);
            bool hasBracket = await _db.CompetitionRounds.AnyAsync(r => r.CompetitionId == competitionId, ct);
            var now = DateTime.UtcNow;

            static TeamPlayerDto Player(User u) => new()
            {
                UserId = u.UserId, UserCode = u.UserCode, FullName = u.FullName, Email = u.Email, AvatarUrl = u.AvatarUrl, IsActive = u.IsActive,
            };

            var rows = teams.Select(t =>
            {
                var member = t.TeamMembers.FirstOrDefault(m => m.UserId != t.CaptainUserId); // the captain is not a member row today; stay safe if it ever is
                var invited = invitations.FirstOrDefault(r => r.TeamId == t.TeamId);
                return new OrganizerTeamDto
                {
                    TeamId = t.TeamId,
                    TeamName = t.TeamName,
                    Status = t.Status,
                    CreatedAt = t.CreatedAt,
                    Captain = Player(t.Captain),
                    Member = member?.User == null ? null : Player(member.User),
                    IsComplete = member != null,
                    InvitedUser = invited?.User == null ? null : Player(invited.User),
                };
            }).ToList();

            var filter = status?.Trim();
            return ApiResponse<OrganizerTeamsDto>.SuccessResponse(new OrganizerTeamsDto
            {
                CompetitionId = competitionId,
                CompetitionStatus = competition.Status,
                Capacity = competition.MaxParticipants / 2,
                ApprovedCount = teams.Count(t => t.Status == CompetitionTeamStatuses.Active),
                Counts = teams.GroupBy(t => t.Status).ToDictionary(g => g.Key, g => g.Count()),
                CanReview = isOwner && competition.Status == "OpenRegistration" && now < competition.RegistrationEnd && !hasBracket,
                CanRemove = isOwner && ParticipantAddStatuses.Contains(competition.Status) && !hasBracket,
                Teams = string.IsNullOrEmpty(filter) ? rows : rows.Where(r => string.Equals(r.Status, filter, StringComparison.OrdinalIgnoreCase)).ToList(),
            });
        }

        /// <summary>
        /// Creator only: takes a team out of the competition (any status that still holds players), in the same window as
        /// removing an individual participant: before the bracket exists and the competition starts. The players are free again.
        /// </summary>
        public async Task<ApiResponse<object>> RemoveTeamAsync(int competitionId, int teamId, int actorId, CancellationToken ct = default)
        {
            if (await CompetitionStaff.IsBlockedAsync(_db, competitionId, ct))
                return ApiResponse<object>.FailureResponse(CompetitionStaff.BlockedMessage, CompetitionErrorCodes.Conflict);

            var competition = await _db.Competitions.SingleOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return Fail<object>("Competition not found.", CompetitionErrorCodes.NotFound);
            if (competition.CreatedBy != actorId)
                return Fail<object>("Only the competition creator may remove teams.", CompetitionErrorCodes.Forbidden);
            if (!ParticipantAddStatuses.Contains(competition.Status))
                return Fail<object>("Teams cannot be removed once the competition has started or ended.", CompetitionErrorCodes.Conflict);
            if (await _db.CompetitionRounds.AnyAsync(r => r.CompetitionId == competitionId, ct))
                return Fail<object>("Teams cannot change after bracket creation. Reset the bracket first.", CompetitionErrorCodes.Conflict);

            var team = await _db.CompetitionTeams.SingleOrDefaultAsync(t => t.TeamId == teamId && t.CompetitionId == competitionId, ct);
            if (team == null) return Fail<object>("Team not found for the specified competition.", CompetitionErrorCodes.NotFound);
            if (!CompetitionTeamStatuses.Holding.Contains(team.Status))
                return Fail<object>($"The team is already {team.Status}.", CompetitionErrorCodes.Conflict);

            team.Status = CompetitionTeamStatuses.Removed;
            var waiting = await _db.CompetitionTeamRequests
                .Where(r => r.TeamId == teamId && r.Status == "Pending").ToListAsync(ct);
            foreach (var r in waiting)
            {
                r.Status = "Cancelled";
                r.RespondedAt = DateTime.UtcNow;
                r.RespondedByUserId = actorId;
            }
            await _db.SaveChangesAsync(ct);
            if (_notifications != null)
                await _notifications.NotifyTeamAsync(teamId, Notices.TeamRemoved(competitionId, teamId, team.TeamName, competition.Title), ct);
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "slots", new { teamId, action = "team_removed" }, ct);
            return ApiResponse<object>.SuccessResponse(new { teamId, status = team.Status }, "Team removed from the competition.");
        }

        private async Task<(User? user, string? error, string code)> ResolveUserAsync(CompetitionUserRefRequest? request, CancellationToken ct)
        {
            if (request?.UserId is int userId)
            {
                var byId = await _db.Users.SingleOrDefaultAsync(u => u.UserId == userId, ct);
                return byId == null ? (null, "User not found.", CompetitionErrorCodes.NotFound) : (byId, null, string.Empty);
            }
            if (UserCodes.Normalize(request?.UserCode) is string userCode)
            {
                var byCode = await _db.Users.SingleOrDefaultAsync(u => u.UserCode == userCode, ct);
                return byCode == null ? (null, "Không tìm thấy người dùng có ID này.", CompetitionErrorCodes.NotFound) : (byCode, null, string.Empty);
            }
            var email = request?.Email?.Trim();
            if (string.IsNullOrEmpty(email)) return (null, "UserId, UserCode or Email is required.", CompetitionErrorCodes.BadRequest);
            var byEmail = await _db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
            return byEmail == null ? (null, "No user has this email.", CompetitionErrorCodes.NotFound) : (byEmail, null, string.Empty);
        }

        private async Task<CompetitionEntity?> LockCompetitionAsync(int id, CancellationToken ct)
        {
            if (_db.Database.IsSqlServer())
                return await _db.Competitions.FromSqlInterpolated($"SELECT * FROM Competitions WITH (UPDLOCK, HOLDLOCK) WHERE CompetitionId = {id}").SingleOrDefaultAsync(ct);
            return await _db.Competitions.SingleOrDefaultAsync(c => c.CompetitionId == id, ct);
        }

        private static ApiResponse<T> Fail<T>(string message, string code) => ApiResponse<T>.FailureResponse(message, code);
    }
}
