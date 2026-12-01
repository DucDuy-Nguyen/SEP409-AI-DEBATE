namespace SystemService.BLL.DTOs.Competition.Team
{
    /// <summary>A user the captain can invite, found by name or by user id.</summary>
    public class TeamInvitationCandidateResponse
    {
        public int UserId { get; set; }
        public string? UserCode { get; set; }
        public string FullName { get; set; } = null!;
        public string? AvatarUrl { get; set; }
        /// <summary>This team already has a pending invitation or join request for the user.</summary>
        public bool HasPendingRequest { get; set; }
        /// <summary>False while the team is waiting on an invitation (to anyone): the captain must cancel it first.</summary>
        public bool CanInvite { get; set; }
    }
}
