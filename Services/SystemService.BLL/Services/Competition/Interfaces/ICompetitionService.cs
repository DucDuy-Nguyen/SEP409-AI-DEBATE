using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Management;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    public interface ICompetitionService
    {
        Task<ApiResponse<CompetitionResponse>> CreateAsync(int createdByUserId, CreateCompetitionRequest request, CancellationToken cancellationToken = default);
        Task<ApiResponse<CompetitionResponse>> PatchAsync(int competitionId, int currentUserId, PatchCompetitionRequest request, CancellationToken cancellationToken = default);
        /// <summary>A competition not approved yet is "not found" except for its owner, its judges and admins.</summary>
        Task<ApiResponse<CompetitionDetailResponse>> GetByIdAsync(int competitionId, CancellationToken cancellationToken = default,
            int? viewerId = null, bool viewerIsAdmin = false);
        /// <summary>The public list shows approved competitions only; an admin sees every competition.</summary>
        Task<ApiResponse<List<CompetitionListItemResponse>>> GetListAsync(CompetitionQueryRequest query, CancellationToken cancellationToken = default,
            bool viewerIsAdmin = false);
        Task<ApiResponse<object>> OpenRegistrationAsync(int competitionId, int currentUserId, CancellationToken cancellationToken = default);
        Task<ApiResponse<object>> CloseRegistrationAsync(int competitionId, int currentUserId, CancellationToken cancellationToken = default);
        Task<ApiResponse<object>> StartCompetitionAsync(int competitionId, int currentUserId, CancellationToken cancellationToken = default);
        Task<ApiResponse<object>> CompleteCompetitionAsync(int competitionId, int currentUserId, CancellationToken cancellationToken = default);
        Task<ApiResponse<object>> CancelCompetitionAsync(int competitionId, int currentUserId, CancellationToken cancellationToken = default);
        Task<ApiResponse<CompetitionImageResult>> UploadCoverImageAsync(int competitionId, int currentUserId, string fileName, string? contentType, long length, Stream content, CancellationToken cancellationToken = default);
        Task<ApiResponse<(Stream Stream, string ContentType, string FileName)>> OpenCoverImageAsync(int competitionId, CancellationToken cancellationToken = default);
        Task<ApiResponse<CompetitionImageResult>> DeleteCoverImageAsync(int competitionId, int currentUserId, bool isAdmin = false, CancellationToken cancellationToken = default);
    }
}
