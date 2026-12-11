using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SystemService.BLL.DTOs.Identity
{
    public static class OrganizerVerificationStatuses
    {
        public const string None = "None";
        public const string Unverified = "Unverified";
        public const string Pending = "Pending";
        public const string NeedRevision = "NeedRevision";
        public const string Verified = "Verified";
        public const string Rejected = "Rejected";
        public const string Revoked = "Revoked";
        /// <summary>
        /// An account an organizer created by inviting a judge by email: it may only judge the matches it is assigned
        /// in the competitions it was invited to. Not Verified, so every organizer action (creating competitions,
        /// buying packages, the knowledge base) stays closed. Locked a few days after its last competition ends.
        /// </summary>
        public const string JudgeOnly = "JudgeOnly";

        public static bool IsJudgeOnly(string? status)
            => string.Equals(status, JudgeOnly, StringComparison.OrdinalIgnoreCase);

        public const string JudgeOnlyCannotOrganizeMessage = "Tài khoản giám khảo chỉ dùng để chấm điểm, không tạo giải hay mua gói tổ chức.";

        /// <summary>
        /// Creating a competition and buying an organizer package: an Organizer account whose documents an admin
        /// approved (Verified). Judge accounts and accounts that never sent their documents may not.
        /// </summary>
        public static bool CanOrganize(string? status, IEnumerable<string> roleNames)
            => string.Equals(status, Verified, StringComparison.OrdinalIgnoreCase)
               && roleNames.Any(r => string.Equals(r, "Organizer", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(r, "Lecturer", StringComparison.OrdinalIgnoreCase));

        public static bool IsBlockedFromOrganizerActions(string? status)
        {
            if (string.IsNullOrWhiteSpace(status)) return false;
            // "None" is preserved for non-organizer or legacy in-memory test users; real Organizers are always set to Unverified/Pending/Verified/...
            return !string.Equals(status, Verified, StringComparison.OrdinalIgnoreCase)
                   && !string.Equals(status, None, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsBlockedFromJudgingOverride(string? status, bool canJudgeMatches)
        {
            if (string.IsNullOrWhiteSpace(status) || string.Equals(status, None, StringComparison.OrdinalIgnoreCase))
                return false;
            return !string.Equals(status, Verified, StringComparison.OrdinalIgnoreCase) || !canJudgeMatches;
        }
    }

    public static class OrganizerVerificationDocTypes
    {
        // Tier 1: Organizational Capability Proof (non-sensitive, optional, multi-file)
        public const string OrgCapabilityProof = "ORG_CAPABILITY_PROOF";
        // Legacy / optional specific types kept for backward compatibility
        public const string ClubCert = "CLUB_CERT";
        public const string AuthLetter = "AUTH_LETTER";
        public const string BusinessLicense = "BUSINESS_LICENSE";
        public const string OrgDecision = "ORG_DECISION";
        public const string PastEventProof = "PAST_EVENT_PROOF";

        // Tier 2: Debate Judging Authority
        public const string AdjudicatorCert = "ADJUDICATOR_CERT";
        public const string JudgingTrackRecord = "JUDGING_TRACK_RECORD";
        public const string AcademicCredential = "ACADEMIC_CREDENTIAL";
        public const string JudgePanelDecision = "JUDGE_PANEL_DECISION";

        public static readonly HashSet<string> All = new(StringComparer.OrdinalIgnoreCase)
        {
            OrgCapabilityProof, ClubCert, AuthLetter, BusinessLicense, OrgDecision, PastEventProof,
            AdjudicatorCert, JudgingTrackRecord, AcademicCredential, JudgePanelDecision
        };

        public static readonly HashSet<string> JudgingDocTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            AdjudicatorCert, JudgingTrackRecord, AcademicCredential, JudgePanelDecision
        };

        /// <summary>
        /// Tier 1 does NOT collect sensitive personal ID (CCCD/Passport).
        /// Organizational capability proofs (ORG_CAPABILITY_PROOF) are optional and multi-file.
        /// </summary>
        public static IReadOnlyList<string> RequiredForOrgType(string orgType) => Array.Empty<string>();

        public static string LabelOf(string docType) => docType.ToUpperInvariant() switch
        {
            OrgCapabilityProof => "Minh chứng năng lực tổ chức",
            ClubCert => "Giấy xác nhận hoạt động CLB tranh biện",
            AuthLetter => "Giấy giới thiệu hoặc ủy quyền",
            BusinessLicense => "Giấy phép đăng ký doanh nghiệp",
            OrgDecision => "Quyết định thành lập hoặc tài liệu xác minh tổ chức",
            PastEventProof => "Minh chứng từng tổ chức giải đấu",
            AdjudicatorCert => "Chứng chỉ / Giấy chứng nhận Giám khảo (Adjudicator)",
            JudgingTrackRecord => "Minh chứng kinh nghiệm chấm giải / thành tích tranh biện",
            AcademicCredential => "Thẻ Giảng viên / Giáo viên hoặc xác nhận chuyên môn",
            JudgePanelDecision => "Quyết định thành lập Ban Giám khảo / Hội đồng chuyên môn",
            _ => docType
        };
    }

    public sealed class VerificationDocumentUploadItem
    {
        public string DocType { get; set; } = null!;
        public string FileName { get; set; } = null!;
        public string ContentType { get; set; } = null!;
        public long Length { get; set; }
        public Stream Content { get; set; } = null!;
    }

    public sealed class SubmitOrganizerVerificationRequest
    {
        public string OrganizationType { get; set; } = null!; // Individual | Club | School | Enterprise
        public string? OrganizationName { get; set; }
        public string RepresentativeName { get; set; } = null!;
        public string? RepresentativeRole { get; set; }
        public string ContactPhone { get; set; } = null!;
        public string? OrganizationTaxOrCode { get; set; }
        public string? OfficialLinkUrl { get; set; }
        public bool LegalDeclarationAccepted { get; set; }

        // Tier 2: Judging authority
        public bool RequestJudgingAuthority { get; set; }
        public string? JudgingExperienceSummary { get; set; }
        public bool CodeOfConductAccepted { get; set; }

        public List<VerificationDocumentUploadItem> Documents { get; set; } = new();
    }

    public sealed class OrganizerVerificationDocumentDto
    {
        public long DocumentId { get; set; }
        public string DocType { get; set; } = null!;
        public string DocLabel { get; set; } = null!;
        public string FileName { get; set; } = null!;
        public string ContentType { get; set; } = null!;
        public long FileSizeBytes { get; set; }
        public DateTime UploadedAt { get; set; }
    }

    public sealed class OrganizerVerificationRequestDto
    {
        public long RequestId { get; set; }
        public int UserId { get; set; }
        public string? UserFullName { get; set; }
        public string? UserEmail { get; set; }
        public string OrganizationType { get; set; } = null!;
        public string? OrganizationName { get; set; }
        public string RepresentativeName { get; set; } = null!;
        public string? RepresentativeRole { get; set; }
        public string ContactPhone { get; set; } = null!;
        public string? OrganizationTaxOrCode { get; set; }
        public string? OfficialLinkUrl { get; set; }
        public bool RequestJudgingAuthority { get; set; }
        public string? JudgingExperienceSummary { get; set; }
        public DateTime LegalDeclarationAcceptedAt { get; set; }
        public DateTime? CodeOfConductAcceptedAt { get; set; }
        public string Status { get; set; } = null!;
        public bool ApprovedJudgingAuthority { get; set; }
        public DateTime SubmittedAt { get; set; }
        public int? ReviewedBy { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public string? ReviewNote { get; set; }
        public List<OrganizerVerificationDocumentDto> Documents { get; set; } = new();
    }

    public sealed class MyOrganizerVerificationOverviewResponse
    {
        public string VerificationStatus { get; set; } = null!;
        public DateTime? VerifiedAt { get; set; }
        public bool CanJudgeMatches { get; set; }
        public string? CurrentOrganizationType { get; set; }
        public string? CurrentOrganizationName { get; set; }
        public string? CurrentPhoneNumber { get; set; }
        public bool IsEmailVerified { get; set; }
        public OrganizerVerificationRequestDto? LatestRequest { get; set; }
        public List<OrganizerVerificationRequestDto> History { get; set; } = new();
    }

    public sealed class AdminOrganizerVerificationListResponse
    {
        public List<OrganizerVerificationRequestDto> Items { get; set; } = new();
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int TotalCount { get; set; }
        public int PendingCount { get; set; }
        public int NeedRevisionCount { get; set; }
        public int ApprovedCount { get; set; }
        public int RejectedCount { get; set; }
    }

    public sealed class ApproveOrganizerVerificationRequest
    {
        public bool ApproveJudgingAuthority { get; set; }
        public string? Note { get; set; }
    }

    public sealed class RejectOrReviseVerificationRequest
    {
        public string Note { get; set; } = null!;
    }

    public sealed class RevokeOrganizerVerificationRequest
    {
        public string Reason { get; set; } = null!;
    }

    public sealed class VerificationDocumentStreamResult
    {
        public Stream Stream { get; set; } = null!;
        public string ContentType { get; set; } = null!;
        public string FileName { get; set; } = null!;
    }
}

