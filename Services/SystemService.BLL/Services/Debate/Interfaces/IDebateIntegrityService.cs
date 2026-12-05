using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Debate;

namespace SystemService.BLL.Services.Debate.Interfaces
{
    public interface IDebateIntegrityService
    {
        Task<ApiResponse<DebateIntegrityEventResponse>> RecordEventAsync(
            int sessionId,
            int userId,
            RecordIntegrityEventRequest request,
            CancellationToken cancellationToken = default);

        Task<ApiResponse<DebateIntegritySummaryResponse>> GetSessionSummaryAsync(
            int sessionId,
            int userId,
            bool isAdmin,
            CancellationToken cancellationToken = default);

        Task<ApiResponse<DebateIntegrityEventResponse>> ReviewEventAsync(
            int sessionId,
            long eventId,
            int reviewerUserId,
            bool isAdmin,
            ReviewIntegrityEventRequest request,
            CancellationToken cancellationToken = default);
    }
}
