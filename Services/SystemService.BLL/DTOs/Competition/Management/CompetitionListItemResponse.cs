using System;

namespace SystemService.BLL.DTOs.Competition.Management
{
    public class CompetitionListItemResponse
    {
        public int CompetitionId { get; set; }
        public string Title { get; set; } = null!;
        /// <summary>Cover image (CompetitionImages.UrlOf); null when the organizer has not uploaded one.</summary>
        public string? ImageUrl { get; set; }
        public string CompetitionType { get; set; } = null!;
        public DateTime RegistrationStart { get; set; }
        public DateTime RegistrationEnd { get; set; }
        public DateTime StartDate { get; set; }
        public string Status { get; set; } = null!;
        public bool IsPublic { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        /// <summary>Admin review: NotSubmitted, Pending, Approved or Rejected (others only ever see Approved).</summary>
        public string ApprovalStatus { get; set; } = null!;
        public DateTime? ExpectedReviewBy { get; set; }
        public bool IsHidden { get; set; }
        public bool IsBlocked { get; set; }
        public DateTime? ImageUpdatedAt { get; set; }
    }
}
