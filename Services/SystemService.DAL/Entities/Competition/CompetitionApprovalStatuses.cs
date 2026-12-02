namespace SystemService.DAL.Entities.Competition
{
    /// <summary>
    /// The admin review of a competition, kept apart from Competition.Status (the competition's own life cycle).
    /// Registration opens only once the competition is Approved.
    /// </summary>
    public static class CompetitionApprovalStatuses
    {
        /// <summary>Created, documents may still be added; not yet sent to the admins.</summary>
        public const string NotSubmitted = "NotSubmitted";
        /// <summary>Sent to the admins; the competition and its documents are locked until they decide.</summary>
        public const string Pending = "Pending";
        public const string Approved = "Approved";
        /// <summary>Refused with a reason; the organizer may fix it and submit again.</summary>
        public const string Rejected = "Rejected";
    }
}
