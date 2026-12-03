using System;

namespace SystemService.BLL.DTOs.Competition.Management
{
    public class CreateCompetitionRequest
    {
        public string Title { get; set; } = null!;
        public string? Description { get; set; }
        public string CompetitionType { get; set; } = null!; // INDIVIDUAL or TEAM
        public int? FormatId { get; set; }
        public int? MaxParticipants { get; set; }
        public DateTime RegistrationStart { get; set; }
        public DateTime RegistrationEnd { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public bool IsPublic { get; set; } = true;
        /// <summary>No-show rule in minutes after the scheduled time (1-120, default 10).</summary>
        public int? ForfeitAfterMinutes { get; set; }
        /// <summary>Let spectators watch the match rooms (default true). Off: players, organizer and judges only.</summary>
        public bool AllowSpectators { get; set; } = true;
        /// <summary>Default preparation time of a match in seconds (60-900, default 300): topic reveal to round 1.</summary>
        public int? MatchPrepSeconds { get; set; }
        /// <summary>Default time of one speaker turn in seconds (60-600, default 180).</summary>
        public int? MatchTurnSeconds { get; set; }
        /// <summary>Default preparation before each speaker turn, between and within rounds (0-300 s, default 60).</summary>
        public int? MatchTurnPrepSeconds { get; set; }
        public string? RequestId { get; set; }
    }
}
