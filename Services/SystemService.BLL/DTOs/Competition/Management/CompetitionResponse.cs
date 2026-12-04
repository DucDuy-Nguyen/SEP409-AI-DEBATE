using System;

namespace SystemService.BLL.DTOs.Competition.Management
{
    public class CompetitionResponse
    {
        public int CompetitionId { get; set; }
        public string Title { get; set; } = null!;
        /// <summary>Cover image (CompetitionImages.UrlOf); null when the organizer has not uploaded one.</summary>
        public string? ImageUrl { get; set; }
        public string? Description { get; set; }
        public int CreatedBy { get; set; }
        public string CompetitionType { get; set; } = null!;
        public int? FormatId { get; set; }
        public int? MaxParticipants { get; set; }
        public DateTime RegistrationStart { get; set; }
        public DateTime RegistrationEnd { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public string Status { get; set; } = null!;
        /// <summary>Admin review: NotSubmitted, Pending, Approved or Rejected. Registration opens only when Approved.</summary>
        public string ApprovalStatus { get; set; } = null!;
        /// <summary>When the admins are expected to decide (set on submission).</summary>
        public DateTime? ExpectedReviewBy { get; set; }
        /// <summary>Hidden by an admin: not in the public lists.</summary>
        public bool IsHidden { get; set; }
        /// <summary>Blocked by an admin: hidden and frozen. BlockReason says why.</summary>
        public bool IsBlocked { get; set; }
        public string? BlockReason { get; set; }
        public bool IsPublic { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        /// <summary>No-show rule: minutes after a match's scheduled time before an absent side forfeits.</summary>
        public int ForfeitAfterMinutes { get; set; }
        /// <summary>Spectators may watch the match rooms.</summary>
        public bool AllowSpectators { get; set; }
        /// <summary>Default preparation time of a match (seconds, topic reveal to round 1); a match may override it.</summary>
        public int MatchPrepSeconds { get; set; }
        /// <summary>Default time of one speaker turn (seconds); a match may override it.</summary>
        public int MatchTurnSeconds { get; set; }
        /// <summary>Default preparation before each speaker turn (seconds); a match may override it.</summary>
        public int MatchTurnPrepSeconds { get; set; }
        /// <summary>Actual start (null until the organiser starts it). StartDate is the planned start.</summary>
        public DateTime? StartedAt { get; set; }
        /// <summary>Actual end (null until the final is confirmed). EndDate is the planned end.</summary>
        public DateTime? CompletedAt { get; set; }
        public string? Scale { get; set; }
        public string? ConsumedEntitlementType { get; set; }
        public int? ConsumedUses { get; set; }
        public int? RemainingUses { get; set; }
        public DateTime? ImageUpdatedAt { get; set; }
        public long CreditsCharged { get; set; }
        public long? RemainingCredits { get; set; }
    }
}
