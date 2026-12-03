using System;

namespace SystemService.DAL.Entities.Admin
{
    /// <summary>
    /// Sanitized operational error/timeout event for AI services and payment webhook verification.
    /// Never stores secrets, tokens, signatures, raw headers, payloads, or raw exceptions.
    /// </summary>
    public class MonitoringEvent
    {
        public long MonitoringEventId { get; set; }
        public string Source { get; set; } = null!;
        public string EventType { get; set; } = null!;
        public string ErrorCode { get; set; } = null!;
        public int? HttpStatus { get; set; }
        public string? CorrelationId { get; set; }
        public string Message { get; set; } = null!;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
