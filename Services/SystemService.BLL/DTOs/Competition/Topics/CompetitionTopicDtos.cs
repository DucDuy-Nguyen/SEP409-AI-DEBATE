using System;
using System.Collections.Generic;

namespace SystemService.BLL.DTOs.Competition.Topics
{
    public class CompetitionTopicDto
    {
        public int TopicId { get; set; }
        public string Title { get; set; } = null!;
        public string? Description { get; set; }
        public string? ProGuide { get; set; }
        public string? ConGuide { get; set; }
        public string Difficulty { get; set; } = null!;
        public string? Category { get; set; }
        /// <summary>The round the organizer meant it for (null: any round).</summary>
        public int? RoundNumber { get; set; }
        /// <summary>Matches already played or prepared on it. A used topic is locked (no edit, no delete).</summary>
        public int UsedInMatches { get; set; }
        public bool IsLocked { get; set; }
        public bool IsBlockedByAdmin { get; set; }
        /// <summary>For the organizer side and admins.</summary>
        public string? AdminBlockReason { get; set; }
        /// <summary>Usable for a new match: not blocked by an admin.</summary>
        public bool IsUsable { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime? PolicyAcceptedAt { get; set; }
    }

    public class CompetitionTopicListResponse
    {
        public int CompetitionId { get; set; }
        /// <summary>The organizer may add, edit and delete topics now (approved, not blocked, not finished).</summary>
        public bool CanManage { get; set; }
        /// <summary>Why CanManage is false, in Vietnamese.</summary>
        public string? ManageBlockedReason { get; set; }
        public int MaxTopics { get; set; }
        public string PolicyText { get; set; } = null!;
        public List<CompetitionTopicDto> Topics { get; set; } = new();
    }

    public class SaveCompetitionTopicRequest
    {
        public string Title { get; set; } = null!;
        public string? Description { get; set; }
        public string? ProGuide { get; set; }
        public string? ConGuide { get; set; }
        /// <summary>Easy, Medium (default) or Hard.</summary>
        public string? Difficulty { get; set; }
        public string? Category { get; set; }
        public int? RoundNumber { get; set; }
        /// <summary>Must be true: the organizer confirms they are responsible for the content.</summary>
        public bool AcceptPolicy { get; set; }
    }

    public class BlockTopicRequest
    {
        public string? Reason { get; set; }
    }
}
