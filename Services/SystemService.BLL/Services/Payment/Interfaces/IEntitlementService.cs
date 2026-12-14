using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Payment;

namespace SystemService.BLL.Services.Payment.Interfaces
{
    public interface IEntitlementService
    {
        Task<ApiResponse<DebatePassesSummaryResponse>> GetMyDebatePassesAsync(int userId, CancellationToken cancellationToken = default);
        Task<ApiResponse<OrganizerEntitlementsSummaryResponse>> GetMyOrganizerEntitlementsAsync(int userId, CancellationToken cancellationToken = default);
        Task<ApiResponse<List<PackageUsageHistoryItemDto>>> GetMyUsageHistoryAsync(int userId, int page = 1, int pageSize = 20, string? usageType = null, CancellationToken cancellationToken = default);

        Task<int> GetAvailableDebatePassCountAsync(int userId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Atomically consumes 1 AI Debate Pass for the given DebateSession inside the caller's active DB transaction (if any).
        /// Idempotent per DebateSession: if already consumed for this session, succeeds without consuming another pass.
        /// </summary>
        Task<ApiResponse<EntitlementConsumptionResult>> ConsumeDebatePassAsync(int userId, int debateSessionId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Atomically refunds 1 AI Debate Pass previously consumed for the given DebateSession.
        /// Idempotent: if already refunded or never consumed, no-op.
        /// </summary>
        Task<ApiResponse<int>> RefundDebatePassAsync(int userId, int debateSessionId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Atomically consumes 1 Debate Pass for a specific participant in a P2P (1v1/2v2) DebateSession.
        /// Idempotent per DebateParticipant (ReferenceType = DebateParticipant, ReferenceId = participantId).
        /// </summary>
        Task<ApiResponse<EntitlementConsumptionResult>> ConsumeParticipantDebatePassAsync(int userId, int participantId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Atomically refunds 1 Debate Pass previously consumed for a specific participant in a P2P DebateSession.
        /// Idempotent: if already refunded or never consumed, no-op.
        /// </summary>
        Task<ApiResponse<int>> RefundParticipantDebatePassAsync(int userId, int participantId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Atomically consumes 1 Organizer right matching the required competition scale (or larger if exact scale unavailable)
        /// inside the caller's active DB transaction. Idempotent per Competition.
        /// </summary>
        Task<ApiResponse<EntitlementConsumptionResult>> ConsumeOrganizerRightAsync(int userId, string requiredScale, int competitionId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Atomically refunds 1 Organizer right previously consumed for the given Competition.
        /// </summary>
        Task<ApiResponse<int>> RefundOrganizerRightAsync(int userId, int competitionId, CancellationToken cancellationToken = default);

        Task<ApiResponse<AdminEntitlementGrantResponse>> AdminGrantDebatePassesAsync(int adminUserId, AdminGrantDebatePassesRequest request, CancellationToken cancellationToken = default);
        Task<ApiResponse<List<AdminEntitlementGrantResponse>>> GetAdminGrantsAsync(int? targetUserId = null, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default);

        /// <summary>
        /// Idempotently grants welcome AI Debate passes to a user (at most once per user via GrantSource = WELCOME_BONUS).
        /// </summary>
        Task<bool> GrantWelcomeDebatePassesAsync(int userId, int passCount = 5, CancellationToken cancellationToken = default);
    }

    public class EntitlementConsumptionResult
    {
        public long UsageId { get; set; }
        public long EntitlementId { get; set; }
        public int RemainingUsesOnEntitlement { get; set; }
        public int TotalRemainingUsesForType { get; set; }
        public string? ConsumedScale { get; set; }
        public bool AlreadyConsumed { get; set; }
    }
}
