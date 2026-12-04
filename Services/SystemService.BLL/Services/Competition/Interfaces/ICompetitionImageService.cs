using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Management;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    /// <summary>The cover image of a competition: the organizer sets or removes it, anyone may view it.</summary>
    public interface ICompetitionImageService
    {
        /// <summary>The competition's organizer (creator) only; replaces the current image. PNG, JPEG or WebP, at most 5 MB.</summary>
        Task<ApiResponse<CompetitionImageResponse>> UploadAsync(int userId, int competitionId,
            string? contentType, long length, Stream content, CancellationToken ct = default);

        /// <summary>The organizer, or an admin (moderation).</summary>
        Task<ApiResponse<CompetitionImageResponse>> DeleteAsync(int userId, bool isAdmin, int competitionId, CancellationToken ct = default);

        /// <summary>Not found when the competition has no image or an admin blocked it.</summary>
        Task<ApiResponse<CompetitionImageContent>> OpenAsync(int competitionId, CancellationToken ct = default);
    }
}
