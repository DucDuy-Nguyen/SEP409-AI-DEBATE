using System;
using System.Collections.Generic;

namespace SystemService.BLL.DTOs.Debate
{
    public class RecordIntegrityEventRequest
    {
        public string ClientEventKey { get; set; } = string.Empty;
        public int RoundId { get; set; } = 1;
        public string EventType { get; set; } = string.Empty;
        public int DetectedFaceCount { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }
        public int DurationSeconds { get; set; }
        /// <summary>Optional session-level monitored seconds reported alongside event (bounded server-side).</summary>
        public int? TotalMonitoredSeconds { get; set; }
    }

    public class ReviewIntegrityEventRequest
    {
        /// <summary>CONFIRMED | DISMISSED</summary>
        public string ReviewStatus { get; set; } = string.Empty;
        public string? ReviewNote { get; set; }
    }

    public class DebateIntegrityEventResponse
    {
        public long EventId { get; set; }
        public string ClientEventKey { get; set; } = string.Empty;
        public int DebateSessionId { get; set; }
        public int ParticipantId { get; set; }
        public int UserId { get; set; }
        public string? ParticipantName { get; set; }
        public int RoundId { get; set; }
        public string EventType { get; set; } = string.Empty;
        public int DetectedFaceCount { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }
        public int DurationSeconds { get; set; }
        public string ReviewStatus { get; set; } = "PENDING";
        public int? ReviewedBy { get; set; }
        public string? ReviewedByName { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public string? ReviewNote { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class DebateIntegritySummaryResponse
    {
        public int DebateSessionId { get; set; }
        public int TotalMonitoredSeconds { get; set; }
        public int SingleFaceSeconds { get; set; }
        /// <summary>Null when there is insufficient monitoring data (never defaults to 100%).</summary>
        public double? SingleFaceRatio { get; set; }
        public int MultipleFaceEventCount { get; set; }
        public int NoFaceEventCount { get; set; }
        public int TotalAnomalySeconds { get; set; }
        public int CameraUnavailableSeconds { get; set; }
        public bool CanReview { get; set; }
        public List<DebateIntegrityEventResponse> Events { get; set; } = new();
    }
}
