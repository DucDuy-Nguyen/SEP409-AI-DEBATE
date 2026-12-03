using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Certificate;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    public interface ICertificateService
    {
        Task<ApiResponse<TournamentCertificatesOverviewDto>> GetTournamentOverviewAsync(
            int userId, bool isAdmin, int tournamentId, CancellationToken ct = default);

        Task<ApiResponse<CertificateDto>> IssueAsync(
            int actorUserId, bool isAdmin, IssueCertificateRequest request, CancellationToken ct = default);

        Task<ApiResponse<BatchIssueCertificatesResponse>> BatchIssueAsync(
            int actorUserId, bool isAdmin, BatchIssueCertificatesRequest request, CancellationToken ct = default);

        Task<ApiResponse<List<CertificateDto>>> GetMyCertificatesAsync(
            int userId, CancellationToken ct = default);

        Task<ApiResponse<CertificateDto>> GetByIdAsync(
            int userId, bool isAdmin, long id, CancellationToken ct = default);

        Task<ApiResponse<PublicCertificateVerificationDto>> VerifyByCodeAsync(
            string certificateCode, CancellationToken ct = default);

        Task<ApiResponse<CertificateDto>> RevokeAsync(
            int actorUserId, bool isAdmin, long id, RevokeCertificateRequest request, CancellationToken ct = default);

        Task<ApiResponse<AdminCertificateListResponse>> ListForAdminAsync(
            string? search, string? status, int? tournamentId, int page, int pageSize, CancellationToken ct = default);
    }
}

