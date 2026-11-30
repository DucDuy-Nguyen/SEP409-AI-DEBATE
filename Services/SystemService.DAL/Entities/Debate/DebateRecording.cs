using System;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Entities.Debate
{
    /// <summary>The camera + microphone (or microphone only) recording of one argument, kept for the organizer and judges.</summary>
    public class DebateRecording
    {
        public long RecordingId { get; set; }
        public int DebateSessionId { get; set; }
        public int ArgumentId { get; set; }
        public int UserId { get; set; }
        /// <summary>"video" (camera + voice) or "audio" (voice only).</summary>
        public string Kind { get; set; } = "video";
        public string ContentType { get; set; } = null!;
        public long SizeBytes { get; set; }
        public int? DurationSeconds { get; set; }
        /// <summary>Key inside the media storage (never a client-supplied path).</summary>
        public string StorageKey { get; set; } = null!;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DebateSession DebateSession { get; set; } = null!;
        public Argument Argument { get; set; } = null!;
        public User User { get; set; } = null!;
    }
}
