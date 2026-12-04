using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Repositories.Competition.Interfaces;
using SystemService.DAL.Repositories.Debate.Interfaces;

namespace SystemService.BLL.Services.Competition.Implementations
{
    public class CompetitionDebateBridgeService : ICompetitionDebateBridgeService
    {
        private readonly SystemDbContext _context;
        private readonly IDebateRepository _debateRepository;
        private readonly ICompetitionTeamRepository _teamRepository;
        private readonly ICompetitionRealtimeNotifier? _notifier;
        private readonly INotificationService? _notifications;
        private readonly ICompetitionMatchStarter? _starter;

        public CompetitionDebateBridgeService(
            SystemDbContext context,
            IDebateRepository debateRepository,
            ICompetitionTeamRepository teamRepository,
            ICompetitionRealtimeNotifier? notifier = null,
            INotificationService? notifications = null,
            ICompetitionMatchStarter? starter = null)
        {
            _starter = starter;
            _context = context;
            _notifications = notifications;
            _debateRepository = debateRepository;
            _teamRepository = teamRepository;
            _notifier = notifier;
        }

        public async Task<ApiResponse<DebateSessionResponse>> PrepareMatchDebateAsync(
            int userId, int matchId, int topicId, CancellationToken cancellationToken = default)
        {
            // 1. Fast Path Idempotency & Authority Check (No lock/transaction overhead)
            var matchCheck = await _context.CompetitionMatches
                .AsNoTracking()
                .Include(m => m.Competition)
                .FirstOrDefaultAsync(m => m.CompetitionMatchId == matchId, cancellationToken);

            if (matchCheck == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Trận đấu không tồn tại.");
            }

            if (matchCheck.Competition.IsBlocked)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Giải đấu đang bị quản trị viên tạm khóa.", CompetitionErrorCodes.Conflict);
            }

            // The organizer or a judge of the panel prepares the match, and judges it unless it already has a judge.
            if (matchCheck.Competition.CreatedBy != userId
                && !await _context.CompetitionJudges.AnyAsync(j => j.CompetitionId == matchCheck.CompetitionId && j.UserId == userId, cancellationToken))
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse(
                    "Chỉ Ban tổ chức giải đấu mới có quyền chuẩn bị phiên tranh biện cho trận đấu.");
            }

            if (matchCheck.DebateSessionId.HasValue)
            {
                var existingSession = await _debateRepository.GetSessionWithDetailsAsync(
                    matchCheck.DebateSessionId.Value, cancellationToken);
                if (existingSession != null && existingSession.Status != SessionStatus.Cancelled)
                {
                    return ApiResponse<DebateSessionResponse>.SuccessResponse(
                        MapSession(existingSession, userId), "Phiên tranh biện đã tồn tại cho trận đấu này.");
                }
            }

            // 2. Topic Validation: allow active, unblocked topics from either this competition's own set or the shared system bank
            var topic = await _context.Topics
                .FirstOrDefaultAsync(t => t.TopicId == topicId && t.IsActive && !t.IsBlockedByAdmin
                    && (t.CompetitionId == matchCheck.CompetitionId || t.CompetitionId == null), cancellationToken);

            if (topic == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse(
                    "Chủ đề tranh biện không hợp lệ, đã bị khóa hoặc không thuộc giải đấu / ngân hàng đề hệ thống.");
            }

            // 3. Atomic Preparation Transaction
            using var transaction = await _context.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, cancellationToken);
            try
            {
                var match = await _context.CompetitionMatches
                    .Include(m => m.Competition)
                    .Include(m => m.Participants)
                    .FirstOrDefaultAsync(m => m.CompetitionMatchId == matchId, cancellationToken);

                if (match == null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return ApiResponse<DebateSessionResponse>.FailureResponse("Trận đấu không tồn tại.");
                }

                // In-transaction idempotency re-check
                if (match.DebateSessionId.HasValue)
                {
                    var existingSession = await _debateRepository.GetSessionWithDetailsAsync(
                        match.DebateSessionId.Value, cancellationToken);
                    if (existingSession != null && existingSession.Status != SessionStatus.Cancelled)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.SuccessResponse(
                            MapSession(existingSession, userId), "Phiên tranh biện đã tồn tại cho trận đấu này.");
                    }

                    // Recover a match that was left pointing to a cancelled session
                    match.DebateSessionId = null;
                    if (match.Status == "Ongoing")
                    {
                        match.Status = "Ready";
                        match.StartedAt = null;
                        match.EvaluationStatus = "Pending";
                        match.EvaluationError = null;
                    }
                }

                if (match.Status != "Ready")
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return ApiResponse<DebateSessionResponse>.FailureResponse(
                        $"Chỉ có thể chuẩn bị phiên tranh biện khi trận đấu ở trạng thái 'Ready' (Hiện tại: {match.Status}).");
                }

                // 4. Resolve Format
                string formatName = match.Competition.CompetitionType == "TEAM" ? "2 vs 2" : "1 vs 1";
                int maxParticipants = match.Competition.CompetitionType == "TEAM" ? 4 : 2;

                var format = await _context.DebateFormats
                    .FirstOrDefaultAsync(f => f.FormatName.ToLower() == formatName.ToLower() && f.IsActive, cancellationToken)
                    ?? await _debateRepository.GetOrCreateFormatAsync(
                        formatName, maxParticipants, 3, 180, cancellationToken);

                // 5. Construct DebateSession
                var session = new DebateSession
                {
                    TopicId = topic.TopicId,
                    FormatId = format.FormatId,
                    CreatedBy = match.Competition.CreatedBy,
                    TurnTimeLimitSeconds = format.RoundDurationSeconds ?? 180,
                    Status = SessionStatus.Waiting,
                    StartTime = null,
                    CreatedAt = DateTime.UtcNow
                };

                // 6. Map Participants with Fixed PRO/CON Sides
                if (match.Competition.CompetitionType == "INDIVIDUAL")
                {
                    var pro = match.Participants.FirstOrDefault(p => p.Side == "PRO");
                    var con = match.Participants.FirstOrDefault(p => p.Side == "CON");

                    if (pro?.UserId == null || con?.UserId == null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.FailureResponse(
                            "Trận đấu 1v1 thiếu thông tin người tham gia bên PRO hoặc CON.");
                    }

                    session.Participants.Add(new DebateParticipant
                    {
                        UserId = pro.UserId.Value,
                        ParticipantType = ParticipantType.USER,
                        Side = DebateSide.PRO,
                        JoinedAt = DateTime.UtcNow
                    });

                    session.Participants.Add(new DebateParticipant
                    {
                        UserId = con.UserId.Value,
                        ParticipantType = ParticipantType.USER,
                        Side = DebateSide.CON,
                        JoinedAt = DateTime.UtcNow
                    });
                }
                else // TEAM 2v2
                {
                    var proTeamPart = match.Participants.FirstOrDefault(p => p.Side == "PRO");
                    var conTeamPart = match.Participants.FirstOrDefault(p => p.Side == "CON");

                    if (proTeamPart?.TeamId == null || conTeamPart?.TeamId == null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.FailureResponse(
                            "Trận đấu 2v2 thiếu thông tin đội thi đấu bên PRO hoặc CON.");
                    }

                    var proTeam = await _teamRepository.GetWithMembersAsync(proTeamPart.TeamId.Value, cancellationToken);
                    var conTeam = await _teamRepository.GetWithMembersAsync(conTeamPart.TeamId.Value, cancellationToken);

                    if (proTeam == null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.FailureResponse("Không tìm thấy thông tin đội thi đấu bên PRO.");
                    }

                    if (conTeam == null)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.FailureResponse("Không tìm thấy thông tin đội thi đấu bên CON.");
                    }

                    // Explicitly combine Captain with Members and enforce exactly two distinct users
                    var proUserIds = new HashSet<int> { proTeam.CaptainUserId };
                    foreach (var member in proTeam.TeamMembers)
                    {
                        proUserIds.Add(member.UserId);
                    }

                    if (proUserIds.Count != 2)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.FailureResponse(
                            $"Đội PRO '{proTeam.TeamName}' không đủ điều kiện thi đấu. Đội phải có chính xác 2 thành viên riêng biệt (Bao gồm Đội trưởng và 1 Thành viên). Hiện có: {proUserIds.Count}.");
                    }

                    var conUserIds = new HashSet<int> { conTeam.CaptainUserId };
                    foreach (var member in conTeam.TeamMembers)
                    {
                        conUserIds.Add(member.UserId);
                    }

                    if (conUserIds.Count != 2)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.FailureResponse(
                            $"Đội CON '{conTeam.TeamName}' không đủ điều kiện thi đấu. Đội phải có chính xác 2 thành viên riêng biệt (Bao gồm Đội trưởng và 1 Thành viên). Hiện có: {conUserIds.Count}.");
                    }

                    foreach (var uid in proUserIds)
                    {
                        session.Participants.Add(new DebateParticipant
                        {
                            UserId = uid,
                            ParticipantType = ParticipantType.USER,
                            Side = DebateSide.PRO,
                            JoinedAt = DateTime.UtcNow
                        });
                    }

                    foreach (var uid in conUserIds)
                    {
                        session.Participants.Add(new DebateParticipant
                        {
                            UserId = uid,
                            ParticipantType = ParticipantType.USER,
                            Side = DebateSide.CON,
                            JoinedAt = DateTime.UtcNow
                        });
                    }
                }

                // 7. Add 3 Standard DebateRounds
                CreateStandardRounds(session);

                // 8. Atomic Insert & Link
                await _context.DebateSessions.AddAsync(session, cancellationToken);
                await _context.SaveChangesAsync(cancellationToken); // Generates session.DebateSessionId

                match.DebateSessionId = session.DebateSessionId;
                match.AssignedJudgeUserId ??= userId;
                match.UpdatedAt = DateTime.UtcNow;

                await _context.SaveChangesAsync(cancellationToken); // Evaluates RowVersion concurrency token

                await transaction.CommitAsync(cancellationToken);

                if (_notifier != null)
                {
                    var players = await CompetitionStaff.MatchUserIdsAsync(_context, match.CompetitionMatchId, cancellationToken);
                    var staff = await _context.CompetitionJudges
                        .Where(j => j.CompetitionId == match.CompetitionId)
                        .Select(j => j.UserId)
                        .ToListAsync(cancellationToken);
                    var owner = await _context.Competitions
                        .Where(c => c.CompetitionId == match.CompetitionId)
                        .Select(c => c.CreatedBy)
                        .ToListAsync(cancellationToken);
                    var recipients = players.Concat(staff).Concat(owner).Distinct().ToList();

                    await _notifier.NotifyMatchEventAsync("CompetitionMatchReady", new
                    {
                        competitionId = match.CompetitionId,
                        matchId = match.CompetitionMatchId,
                        debateSessionId = session.DebateSessionId,
                        scheduledAt = match.ScheduledAt?.ToString("o"),
                    }, recipients, cancellationToken);
                }
                if (_notifications != null)
                {
                    await _notifications.NotifyMatchPlayersAsync(match.CompetitionMatchId,
                        Notices.MatchReady(match.CompetitionId, match.CompetitionMatchId, session.DebateSessionId, null), cancellationToken);
                }

                // Every player already pressed Ready: the topic is revealed now. After the commit above on purpose:
                // the reveal opens its own transaction on the same scoped DbContext
                bool revealed = false;
                try
                {
                    revealed = _starter != null
                        && await _starter.TryRevealTopicAsync(session.DebateSessionId, null, cancellationToken);
                }
                catch (Exception)
                {
                    // The match is prepared (committed); the next check-in or the judge's start retries the reveal
                }
                _context.ChangeTracker.Clear();

                var fullSession = await _debateRepository.GetSessionWithDetailsAsync(
                    session.DebateSessionId, cancellationToken);

                return ApiResponse<DebateSessionResponse>.SuccessResponse(
                    MapSession(fullSession!, userId), revealed
                        ? "Chuẩn bị trận đấu thành công. Thí sinh đã sẵn sàng nên đề được công bố ngay."
                        : "Chuẩn bị phiên tranh biện cho trận đấu thành công. Đề sẽ được công bố khi tất cả thí sinh bấm Sẵn sàng.");
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync(cancellationToken);
                _context.ChangeTracker.Clear();

                // Concurrency race lost: reload match using AsNoTracking and return the winning session
                var reloaded = await _context.CompetitionMatches
                    .AsNoTracking()
                    .FirstOrDefaultAsync(m => m.CompetitionMatchId == matchId, cancellationToken);

                if (reloaded?.DebateSessionId != null)
                {
                    var wonSession = await _debateRepository.GetSessionWithDetailsAsync(
                        reloaded.DebateSessionId.Value, cancellationToken);
                    if (wonSession != null)
                    {
                        return ApiResponse<DebateSessionResponse>.SuccessResponse(
                            MapSession(wonSession, userId), "Phiên tranh biện đã được tạo thành công bởi tiến trình song song.");
                    }
                }

                return ApiResponse<DebateSessionResponse>.FailureResponse("Xung đột đồng thời khi chuẩn bị phiên tranh biện. Vui lòng thử lại.");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                _context.ChangeTracker.Clear();
                return ApiResponse<DebateSessionResponse>.FailureResponse($"Lỗi khi chuẩn bị phiên tranh biện: {ex.Message}");
            }
        }

        private static void CreateStandardRounds(DebateSession session)
        {
            var roundTypes = new[] { RoundType.OPENING, RoundType.REBUTTAL, RoundType.CLOSING };
            for (int i = 0; i < roundTypes.Length; i++)
            {
                session.DebateRounds.Add(new DebateRound
                {
                    RoundNumber = i + 1,
                    RoundType = roundTypes[i],
                    CreatedAt = DateTime.UtcNow,
                    StartTime = null
                });
            }
        }

        private static DebateSessionResponse MapSession(DebateSession session, int currentUserId)
        {
            var currentRound = session.DebateRounds.FirstOrDefault(r => r.RoundNumber == 1);
            var now = DateTime.UtcNow;
            bool isPreparing = DebatePreparation.IsPreparing(session, now);
            int maxParticipants = session.Format?.MaxParticipants > 0
                ? session.Format.MaxParticipants
                : (session.Participants.Count > 2 ? 4 : 2);
            return new DebateSessionResponse
            {
                MaxParticipants = maxParticipants,
                IsTeamDebate = maxParticipants > 2,
                SessionId = session.DebateSessionId,
                Title = session.Topic?.Title ?? "Competition Match",
                Topic = session.Topic?.Description ?? session.Topic?.Title ?? string.Empty,
                ProGuide = DebateSideGuide.For(session.Topic, DebateSide.PRO),
                ConGuide = DebateSideGuide.For(session.Topic, DebateSide.CON),
                DebateType = DebateType.Competition,
                Difficulty = session.Topic?.Difficulty,
                CurrentStage = DebateStage.Opening,
                CurrentTurnSide = DebateSide.PRO,
                Status = session.Status,
                CreatedByUserId = session.CreatedBy,
                CreatedAt = session.CreatedAt,
                StartedAt = DebatePreparation.AsUtc(session.StartTime),
                EndedAt = session.EndTime,
                // Before round 1 the preparation runs from the topic reveal (StartTime) to round 1
                PreparationSeconds = DebatePreparation.CurrentSeconds(session),
                PreparationEndsAt = DebatePreparation.EndsAt(session),
                IsPreparing = isPreparing,
                CanSkipPreparation = false,
                TotalRounds = session.DebateRounds.Count,
                ServerTime = now,
                Participants = session.Participants.Select(p => new ParticipantDto
                {
                    ParticipantId = p.ParticipantId,
                    UserId = p.UserId,
                    UserCode = p.User?.UserCode,
                    SpeakerName = p.User?.FullName ?? "Unknown User",
                    IsAI = p.ParticipantType == ParticipantType.AI,
                    Side = p.Side,
                    JoinedAt = p.JoinedAt
                }).ToList(),
                CurrentTurn = currentRound == null ? null : new TurnDto
                {
                    TurnId = currentRound.RoundId,
                    Stage = DebateStage.Opening,
                    Side = DebateSide.PRO,
                    TurnOrder = currentRound.RoundNumber,
                    RoundLabel = DebatePreparation.RoundLabel(currentRound.RoundNumber),
                    TimeLimitSeconds = session.RoundDurationSeconds is > 0
                        ? Math.Max(15, session.RoundDurationSeconds.Value / 2)
                        : (session.Format?.RoundDurationSeconds ?? 180),
                    Status = session.Status == SessionStatus.InProgress && !isPreparing ? TurnStatus.Active : TurnStatus.Pending,
                    StartedAt = DebatePreparation.AsUtc(currentRound.StartTime)
                }
            };
        }
    }
}
