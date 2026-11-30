using System;
using System.Collections.Generic;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Entities.Debate;

namespace SystemService.DAL.Entities.Competition
{
    public class Competition
    {
        public int CompetitionId { get; set; }
        public string Title { get; set; } = null!;
        public string? Description { get; set; }
        public int CreatedBy { get; set; }
        public string CompetitionType { get; set; } = null!;
        public int? FormatId { get; set; }
        public int? MaxParticipants { get; set; }
        public DateTime RegistrationStart { get; set; }
        public DateTime RegistrationEnd { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        /// <summary>When the organiser actually started it (StartDate is only the planned time).</summary>
        public DateTime? StartedAt { get; set; }
        /// <summary>When the final was confirmed (EndDate is only the planned time).</summary>
        public DateTime? CompletedAt { get; set; }
        public string Status { get; set; } = "Draft";
        public bool IsPublic { get; set; } = true;
        /// <summary>No-show rule: a side not checked in this many minutes after ScheduledAt forfeits the match.</summary>
        public int ForfeitAfterMinutes { get; set; } = 10;
        /// <summary>Anyone who may see the competition may watch its match rooms (otherwise players and staff only).</summary>
        public bool AllowSpectators { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }

        public User Creator { get; set; } = null!;
        public DebateFormat? Format { get; set; }
        public ICollection<CompetitionRegistration> Registrations { get; set; } = new List<CompetitionRegistration>();
        public ICollection<CompetitionTeam> Teams { get; set; } = new List<CompetitionTeam>();
        public ICollection<CompetitionJudge> Judges { get; set; } = new List<CompetitionJudge>();
        public ICollection<CompetitionRound> Rounds { get; set; } = new List<CompetitionRound>();
        public ICollection<CompetitionMatch> Matches { get; set; } = new List<CompetitionMatch>();
    }
}
