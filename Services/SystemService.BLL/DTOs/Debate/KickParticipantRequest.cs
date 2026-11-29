namespace SystemService.BLL.DTOs.Debate
{
    public class KickParticipantRequest
    {
        public int TargetUserId { get; set; }
        public string Reason { get; set; } = string.Empty;
    }
}

