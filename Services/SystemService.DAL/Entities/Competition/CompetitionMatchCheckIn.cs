using System;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Entities.Competition
{
    /// <summary>A player said "I am here" for a match. A side is ready when all its players checked in.</summary>
    public class CompetitionMatchCheckIn
    {
        public long CheckInId { get; set; }
        public int CompetitionMatchId { get; set; }
        public int UserId { get; set; }
        public DateTime CheckedInAt { get; set; } = DateTime.UtcNow;

        public CompetitionMatch Match { get; set; } = null!;
        public User User { get; set; } = null!;
    }
}
