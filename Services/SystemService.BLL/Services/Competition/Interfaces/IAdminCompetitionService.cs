using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Admin;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    /// <summary>Admin view and moderation of competitions (read, hide, block). No edit: the organizer owns the content.</summary>
    public interface IAdminCompetitionService
    {
        Task<ApiResponse<AdminCompetitionListResponse>> ListAsync(AdminCompetitionQuery query, CancellationToken ct = default);
        Task<ApiResponse<AdminCompetitionDetail>> GetAsync(int competitionId, CancellationToken ct = default);
        Task<ApiResponse<AdminModerationInfo>> BlockAsync(int adminId, int competitionId, string? reason, CancellationToken ct = default);
        Task<ApiResponse<AdminModerationInfo>> UnblockAsync(int adminId, int competitionId, CancellationToken ct = default);
        Task<ApiResponse<AdminModerationInfo>> HideAsync(int adminId, int competitionId, string? reason, CancellationToken ct = default);
        Task<ApiResponse<AdminModerationInfo>> UnhideAsync(int adminId, int competitionId, CancellationToken ct = default);
    }

    public sealed class AdminCompetitionQuery
    {
        public string? Keyword { get; set; }
        /// <summary>Competition status: Draft, OpenRegistration, RegistrationClosed, Ongoing, Completed, Cancelled.</summary>
        public string? Status { get; set; }
        public string? ApprovalStatus { get; set; }
        /// <summary>INDIVIDUAL or TEAM.</summary>
        public string? CompetitionType { get; set; }
        /// <summary>all (default), visible, hidden or blocked.</summary>
        public string? Visibility { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 20;
    }
}
