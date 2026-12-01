namespace SystemService.DAL.Entities.Competition
{
    /// <summary>
    /// Life of a team in a TEAM (2v2) competition:
    /// Forming (captain invites a teammate) -> Pending (captain submitted the registration, roster full)
    /// -> Active (approved by the organizer, plays in the bracket) or Rejected (captain may fix and submit again).
    /// Withdrawn: the captain pulled the team out. Removed: the organizer took the team out of the competition.
    /// </summary>
    public static class CompetitionTeamStatuses
    {
        public const string Forming = "Forming";
        public const string Pending = "Pending";
        public const string Active = "Active";
        public const string Rejected = "Rejected";
        public const string Withdrawn = "Withdrawn";
        public const string Removed = "Removed";

        /// <summary>The team still holds its captain and member: a user may be in only one such team per competition.</summary>
        public static readonly string[] Holding = { Forming, Pending, Active, Rejected };

        /// <summary>The roster may change (invite, accept, leave, remove): not while the registration is under review or approved.</summary>
        public static readonly string[] Editable = { Forming, Rejected };
    }
}
