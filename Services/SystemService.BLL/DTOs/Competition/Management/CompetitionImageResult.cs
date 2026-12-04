using System;

namespace SystemService.BLL.DTOs.Competition.Management
{
    public class CompetitionImageResult
    {
        public int CompetitionId { get; set; }
        public string? ImageUrl { get; set; }
        public DateTime? ImageUpdatedAt { get; set; }
    }
}
