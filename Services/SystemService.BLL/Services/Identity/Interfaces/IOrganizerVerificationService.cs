using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Identity;

namespace SystemService.BLL.Services.Identity.Interfaces
{
    public interface IOrganizerVerificationService
    {
        Task<ApiResponse<MyOrganizerVerificationOverviewResponse>> GetMyVerificationAsync(
            int userId, CancellationToken ct = default);

        Task<ApiResponse<OrganizerVerificationRequestDto>> SubmitAsync(
            int userId, SubmitOrganizerVerificationRequest request, CancellationToken ct = default);

        Task<ApiResponse<VerificationDocumentStreamResult>> OpenMyDocumentAsync(
            int userId, long documentId, CancellationToken ct = default);

        Task<ApiResponse<AdminOrganizerVerificationListResponse>> AdminListAsync(
            string? status = null, string? keyword = null, int page = 1, int pageSize = 20, CancellationToken ct = default);

        Task<ApiResponse<OrganizerVerificationRequestDto>> AdminGetDetailAsync(
            long requestId, CancellationToken ct = default);

        Task<ApiResponse<VerificationDocumentStreamResult>> AdminOpenDocumentAsync(
            long requestId, long documentId, CancellationToken ct = default);

        Task<ApiResponse<OrganizerVerificationRequestDto>> AdminApproveAsync(
            int adminUserId, long requestId, ApproveOrganizerVerificationRequest request, CancellationToken ct = default);

        Task<ApiResponse<OrganizerVerificationRequestDto>> AdminRequestRevisionAsync(
            int adminUserId, long requestId, RejectOrReviseVerificationRequest request, CancellationToken ct = default);

        Task<ApiResponse<OrganizerVerificationRequestDto>> AdminRejectAsync(
            int adminUserId, long requestId, RejectOrReviseVerificationRequest request, CancellationToken ct = default);

        Task<ApiResponse<object>> AdminRevokeUserAsync(
            int adminUserId, int targetUserId, RevokeOrganizerVerificationRequest request, CancellationToken ct = default);
    }
}

