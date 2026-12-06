using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Review;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    /// <summary>
    /// The admin review of a competition: the organizer attaches documents and submits; an admin approves or rejects.
    /// Registration opens only once approved (CompetitionService.OpenRegistrationAsync).
    /// </summary>
    public interface ICompetitionReviewService
    {
        // Organizer (the competition's creator); admins may read
        Task<ApiResponse<CompetitionReviewResponse>> GetReviewAsync(int userId, bool isAdmin, int competitionId, CancellationToken ct = default);
        Task<ApiResponse<CompetitionDocumentDto>> UploadDocumentAsync(int userId, int competitionId, string? documentType, string? note,
            string? fileName, string? contentType, long length, Stream content, CancellationToken ct = default);
        Task<ApiResponse<object>> DeleteDocumentAsync(int userId, int competitionId, long documentId, CancellationToken ct = default);
        Task<ApiResponse<DocumentContent>> OpenDocumentAsync(int userId, bool isAdmin, int competitionId, long documentId, CancellationToken ct = default);
        Task<ApiResponse<CompetitionReviewResponse>> SubmitAsync(int userId, int competitionId, SubmitCompetitionReviewRequest request, CancellationToken ct = default);
        /// <summary>Takes a pending submission back (to fix it before the admins decide).</summary>
        Task<ApiResponse<CompetitionReviewResponse>> WithdrawAsync(int userId, int competitionId, CancellationToken ct = default);

        // Admin
        Task<ApiResponse<AdminCompetitionReviewListResponse>> ListForAdminAsync(string? approvalStatus, string? keyword, int page, int pageSize, CancellationToken ct = default);
        Task<ApiResponse<AdminCompetitionReviewDetail>> GetForAdminAsync(int competitionId, CancellationToken ct = default);
        Task<ApiResponse<CompetitionReviewResponse>> ApproveAsync(int adminId, int competitionId, CompetitionReviewDecisionRequest request, CancellationToken ct = default);
        Task<ApiResponse<CompetitionReviewResponse>> RejectAsync(int adminId, int competitionId, CompetitionReviewDecisionRequest request, CancellationToken ct = default);

        // Champion / supplementary certificates (uploaded by the organizer once the competition is completed)
        Task<ApiResponse<System.Collections.Generic.List<CompetitionDocumentDto>>> GetChampionCertificatesAsync(int userId, bool isAdmin, int competitionId, CancellationToken ct = default);
        Task<ApiResponse<CompetitionDocumentDto>> UploadChampionCertificateAsync(int userId, int competitionId, string? note,
            string? fileName, string? contentType, long length, Stream content, CancellationToken ct = default,
            int? recipientUserId = null, string? achievement = null);
        Task<ApiResponse<CompetitionDocumentDto>> PublishChampionCertificateAsync(int userId, int competitionId, long documentId,
            PublishChampionCertificateRequest? request = null, CancellationToken ct = default);
        Task<ApiResponse<System.Collections.Generic.List<CompetitionDocumentDto>>> GetMyPublishedCustomCertificatesAsync(int userId, CancellationToken ct = default);
        Task<ApiResponse<object>> DeleteChampionCertificateAsync(int userId, int competitionId, long documentId, CancellationToken ct = default);
        Task<ApiResponse<DocumentContent>> OpenChampionCertificateAsync(int userId, bool isAdmin, int competitionId, long documentId, CancellationToken ct = default);
    }

    public sealed record DocumentContent(Stream Stream, string ContentType, string FileName);
}
