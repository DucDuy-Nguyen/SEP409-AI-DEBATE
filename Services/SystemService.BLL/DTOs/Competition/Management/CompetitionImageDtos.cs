using System;
using System.IO;

namespace SystemService.BLL.DTOs.Competition.Management
{
    public class CompetitionImageResponse
    {
        public int CompetitionId { get; set; }
        /// <summary>Null after the image is removed.</summary>
        public string? ImageUrl { get; set; }
        public DateTime? ImageUpdatedAt { get; set; }
    }

    /// <summary>The stored image, for GET api/competitions/{id}/image. The caller disposes the stream.</summary>
    public sealed class CompetitionImageContent
    {
        public Stream Stream { get; init; } = null!;
        public string ContentType { get; init; } = null!;
    }
}
