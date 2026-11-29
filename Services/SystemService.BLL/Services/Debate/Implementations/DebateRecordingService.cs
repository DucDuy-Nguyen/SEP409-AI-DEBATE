using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;

namespace SystemService.BLL.Services.Debate.Implementations
{
    /// <summary>
    /// Camera / voice recording of each argument. The speaker uploads it after submitting the argument; the competition
    /// organizer, the panel judges and the assigned judge (or, outside competitions, the session's debaters and creator)
    /// may list and play them, and so may the speaker their own.
    /// </summary>
    public sealed class DebateRecordingService : IDebateRecordingService
    {
        public const long MaxBytes = 200L * 1024 * 1024;
        private static readonly Dictionary<string, string[]> AllowedTypes = new()
        {
            ["video"] = new[] { "video/webm", "video/mp4" },
            ["audio"] = new[] { "audio/webm", "audio/ogg", "audio/mpeg", "audio/mp4", "audio/wav" },
        };

        private readonly SystemDbContext _db;
        private readonly IMediaStorage _storage;

        public DebateRecordingService(SystemDbContext db, IMediaStorage storage)
        {
            _db = db;
            _storage = storage;
        }

        private static ApiResponse<T> Fail<T>(string message, string code) => ApiResponse<T>.FailureResponse(message, new ApiErrorDetail(code));

        public async Task<ApiResponse<DebateRecordingDto>> UploadAsync(int userId, int sessionId, int argumentId, string kind, string? contentType,
            long length, Stream content, int? durationSeconds, CancellationToken ct = default)
        {
            kind = (kind ?? "").Trim().ToLowerInvariant();
            var type = (contentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
            if (!AllowedTypes.TryGetValue(kind, out var types) || !types.Contains(type))
                return Fail<DebateRecordingDto>("Unsupported recording: kind must be video (webm/mp4) or audio (webm/ogg/mpeg/mp4/wav).", DebateErrorCodes.InvalidRequest);
            if (length <= 0 || length > MaxBytes)
                return Fail<DebateRecordingDto>($"The recording must be between 1 byte and {MaxBytes / (1024 * 1024)} MB.", DebateErrorCodes.InvalidRequest);
            if (durationSeconds is < 0 or > 3600)
                return Fail<DebateRecordingDto>("durationSeconds is out of range.", DebateErrorCodes.InvalidRequest);

            var argument = await _db.Arguments.Include(a => a.Participant).Include(a => a.Round)
                .SingleOrDefaultAsync(a => a.ArgumentId == argumentId && a.Round.DebateSessionId == sessionId, ct);
            if (argument == null) return Fail<DebateRecordingDto>("Argument not found in this debate session.", DebateErrorCodes.SessionNotFound);
            if (argument.Participant.UserId != userId)
                return Fail<DebateRecordingDto>("Only the speaker may upload the recording of this argument.", DebateErrorCodes.NotParticipant);

            var key = $"sessions/{sessionId}/arguments/{argumentId}/{kind}-{Guid.NewGuid():N}{(type.EndsWith("mp4") ? ".mp4" : type.EndsWith("ogg") ? ".ogg" : type.EndsWith("mpeg") ? ".mp3" : type.EndsWith("wav") ? ".wav" : ".webm")}";
            await _storage.SaveAsync(key, content, ct);

            var existing = await _db.DebateRecordings.SingleOrDefaultAsync(r => r.ArgumentId == argumentId && r.Kind == kind, ct);
            var oldKey = existing?.StorageKey;
            var recording = existing ?? new DebateRecording { DebateSessionId = sessionId, ArgumentId = argumentId, UserId = userId, Kind = kind };
            recording.ContentType = type;
            recording.SizeBytes = length;
            recording.DurationSeconds = durationSeconds;
            recording.StorageKey = key;
            recording.CreatedAt = DateTime.UtcNow;
            if (existing == null) _db.DebateRecordings.Add(recording);
            await _db.SaveChangesAsync(ct);
            if (oldKey != null) await _storage.DeleteAsync(oldKey, ct); // replaced

            return ApiResponse<DebateRecordingDto>.SuccessResponse(Map(recording, argument.Round, argument.Participant.Side, string.Empty), "Recording saved.");
        }

        public async Task<ApiResponse<List<DebateRecordingDto>>> ListAsync(int userId, int sessionId, CancellationToken ct = default)
        {
            var access = await AccessAsync(userId, sessionId, ct);
            if (access == Access.None) return Fail<List<DebateRecordingDto>>("You may not see the recordings of this debate.", DebateErrorCodes.NotParticipant);

            var rows = await _db.DebateRecordings.AsNoTracking()
                .Where(r => r.DebateSessionId == sessionId && (access == Access.All || r.UserId == userId))
                .Include(r => r.Argument).ThenInclude(a => a.Round)
                .Include(r => r.Argument).ThenInclude(a => a.Participant)
                .Include(r => r.User)
                .OrderBy(r => r.Argument.Round.RoundNumber).ThenBy(r => r.Argument.SubmittedAt)
                .ToListAsync(ct);
            return ApiResponse<List<DebateRecordingDto>>.SuccessResponse(
                rows.Select(r => Map(r, r.Argument.Round, r.Argument.Participant.Side, r.User.FullName)).ToList());
        }

        public async Task<ApiResponse<RecordingContent>> OpenAsync(int userId, long recordingId, CancellationToken ct = default)
        {
            var recording = await _db.DebateRecordings.AsNoTracking().SingleOrDefaultAsync(r => r.RecordingId == recordingId, ct);
            if (recording == null) return Fail<RecordingContent>("Recording not found.", DebateErrorCodes.SessionNotFound);
            var access = await AccessAsync(userId, recording.DebateSessionId, ct);
            if (access == Access.None || (access == Access.Own && recording.UserId != userId))
                return Fail<RecordingContent>("You may not see this recording.", DebateErrorCodes.NotParticipant);
            var stream = await _storage.OpenReadAsync(recording.StorageKey, ct);
            if (stream == null) return Fail<RecordingContent>("The recording file is missing.", DebateErrorCodes.SessionNotFound);
            return ApiResponse<RecordingContent>.SuccessResponse(new RecordingContent(stream, recording.ContentType,
                $"recording-{recording.RecordingId}{Path.GetExtension(recording.StorageKey)}"));
        }

        private enum Access { None, Own, All }

        /// <summary>Competition: organizer / panel judges / assigned judge see all, the players their own. Practice: debaters and creator see all.</summary>
        private async Task<Access> AccessAsync(int userId, int sessionId, CancellationToken ct)
        {
            if (userId <= 0) return Access.None;
            var match = await _db.CompetitionMatches.AsNoTracking().Where(m => m.DebateSessionId == sessionId)
                .Select(m => new { m.CompetitionId, m.AssignedJudgeUserId, m.Competition.CreatedBy }).FirstOrDefaultAsync(ct);
            bool isDebater = await _db.DebateParticipants.AnyAsync(p => p.DebateSessionId == sessionId && p.UserId == userId, ct);
            if (match != null)
            {
                if (match.CreatedBy == userId || match.AssignedJudgeUserId == userId
                    || await _db.CompetitionJudges.AnyAsync(j => j.CompetitionId == match.CompetitionId && j.UserId == userId, ct))
                    return Access.All;
                return isDebater ? Access.Own : Access.None;
            }
            if (isDebater || await _db.DebateSessions.AnyAsync(s => s.DebateSessionId == sessionId && s.CreatedBy == userId, ct))
                return Access.All;
            return Access.None;
        }

        private static DebateRecordingDto Map(DebateRecording r, DebateRound round, DebateSide side, string speakerName) => new()
        {
            RecordingId = r.RecordingId,
            DebateSessionId = r.DebateSessionId,
            ArgumentId = r.ArgumentId,
            RoundNumber = round.RoundNumber,
            Stage = round.RoundType switch { RoundType.OPENING => "opening", RoundType.CLOSING => "closing", _ => "rebuttal" },
            Side = side is DebateSide.PRO or DebateSide.Affirmative ? "PRO" : "CON",
            UserId = r.UserId,
            SpeakerName = speakerName,
            Kind = r.Kind,
            ContentType = r.ContentType,
            SizeBytes = r.SizeBytes,
            DurationSeconds = r.DurationSeconds,
            CreatedAt = r.CreatedAt,
            ContentUrl = $"/api/debate/recordings/{r.RecordingId}/content",
        };
    }
}
