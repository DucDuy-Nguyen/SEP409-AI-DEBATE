using System;
using System.Collections.Generic;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Entities.Debate
{
    public class Topic
    {
        public int TopicId { get; set; }
        public string Title { get; set; } = null!;
        public string? Description { get; set; }
        public string? Category { get; set; }
        public string Difficulty { get; set; } = "Medium";
        // What each side has to do in this debate, written for the topic (null = the generic text of DebateSideGuide)
        public string? ProGuide { get; set; }
        public string? ConGuide { get; set; }
        public int? CreatedBy { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }

        /// <summary>
        /// Null: a topic of the public catalogue. Otherwise the topic belongs to this competition only: never listed,
        /// searched, practised on or matched by title outside it (see TopicRepository / DebateRepository), and seen by
        /// its organizer, judges and admins only until a match starts on it.
        /// </summary>
        public int? CompetitionId { get; set; }
        /// <summary>Optional: the round the organizer meant it for (a hint when preparing a match).</summary>
        public int? RoundNumber { get; set; }
        /// <summary>The organizer confirmed they are responsible for the content (policy), last time they saved it.</summary>
        public DateTime? PolicyAcceptedAt { get; set; }
        public int? PolicyAcceptedBy { get; set; }
        /// <summary>An admin took this competition topic down: it cannot be used for a match, and the organizer cannot undo it.</summary>
        public bool IsBlockedByAdmin { get; set; }
        public string? AdminBlockReason { get; set; }
        public DateTime? AdminBlockedAt { get; set; }
        public int? AdminBlockedBy { get; set; }

        public SystemService.DAL.Entities.Competition.Competition? Competition { get; set; }

        public User? CreatedByUser { get; set; }
        public ICollection<DebateSession> DebateSessions { get; set; } = new List<DebateSession>();
    }
}
