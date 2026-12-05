using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Debate;

namespace SystemService.BLL.Services.Debate.Implementations
{
    public sealed class DebateIntegrityService : IDebateIntegrityService
    {
        public static readonly HashSet<string> AllowedEventTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "MULTIPLE_FACES",
            "NO_FACE",
            "CAMERA_DISABLED",
            "CAMERA_DISCONNECTED",
            "DETECTION_UNAVAILABLE",
        };

        public static readonly HashSet<string> AllowedReviewStatuses = new(StringComparer.OrdinalIgnoreCase)
        {
            "CONFIRMED",
            "DISMISSED",
        };

        private readonly SystemDbContext _db;
        private readonly IDebateIntegrityRealtimeNotifier? _notifier;

        public DebateIntegrityService(SystemDbContext db, IDebateIntegrityRealtimeNotifier? notifier = null)
        {
            _db = db;
            _notifier = notifier;
        }

        public async Task<ApiResponse<DebateIntegrityEventResponse>> RecordEventAsync(
            int sessionId,
            int userId,
            RecordIntegrityEventRequest request,
            CancellationToken cancellationToken = default)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.ClientEventKey))
            {
                return ApiResponse<DebateIntegrityEventResponse>.FailureResponse("Thiếu mã định danh sự kiện giám sát.");
            }

            var normalizedType = (request.EventType ?? string.Empty).Trim().ToUpperInvariant();
            if (!AllowedEventTypes.Contains(normalizedType))
            {
                return ApiResponse<DebateIntegrityEventResponse>.FailureResponse("Loại sự kiện giám sát không hợp lệ.");
            }

            var participant = await _db.DebateParticipants
                .Include(p => p.User)
                .FirstOrDefaultAsync(p => p.DebateSessionId == sessionId && p.UserId == userId, cancellationToken);
            if (participant == null)
            {
                return ApiResponse<DebateIntegrityEventResponse>.FailureResponse("Bạn không phải thí sinh của phiên tranh biện này.");
            }

            var clientKey = request.ClientEventKey.Trim();
            if (clientKey.Length > 100) clientKey = clientKey.Substring(0, 100);

            var now = DateTime.UtcNow;
            var startedAt = request.StartedAt == default ? now : DateTime.SpecifyKind(request.StartedAt, DateTimeKind.Utc);
            if (startedAt > now.AddMinutes(2)) startedAt = now;

            DateTime? endedAt = request.EndedAt.HasValue
                ? DateTime.SpecifyKind(request.EndedAt.Value, DateTimeKind.Utc)
                : null;
            if (endedAt.HasValue && endedAt.Value < startedAt) endedAt = startedAt;

            var boundedDuration = Math.Clamp(request.DurationSeconds, 0, 3600);
            if (endedAt.HasValue)
            {
                var computed = (int)Math.Round((endedAt.Value - startedAt).TotalSeconds);
                if (computed > 0 && computed <= 3600) boundedDuration = Math.Max(boundedDuration, computed);
            }
            var boundedFaceCount = Math.Clamp(request.DetectedFaceCount, 0, 20);
            var boundedRound = Math.Clamp(request.RoundId, 1, 10);

            var existing = await _db.DebateIntegrityEvents.FirstOrDefaultAsync(
                e => e.DebateSessionId == sessionId &&
                     e.ParticipantId == participant.ParticipantId &&
                     e.ClientEventKey == clientKey,
                cancellationToken);

            var isNewEvent = existing == null;
            if (existing == null)
            {
                existing = new DebateIntegrityEvent
                {
                    ClientEventKey = clientKey,
                    DebateSessionId = sessionId,
                    ParticipantId = participant.ParticipantId,
                    UserId = userId,
                    RoundId = boundedRound,
                    EventType = normalizedType,
                    DetectedFaceCount = boundedFaceCount,
                    StartedAt = startedAt,
                    EndedAt = endedAt,
                    DurationSeconds = boundedDuration,
                    ReviewStatus = "PENDING",
                    CreatedAt = now,
                };
                _db.DebateIntegrityEvents.Add(existing);
            }
            else
            {
                existing.DetectedFaceCount = Math.Max(existing.DetectedFaceCount, boundedFaceCount);
                if (endedAt.HasValue)
                {
                    existing.EndedAt = endedAt;
                }
                existing.DurationSeconds = Math.Max(existing.DurationSeconds, boundedDuration);
            }

            await _db.SaveChangesAsync(cancellationToken);

            var response = new DebateIntegrityEventResponse
            {
                EventId = existing.EventId,
                ClientEventKey = existing.ClientEventKey,
                DebateSessionId = existing.DebateSessionId,
                ParticipantId = existing.ParticipantId,
                UserId = existing.UserId,
                ParticipantName = participant.User?.FullName,
                RoundId = existing.RoundId,
                EventType = existing.EventType,
                DetectedFaceCount = existing.DetectedFaceCount,
                StartedAt = existing.StartedAt,
                EndedAt = existing.EndedAt,
                DurationSeconds = existing.DurationSeconds,
                ReviewStatus = existing.ReviewStatus,
                ReviewedBy = existing.ReviewedBy,
                ReviewedAt = existing.ReviewedAt,
                ReviewNote = existing.ReviewNote,
                CreatedAt = existing.CreatedAt,
            };

            // Phase 3: For newly recorded anomaly events in a Competition match, notify ONLY assigned judges & organizer
            if (isNewEvent && _notifier != null && (normalizedType == "MULTIPLE_FACES" || normalizedType == "CAMERA_DISCONNECTED"))
            {
                var reviewerIds = await GetCompetitionReviewerUserIdsAsync(sessionId, cancellationToken);
                if (reviewerIds.Count > 0)
                {
                    await _notifier.NotifyJudgesAsync(reviewerIds, response, cancellationToken);
                }
            }

            return ApiResponse<DebateIntegrityEventResponse>.SuccessResponse(response, "Đã ghi nhận sự kiện giám sát.");
        }

        public async Task<ApiResponse<DebateIntegritySummaryResponse>> GetSessionSummaryAsync(
            int sessionId,
            int userId,
            bool isAdmin,
            CancellationToken cancellationToken = default)
        {
            var session = await _db.DebateSessions.AsNoTracking()
                .FirstOrDefaultAsync(s => s.DebateSessionId == sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateIntegritySummaryResponse>.FailureResponse("Không tìm thấy phiên tranh biện.");
            }

            var isParticipant = await _db.DebateParticipants.AsNoTracking()
                .AnyAsync(p => p.DebateSessionId == sessionId && p.UserId == userId, cancellationToken);
            var reviewerIds = await GetCompetitionReviewerUserIdsAsync(sessionId, cancellationToken);
            var canReview = isAdmin || reviewerIds.Contains(userId);

            if (!isParticipant && !canReview)
            {
                return ApiResponse<DebateIntegritySummaryResponse>.FailureResponse("Bạn không có quyền xem dữ liệu giám sát của phiên này.");
            }

            var events = await _db.DebateIntegrityEvents.AsNoTracking()
                .Where(e => e.DebateSessionId == sessionId)
                .OrderBy(e => e.StartedAt)
                .ToListAsync(cancellationToken);

            var userIds = events.Select(e => e.UserId)
                .Concat(events.Where(e => e.ReviewedBy.HasValue).Select(e => e.ReviewedBy!.Value))
                .Distinct()
                .ToList();

            var userNames = await _db.Users.AsNoTracking()
                .Where(u => userIds.Contains(u.UserId))
                .ToDictionaryAsync(u => u.UserId, u => u.FullName, cancellationToken);

            var mapped = events.Select(e => new DebateIntegrityEventResponse
            {
                EventId = e.EventId,
                ClientEventKey = e.ClientEventKey,
                DebateSessionId = e.DebateSessionId,
                ParticipantId = e.ParticipantId,
                UserId = e.UserId,
                ParticipantName = userNames.TryGetValue(e.UserId, out var pn) ? pn : null,
                RoundId = e.RoundId,
                EventType = e.EventType,
                DetectedFaceCount = e.DetectedFaceCount,
                StartedAt = e.StartedAt,
                EndedAt = e.EndedAt,
                DurationSeconds = e.DurationSeconds,
                ReviewStatus = e.ReviewStatus,
                ReviewedBy = e.ReviewedBy,
                ReviewedByName = e.ReviewedBy.HasValue && userNames.TryGetValue(e.ReviewedBy.Value, out var rn) ? rn : null,
                ReviewedAt = e.ReviewedAt,
                ReviewNote = e.ReviewNote,
                CreatedAt = e.CreatedAt,
            }).ToList();

            var multiEvents = mapped.Where(e => e.EventType == "MULTIPLE_FACES").ToList();
            var noFaceEvents = mapped.Where(e => e.EventType == "NO_FACE").ToList();
            var unavailableEvents = mapped.Where(e =>
                e.EventType == "CAMERA_DISABLED" ||
                e.EventType == "CAMERA_DISCONNECTED" ||
                e.EventType == "DETECTION_UNAVAILABLE").ToList();

            var anomalySeconds = multiEvents.Sum(e => e.DurationSeconds) + noFaceEvents.Sum(e => e.DurationSeconds);
            var unavailableSeconds = unavailableEvents.Sum(e => e.DurationSeconds);

            // Compute monitored duration conservatively from session lifecycle only when session actually ran and has camera data
            int totalMonitoredSeconds = 0;
            int singleFaceSeconds = 0;
            double? singleFaceRatio = null;

            if (session.StartTime.HasValue && (mapped.Count > 0 || session.EndTime.HasValue))
            {
                var endRef = session.EndTime ?? DateTime.UtcNow;
                var sessionElapsed = Math.Max(0, (int)Math.Round((endRef - session.StartTime.Value).TotalSeconds));
                var effectiveMonitored = Math.Max(0, sessionElapsed - unavailableSeconds);
                if (effectiveMonitored > 0 && (mapped.Count > 0 || unavailableSeconds == 0))
                {
                    // Only report ratio when we have genuine monitoring telemetry (events or completed monitored session)
                    if (mapped.Count > 0)
                    {
                        totalMonitoredSeconds = Math.Max(effectiveMonitored, anomalySeconds);
                        singleFaceSeconds = Math.Max(0, totalMonitoredSeconds - anomalySeconds);
                        singleFaceRatio = Math.Round((double)singleFaceSeconds / totalMonitoredSeconds * 100.0, 1);
                    }
                }
            }

            var summary = new DebateIntegritySummaryResponse
            {
                DebateSessionId = sessionId,
                TotalMonitoredSeconds = totalMonitoredSeconds,
                SingleFaceSeconds = singleFaceSeconds,
                SingleFaceRatio = singleFaceRatio,
                MultipleFaceEventCount = multiEvents.Count,
                NoFaceEventCount = noFaceEvents.Count,
                TotalAnomalySeconds = anomalySeconds,
                CameraUnavailableSeconds = unavailableSeconds,
                CanReview = canReview,
                Events = mapped,
            };

            return ApiResponse<DebateIntegritySummaryResponse>.SuccessResponse(summary, "Tải dữ liệu giám sát thành công.");
        }

        public async Task<ApiResponse<DebateIntegrityEventResponse>> ReviewEventAsync(
            int sessionId,
            long eventId,
            int reviewerUserId,
            bool isAdmin,
            ReviewIntegrityEventRequest request,
            CancellationToken cancellationToken = default)
        {
            var normalizedStatus = (request?.ReviewStatus ?? string.Empty).Trim().ToUpperInvariant();
            if (!AllowedReviewStatuses.Contains(normalizedStatus))
            {
                return ApiResponse<DebateIntegrityEventResponse>.FailureResponse("Trạng thái xem xét chỉ chấp nhận CONFIRMED hoặc DISMISSED.");
            }

            var reviewerIds = await GetCompetitionReviewerUserIdsAsync(sessionId, cancellationToken);
            if (!isAdmin && !reviewerIds.Contains(reviewerUserId))
            {
                return ApiResponse<DebateIntegrityEventResponse>.FailureResponse("Chỉ giám khảo được phân công, ban tổ chức hoặc quản trị viên mới có quyền xem xét sự kiện giám sát.");
            }

            var entity = await _db.DebateIntegrityEvents
                .FirstOrDefaultAsync(e => e.EventId == eventId && e.DebateSessionId == sessionId, cancellationToken);
            if (entity == null)
            {
                return ApiResponse<DebateIntegrityEventResponse>.FailureResponse("Không tìm thấy sự kiện giám sát.");
            }

            entity.ReviewStatus = normalizedStatus;
            entity.ReviewedBy = reviewerUserId;
            entity.ReviewedAt = DateTime.UtcNow;
            entity.ReviewNote = string.IsNullOrWhiteSpace(request?.ReviewNote)
                ? null
                : request!.ReviewNote!.Trim().Length > 500
                    ? request.ReviewNote.Trim().Substring(0, 500)
                    : request.ReviewNote.Trim();

            await _db.SaveChangesAsync(cancellationToken);

            var reviewerName = await _db.Users.AsNoTracking()
                .Where(u => u.UserId == reviewerUserId)
                .Select(u => u.FullName)
                .FirstOrDefaultAsync(cancellationToken);
            var participantName = await _db.Users.AsNoTracking()
                .Where(u => u.UserId == entity.UserId)
                .Select(u => u.FullName)
                .FirstOrDefaultAsync(cancellationToken);

            return ApiResponse<DebateIntegrityEventResponse>.SuccessResponse(new DebateIntegrityEventResponse
            {
                EventId = entity.EventId,
                ClientEventKey = entity.ClientEventKey,
                DebateSessionId = entity.DebateSessionId,
                ParticipantId = entity.ParticipantId,
                UserId = entity.UserId,
                ParticipantName = participantName,
                RoundId = entity.RoundId,
                EventType = entity.EventType,
                DetectedFaceCount = entity.DetectedFaceCount,
                StartedAt = entity.StartedAt,
                EndedAt = entity.EndedAt,
                DurationSeconds = entity.DurationSeconds,
                ReviewStatus = entity.ReviewStatus,
                ReviewedBy = entity.ReviewedBy,
                ReviewedByName = reviewerName,
                ReviewedAt = entity.ReviewedAt,
                ReviewNote = entity.ReviewNote,
                CreatedAt = entity.CreatedAt,
            }, "Đã cập nhật kết quả xem xét sự kiện giám sát.");
        }

        private async Task<HashSet<int>> GetCompetitionReviewerUserIdsAsync(int sessionId, CancellationToken ct)
        {
            var result = new HashSet<int>();
            var match = await _db.CompetitionMatches.AsNoTracking()
                .Where(m => m.DebateSessionId == sessionId)
                .Select(m => new { m.CompetitionId })
                .FirstOrDefaultAsync(ct);

            if (match == null) return result;

            var organizerId = await _db.Competitions.AsNoTracking()
                .Where(c => c.CompetitionId == match.CompetitionId)
                .Select(c => c.CreatedBy)
                .FirstOrDefaultAsync(ct);
            if (organizerId > 0) result.Add(organizerId);

            var judgeIds = await _db.CompetitionJudges.AsNoTracking()
                .Where(j => j.CompetitionId == match.CompetitionId)
                .Select(j => j.UserId)
                .ToListAsync(ct);
            foreach (var jid in judgeIds)
            {
                if (jid > 0) result.Add(jid);
            }

            return result;
        }
    }
}
