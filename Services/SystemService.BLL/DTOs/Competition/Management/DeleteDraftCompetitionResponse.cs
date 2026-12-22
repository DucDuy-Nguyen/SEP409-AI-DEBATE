namespace SystemService.BLL.DTOs.Competition.Management
{
    public sealed class DeleteDraftCompetitionResponse
    {
        public int CompetitionId { get; set; }
        /// <summary>Organizer rights given back (0 when none had been spent on the draft).</summary>
        public int RefundedRights { get; set; }
    }
}
