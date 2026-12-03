using System;

namespace SystemService.DAL.Entities.Payment
{
    /// <summary>
    /// The free AI Hint of one debater in one debate: at most one per (DebateSessionId, UserId), unique index.
    /// Pending while the AI is generating it (taken over once older than a few minutes, after a crash); Completed with
    /// the response kept, so asking again returns the same hint. A failed generation deletes the row (retry allowed).
    /// </summary>
    public class AiHintUsage
    {
        public long AiHintUsageId { get; set; }
        public int DebateSessionId { get; set; }
        public int UserId { get; set; }
        public string RequestId { get; set; } = null!;
        public string Status { get; set; } = AiHintUsageStatuses.Pending;
        /// <summary>The AiHintResponse as JSON (Completed only).</summary>
        public string? ResponseJson { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? CompletedAt { get; set; }
    }

    public static class AiHintUsageStatuses
    {
        public const string Pending = "Pending";
        public const string Completed = "Completed";
    }
}
