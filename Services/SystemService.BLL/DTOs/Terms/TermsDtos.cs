using System;

namespace SystemService.BLL.DTOs.Terms
{
    public class TermsDocumentDto
    {
        /// <summary>PARTICIPANT or ORGANIZER.</summary>
        public string Type { get; set; } = null!;
        public string Version { get; set; } = null!;
        public DateTime EffectiveDate { get; set; }
        public string Title { get; set; } = null!;
        /// <summary>Markdown (headings, lists, one table).</summary>
        public string Content { get; set; } = null!;
    }

    public class TermsAcceptanceStatus
    {
        public string Type { get; set; } = null!;
        public string CurrentVersion { get; set; } = null!;
        /// <summary>The newest version this user agreed to (null: never).</summary>
        public string? AcceptedVersion { get; set; }
        public DateTime? AcceptedAt { get; set; }
        /// <summary>The user must (re)read and agree before the guarded actions.</summary>
        public bool NeedsAcceptance { get; set; }
    }

    public class MyTermsStatusResponse
    {
        public TermsAcceptanceStatus Participant { get; set; } = null!;
        public TermsAcceptanceStatus Organizer { get; set; } = null!;
    }

    public class AcceptTermsRequest
    {
        /// <summary>The version the user read (from GET /api/terms/{type}); must be the current one.</summary>
        public string? Version { get; set; }
        /// <summary>Participant terms: the competition being entered (required). Organizer terms: leave empty.</summary>
        public int? CompetitionId { get; set; }
    }

    public class AcceptTermsResponse
    {
        public string Type { get; set; } = null!;
        public string Version { get; set; } = null!;
        public int? CompetitionId { get; set; }
        public DateTime AcceptedAt { get; set; }
    }
}
