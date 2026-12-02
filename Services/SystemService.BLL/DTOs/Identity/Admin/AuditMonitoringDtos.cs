using System;

namespace SystemService.BLL.DTOs.Identity.Admin
{
    public class AuditLogItemDto
    {
        public long AuditLogId { get; set; }
        public int? ActorUserId { get; set; }
        public string? ActorEmail { get; set; }
        public string? ActorRole { get; set; }
        public string Action { get; set; } = string.Empty;
        public string EntityType { get; set; } = string.Empty;
        public string EntityId { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public string? DetailsJson { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class MonitoringEventItemDto
    {
        public long MonitoringEventId { get; set; }
        public string Source { get; set; } = string.Empty;
        public string EventType { get; set; } = string.Empty;
        public string ErrorCode { get; set; } = string.Empty;
        public int? HttpStatus { get; set; }
        public string? CorrelationId { get; set; }
        public string Message { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    public class ReportClientAiErrorRequest
    {
        public string Source { get; set; } = "AI_OPPONENT";
        public string ErrorCode { get; set; } = "AI_TIMEOUT";
        public int? HttpStatus { get; set; }
        public string? Operation { get; set; }
    }
}
