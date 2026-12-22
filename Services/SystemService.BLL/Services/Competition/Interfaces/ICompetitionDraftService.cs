using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Management;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    public interface ICompetitionDraftService
    {
        /// <summary>
        /// Deletes a draft the organizer never got approved: Status "Draft" and ApprovalStatus NotSubmitted or Rejected.
        /// Its judges, topics, criteria weights, documents and image go with it, and the organizer right spent on it is refunded.
        /// </summary>
        Task<ApiResponse<DeleteDraftCompetitionResponse>> DeleteDraftAsync(int userId, int competitionId, CancellationToken ct = default);
    }
}
