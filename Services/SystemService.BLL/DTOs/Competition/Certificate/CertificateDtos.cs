using System;
using System.Collections.Generic;
using SystemService.BLL.DTOs.Competition.Review;

namespace SystemService.BLL.DTOs.Competition.Certificate
{
    public sealed class CertificateDto
    {
        public long Id { get; set; }
        public string CertificateCode { get; set; } = string.Empty;
        public int UserId { get; set; }
        public int TournamentId { get; set; }
        public int OrganizerId { get; set; }
        public int? TeamId { get; set; }

        public string RecipientName { get; set; } = string.Empty;
        public string TournamentName { get; set; } = string.Empty;
        public string OrganizerName { get; set; } = string.Empty;
        public string RepresentativeName { get; set; } = string.Empty;
        public string RepresentativeTitle { get; set; } = "TRƯỞNG BAN TỔ CHỨC";
        public string Achievement { get; set; } = string.Empty;
        public string AchievementLabel { get; set; } = string.Empty;
        public string Citation { get; set; } = string.Empty;
        public string? OrganizerLogoUrl { get; set; }
        public string? SignatureUrl { get; set; }

        public DateTime TournamentStartDate { get; set; }
        public DateTime TournamentEndDate { get; set; }
        public DateTime IssuedAt { get; set; }
        public int IssuedBy { get; set; }
        public string? IssuedByName { get; set; }

        public string Status { get; set; } = "Valid";
        public DateTime? RevokedAt { get; set; }
        public int? RevokedBy { get; set; }
        public string? RevokedByName { get; set; }
        public string? RevocationReason { get; set; }
        public DateTime CreatedAt { get; set; }
        /// <summary>Published supplementary certificate files uploaded by the organizer for this recipient/achievement.</summary>
        public List<CompetitionDocumentDto> CustomAttachments { get; set; } = new();
    }

    /// <summary>Public verification response: zero private personal data (no email, phone, userCode, or IDs).</summary>
    public sealed class PublicCertificateVerificationDto
    {
        /// <summary>"Valid" | "Revoked" | "NotFound"</summary>
        public string VerificationStatus { get; set; } = "NotFound";
        public string? CertificateCode { get; set; }
        public string? RecipientName { get; set; }
        public string? TournamentName { get; set; }
        public string? Achievement { get; set; }
        public string? AchievementLabel { get; set; }
        public DateTime? TournamentStartDate { get; set; }
        public DateTime? TournamentEndDate { get; set; }
        public DateTime? IssuedAt { get; set; }
        public string? OrganizerName { get; set; }
        public string? Status { get; set; }
        public DateTime? RevokedAt { get; set; }
        public string? RevocationReason { get; set; }
    }

    public sealed class EligibleCertificateRecipientDto
    {
        public int UserId { get; set; }
        public int? TeamId { get; set; }
        public string RecipientName { get; set; } = string.Empty;
        public string? TeamName { get; set; }
        public string Achievement { get; set; } = string.Empty;
        public string AchievementLabel { get; set; } = string.Empty;
        public string Citation { get; set; } = string.Empty;
        public bool AlreadyIssued { get; set; }
        public long? ExistingCertificateId { get; set; }
        public string? ExistingCertificateCode { get; set; }
        public int RevokedCount { get; set; }
    }

    public sealed class TournamentCertificatesOverviewDto
    {
        public int TournamentId { get; set; }
        public string TournamentName { get; set; } = string.Empty;
        public string TournamentStatus { get; set; } = string.Empty;
        public bool IsCompleted { get; set; }
        public bool HasConfirmedResults { get; set; }
        public string OrganizerName { get; set; } = string.Empty;
        public string RepresentativeName { get; set; } = string.Empty;
        public DateTime TournamentStartDate { get; set; }
        public DateTime TournamentEndDate { get; set; }
        public List<EligibleCertificateRecipientDto> EligibleRecipients { get; set; } = new();
        public List<CertificateDto> IssuedCertificates { get; set; } = new();
    }

    public sealed class IssueCertificateRequest
    {
        public int TournamentId { get; set; }
        public int UserId { get; set; }
        public string Achievement { get; set; } = string.Empty;
        public string? OrganizerName { get; set; }
        public string? RepresentativeName { get; set; }
        public string? RepresentativeTitle { get; set; }
        public string? OrganizerLogoUrl { get; set; }
        public string? SignatureUrl { get; set; }
    }

    public sealed class BatchIssueItem
    {
        public int UserId { get; set; }
        public string Achievement { get; set; } = string.Empty;
    }

    public sealed class BatchIssueCertificatesRequest
    {
        public int TournamentId { get; set; }
        public List<BatchIssueItem> Items { get; set; } = new();
        public string? OrganizerName { get; set; }
        public string? RepresentativeName { get; set; }
        public string? RepresentativeTitle { get; set; }
        public string? OrganizerLogoUrl { get; set; }
        public string? SignatureUrl { get; set; }
    }

    public sealed class BatchIssueCertificatesResponse
    {
        public List<CertificateDto> Issued { get; set; } = new();
        public int SkippedCount { get; set; }
        public List<string> Errors { get; set; } = new();
    }

    public sealed class RevokeCertificateRequest
    {
        public string Reason { get; set; } = string.Empty;
    }

    public sealed class AdminCertificateListResponse
    {
        public List<CertificateDto> Items { get; set; } = new();
        public int TotalCount { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int ValidCount { get; set; }
        public int RevokedCount { get; set; }
    }
}

