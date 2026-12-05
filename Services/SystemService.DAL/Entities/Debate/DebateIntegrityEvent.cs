using System;

namespace SystemService.DAL.Entities.Debate
{
    public class DebateIntegrityEvent
    {
        public long EventId { get; set; }
        /// <summary>Client-generated idempotency key per (Session, Participant) to prevent duplicate rows on F5/retry.</summary>
        public string ClientEventKey { get; set; } = string.Empty;
        public int DebateSessionId { get; set; }
        public int ParticipantId { get; set; }
        public int UserId { get; set; }
        public int RoundId { get; set; }
        /// <summary>MULTIPLE_FACES | NO_FACE | CAMERA_DISABLED | CAMERA_DISCONNECTED | DETECTION_UNAVAILABLE</summary>
        public string EventType { get; set; } = string.Empty;
        public int DetectedFaceCount { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }
        public int DurationSeconds { get; set; }
        /// <summary>PENDING | CONFIRMED | DISMISSED</summary>
        public string ReviewStatus { get; set; } = "PENDING";
        public int? ReviewedBy { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public string? ReviewNote { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DebateSession? DebateSession { get; set; }
        public DebateParticipant? Participant { get; set; }
    }
}
