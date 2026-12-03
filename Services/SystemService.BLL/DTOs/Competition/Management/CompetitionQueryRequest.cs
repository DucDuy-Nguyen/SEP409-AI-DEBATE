namespace SystemService.BLL.DTOs.Competition.Management
{
    public class CompetitionQueryRequest
    {
        public string? Status { get; set; }
        public string? CompetitionType { get; set; }
        public bool? IsPublic { get; set; }
        public string? Keyword { get; set; }

        /// <summary>
        /// current = upcoming and ongoing (Draft, OpenRegistration, RegistrationClosed, Ongoing); past = Completed, Cancelled;
        /// all. Ignored when Status is given. Default: current, except for admins and organizers (all).
        /// </summary>
        public string? Scope { get; set; }
    }
}
