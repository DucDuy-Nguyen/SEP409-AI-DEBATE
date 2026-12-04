using System;
using System.Collections.Generic;

namespace SystemService.DAL.Entities.Identity
{
    public class OrganizerVerificationRequest
    {
        public long RequestId { get; set; }
        public int UserId { get; set; }
        public string OrganizationType { get; set; } = null!; // Individual | Club | School | Enterprise
        public string? OrganizationName { get; set; }
        public string RepresentativeName { get; set; } = null!;
        public string? RepresentativeRole { get; set; }
        public string ContactPhone { get; set; } = null!;
        public string? OrganizationTaxOrCode { get; set; }
        public string? OfficialLinkUrl { get; set; }

        // Tier-2 Judging Authority
        public bool RequestJudgingAuthority { get; set; }
        public string? JudgingExperienceSummary { get; set; }
        public DateTime LegalDeclarationAcceptedAt { get; set; }
        public DateTime? CodeOfConductAcceptedAt { get; set; }

        // Review status
        public string Status { get; set; } = "Pending"; // Pending | Approved | NeedRevision | Rejected
        public bool ApprovedJudgingAuthority { get; set; }
        public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
        public int? ReviewedBy { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public string? ReviewNote { get; set; }

        public User User { get; set; } = null!;
        public User? Reviewer { get; set; }
        public ICollection<OrganizerVerificationDocument> Documents { get; set; } = new List<OrganizerVerificationDocument>();
    }

    public class OrganizerVerificationDocument
    {
        public long DocumentId { get; set; }
        public long RequestId { get; set; }
        public string DocType { get; set; } = null!;
        public string FileName { get; set; } = null!;
        public string ContentType { get; set; } = null!;
        public long FileSizeBytes { get; set; }
        public string StorageKey { get; set; } = null!;
        public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

        public OrganizerVerificationRequest Request { get; set; } = null!;
    }
}

