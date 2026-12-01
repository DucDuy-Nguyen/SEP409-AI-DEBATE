namespace SystemService.BLL.DTOs.Competition.Team
{
    public class SendTeamInvitationRequest
    {
        /// <summary>The user to invite; may be left out when UserCode is given.</summary>
        public int UserId { get; set; }
        /// <summary>The user's public id (e.g. "k7m2p"); used when present.</summary>
        public string? UserCode { get; set; }
    }
}
