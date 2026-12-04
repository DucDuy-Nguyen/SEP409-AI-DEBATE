using System;
using System.Collections.Generic;

namespace SystemService.BLL.DTOs.Competition.Participation
{
    public class MyCompetitionsQuery
    {
        /// <summary>"active" (taking part now), "history" (ended, eliminated, withdrawn, rejected) or "all" (default).</summary>
        public string? Scope { get; set; }
    }

    /// <summary>A competition the current user entered (individual registration or team), with their matches.</summary>
    public class MyCompetitionDto
    {
        public int CompetitionId { get; set; }
        public string Title { get; set; } = string.Empty;
        /// <summary>Cover image (CompetitionImages.UrlOf); null when the organizer has not uploaded one.</summary>
        public string? ImageUrl { get; set; }
        public string CompetitionType { get; set; } = string.Empty;
        public string CompetitionStatus { get; set; } = string.Empty;
        public DateTime RegistrationEnd { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? CompletedAt { get; set; }

        /// <summary>Registration status (INDIVIDUAL) or team status (TEAM): Pending, Approved, Active, Rejected, Cancelled, Withdrawn...</summary>
        public string EntryStatus { get; set; } = string.Empty;
        public DateTime JoinedAt { get; set; }
        public int? TeamId { get; set; }
        public string? TeamName { get; set; }
        public bool IsCaptain { get; set; }

        /// <summary>
        /// Champion, Eliminated, Active (still in), Pending (awaiting approval), Rejected, Cancelled (entry or competition),
        /// Withdrawn, Completed (competition ended without a recorded result for this user).
        /// </summary>
        public string Result { get; set; } = string.Empty;
        /// <summary>True when it belongs to the history tab (see MyCompetitionsQuery.Scope).</summary>
        public bool IsHistory { get; set; }

        public int MatchesPlayed { get; set; }
        public int Wins { get; set; }
        public int Losses { get; set; }
        /// <summary>Highest round this user reached (0 = no match yet) out of TotalRounds.</summary>
        public int ReachedRound { get; set; }
        public int TotalRounds { get; set; }
        /// <summary>The match to play or being played now, if any.</summary>
        public MyCompetitionMatchDto? CurrentMatch { get; set; }
        public List<MyCompetitionMatchDto> Matches { get; set; } = new();
        public DateTime? ImageUpdatedAt { get; set; }
    }

    public class MyCompetitionMatchDto
    {
        public int MatchId { get; set; }
        public int RoundNumber { get; set; }
        public string RoundName { get; set; } = string.Empty;
        public string Side { get; set; } = string.Empty;
        public string? OpponentName { get; set; }
        public string Status { get; set; } = string.Empty;
        /// <summary>Won, Lost, Bye (advanced without playing) or Pending.</summary>
        public string Outcome { get; set; } = string.Empty;
        public decimal? MyScore { get; set; }
        public decimal? OpponentScore { get; set; }
        public int? DebateSessionId { get; set; }
        /// <summary>Planned time (null = not scheduled yet).</summary>
        public DateTime? ScheduledAt { get; set; }
        /// <summary>FORFEIT when a side lost by no-show / withdrawal (ACCEPT / OVERRIDE / MANUAL_FINALIZE otherwise).</summary>
        public string? DecisionType { get; set; }
        /// <summary>Who is here (Ready matches only); MyCheckedIn = this user checked in.</summary>
        public SystemService.BLL.DTOs.Competition.Tournament.MatchCheckInResponse? CheckIn { get; set; }
        public bool MyCheckedIn { get; set; }
        /// <summary>POST api/competitions/{id}/matches/{matchId}/check-in is open for this user now.</summary>
        public bool CanCheckIn { get; set; }
        public DateTime? CompletedAt { get; set; }
        /// <summary>The official result is published: GET api/competitions/{competitionId}/matches/{matchId}/result.</summary>
        public bool HasResult { get; set; }
    }
}
