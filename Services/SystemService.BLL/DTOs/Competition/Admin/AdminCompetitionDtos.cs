using System;
using System.Collections.Generic;
using SystemService.BLL.DTOs.Competition.Review;

namespace SystemService.BLL.DTOs.Competition.Admin
{
    /// <summary>One row of the admin competition list (every competition, whatever its review or visibility).</summary>
    public class AdminCompetitionItem
    {
        public int CompetitionId { get; set; }
        public string Title { get; set; } = null!;
        /// <summary>Cover image (CompetitionImages.UrlOf); null when the organizer has not uploaded one.</summary>
        public string? ImageUrl { get; set; }
        public string CompetitionType { get; set; } = null!;
        public string Status { get; set; } = null!;
        public string ApprovalStatus { get; set; } = null!;
        public DateTime? ExpectedReviewBy { get; set; }
        public bool IsPublic { get; set; }
        public bool IsHidden { get; set; }
        public bool IsBlocked { get; set; }
        public int OrganizerId { get; set; }
        public string OrganizerName { get; set; } = null!;
        public string? OrganizerEmail { get; set; }
        public DateTime RegistrationStart { get; set; }
        public DateTime RegistrationEnd { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime CreatedAt { get; set; }
        /// <summary>Approved registrations (INDIVIDUAL) or active teams (TEAM).</summary>
        public int Participants { get; set; }
        public int? MaxParticipants { get; set; }
        public DateTime? ImageUpdatedAt { get; set; }
    }

    public class AdminCompetitionListResponse
    {
        public List<AdminCompetitionItem> Items { get; set; } = new();
        public int TotalCount { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int HiddenCount { get; set; }
        public int BlockedCount { get; set; }
        public int PendingReviewCount { get; set; }
    }

    public class AdminModerationInfo
    {
        public bool IsHidden { get; set; }
        public DateTime? HiddenAt { get; set; }
        public string? HiddenByName { get; set; }
        public string? HiddenReason { get; set; }
        public bool IsBlocked { get; set; }
        public DateTime? BlockedAt { get; set; }
        public string? BlockedByName { get; set; }
        public string? BlockReason { get; set; }
    }

    public class AdminParticipantRow
    {
        public int UserId { get; set; }
        public string FullName { get; set; } = null!;
        public string? Email { get; set; }
        public string Status { get; set; } = null!;
        public DateTime RegisteredAt { get; set; }
    }

    public class AdminTeamRow
    {
        public int TeamId { get; set; }
        public string TeamName { get; set; } = null!;
        public string Status { get; set; } = null!;
        public string CaptainName { get; set; } = null!;
        public List<string> MemberNames { get; set; } = new();
    }

    public class AdminJudgeRow
    {
        public int UserId { get; set; }
        public string FullName { get; set; } = null!;
        public string? Email { get; set; }
    }

    /// <summary>Read-only view of one competition for an admin: what was entered, its review, moderation and people.</summary>
    public class AdminCompetitionDetail
    {
        /// <summary>Same three parts as the review detail: the competition, its organizer, the review with its documents.</summary>
        public AdminCompetitionInfo Competition { get; set; } = null!;
        public AdminOrganizerInfo Organizer { get; set; } = null!;
        public CompetitionReviewResponse Review { get; set; } = null!;
        public AdminModerationInfo Moderation { get; set; } = null!;
        public List<AdminParticipantRow> Registrations { get; set; } = new();
        public List<AdminTeamRow> Teams { get; set; } = new();
        public List<AdminJudgeRow> Judges { get; set; } = new();
        public int RoundCount { get; set; }
        /// <summary>Match count per status (Scheduled, Ready, Ongoing, Evaluating, Completed…).</summary>
        public Dictionary<string, int> MatchesByStatus { get; set; } = new();
    }

    public class AdminModerationRequest
    {
        /// <summary>Required to block (shown to the organizer); optional to hide.</summary>
        public string? Reason { get; set; }
    }
}
