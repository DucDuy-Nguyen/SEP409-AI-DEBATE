using System;
using System.Collections.Generic;

namespace SystemService.BLL.DTOs.Competition.Review
{
    public class CompetitionDocumentDto
    {
        public long DocumentId { get; set; }
        public string DocumentType { get; set; } = null!;
        public string DocumentTypeLabel { get; set; } = null!;
        public string FileName { get; set; } = null!;
        public string ContentType { get; set; } = null!;
        public long SizeBytes { get; set; }
        public string? Note { get; set; }
        public DateTime UploadedAt { get; set; }
        /// <summary>API path of the file (GET, needs the same JWT).</summary>
        public string DownloadUrl { get; set; } = null!;
        public int? RecipientUserId { get; set; }
        public string? RecipientName { get; set; }
        public string? Achievement { get; set; }
        public string? AchievementLabel { get; set; }
        public bool IsPublished { get; set; }
        public DateTime? PublishedAt { get; set; }
        public int? CompetitionId { get; set; }
        public string? CompetitionTitle { get; set; }
        public string? OrganizerName { get; set; }
        public string? OrganizerLogoUrl { get; set; }
    }

    public class PublishChampionCertificateRequest
    {
        public int? RecipientUserId { get; set; }
        public string? Achievement { get; set; }
    }

    public class DocumentTypeDto
    {
        public string Code { get; set; } = null!;
        public string Label { get; set; } = null!;
        public bool Required { get; set; }
    }

    /// <summary>The review state of one competition, for its organizer and the admins.</summary>
    public class CompetitionReviewResponse
    {
        public int CompetitionId { get; set; }
        public string ApprovalStatus { get; set; } = null!;
        public DateTime? SubmittedAt { get; set; }
        /// <summary>When the admins are expected to have decided (null until submitted).</summary>
        public DateTime? ExpectedReviewBy { get; set; }
        /// <summary>Pending past ExpectedReviewBy.</summary>
        public bool IsOverdue { get; set; }
        /// <summary>The expected decision comes after the planned registration start: registration may open late.</summary>
        public bool MayDelayRegistration { get; set; }
        public int ExpectedWorkingDays { get; set; }
        public string? RequestNote { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public string? ReviewedByName { get; set; }
        /// <summary>The admin's note, or the reason of a rejection.</summary>
        public string? ReviewNote { get; set; }
        /// <summary>The organizer may still add or remove documents and submit (NotSubmitted or Rejected).</summary>
        public bool CanEdit { get; set; }
        public bool CanSubmit { get; set; }
        public List<string> MissingDocumentTypes { get; set; } = new();
        public List<CompetitionDocumentDto> Documents { get; set; } = new();
        public List<DocumentTypeDto> DocumentTypes { get; set; } = new();
        public long MaxDocumentBytes { get; set; }
        public int MaxDocuments { get; set; }
    }

    public class SubmitCompetitionReviewRequest
    {
        /// <summary>Optional message to the admins.</summary>
        public string? Note { get; set; }
    }

    public class CompetitionReviewDecisionRequest
    {
        /// <summary>Optional on approval; required on rejection (the reason shown to the organizer).</summary>
        public string? Note { get; set; }
    }

    /// <summary>One row of the admin review queue.</summary>
    public class AdminCompetitionReviewItem
    {
        public int CompetitionId { get; set; }
        public string Title { get; set; } = null!;
        /// <summary>Cover image (CompetitionImages.UrlOf); null when the organizer has not uploaded one.</summary>
        public string? ImageUrl { get; set; }
        public string CompetitionType { get; set; } = null!;
        public string Status { get; set; } = null!;
        public string ApprovalStatus { get; set; } = null!;
        public int OrganizerId { get; set; }
        public string OrganizerName { get; set; } = null!;
        public string? OrganizerEmail { get; set; }
        public DateTime? SubmittedAt { get; set; }
        public DateTime? ExpectedReviewBy { get; set; }
        public bool IsOverdue { get; set; }
        public DateTime RegistrationStart { get; set; }
        public DateTime StartDate { get; set; }
        public int DocumentCount { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public DateTime? ImageUpdatedAt { get; set; }
    }

    public class AdminCompetitionReviewListResponse
    {
        public List<AdminCompetitionReviewItem> Items { get; set; } = new();
        public int TotalCount { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int PendingCount { get; set; }
        public int OverdueCount { get; set; }
    }

    /// <summary>The competition as the organizer entered it (read-only for admins).</summary>
    public class AdminCompetitionInfo
    {
        public int CompetitionId { get; set; }
        public string Title { get; set; } = null!;
        /// <summary>Cover image (CompetitionImages.UrlOf); null when the organizer has not uploaded one.</summary>
        public string? ImageUrl { get; set; }
        public string? Description { get; set; }
        public string CompetitionType { get; set; } = null!;
        public string Status { get; set; } = null!;
        public string ApprovalStatus { get; set; } = null!;
        public int? FormatId { get; set; }
        public string? FormatName { get; set; }
        public int? MaxParticipants { get; set; }
        public DateTime RegistrationStart { get; set; }
        public DateTime RegistrationEnd { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        public bool IsPublic { get; set; }
        public bool AllowSpectators { get; set; }
        public int ForfeitAfterMinutes { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime? ImageUpdatedAt { get; set; }
    }

    public class AdminOrganizerInfo
    {
        public int UserId { get; set; }
        public string FullName { get; set; } = null!;
        public string? Email { get; set; }
        public string? PhoneNumber { get; set; }
        public string? UserCode { get; set; }
    }

    /// <summary>Everything an admin needs to decide: { competition, organizer, review }.</summary>
    public class AdminCompetitionReviewDetail
    {
        public AdminCompetitionInfo Competition { get; set; } = null!;
        public AdminOrganizerInfo Organizer { get; set; } = null!;
        public CompetitionReviewResponse Review { get; set; } = null!;
    }
}
