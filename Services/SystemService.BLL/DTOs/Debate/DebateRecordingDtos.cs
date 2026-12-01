using System;

namespace SystemService.BLL.DTOs.Debate
{
    /// <summary>One recording of an argument, for the organizer's review (play it from ContentUrl with the bearer token).</summary>
    public class DebateRecordingDto
    {
        public long RecordingId { get; set; }
        public int DebateSessionId { get; set; }
        public int ArgumentId { get; set; }
        public int RoundNumber { get; set; }
        /// <summary>opening / rebuttal / closing.</summary>
        public string Stage { get; set; } = string.Empty;
        public string Side { get; set; } = string.Empty;
        public int UserId { get; set; }
        public string SpeakerName { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string ContentType { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public int? DurationSeconds { get; set; }
        public DateTime CreatedAt { get; set; }
        /// <summary>GET this URL (authenticated) for the file; supports range requests.</summary>
        public string ContentUrl { get; set; } = string.Empty;
    }

    public sealed record RecordingContent(System.IO.Stream Stream, string ContentType, string FileName);
}
