using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Identity.Admin;

namespace SystemService.BLL.Services.Identity.Interfaces
{
    public interface IAuditMonitoringService
    {
        Task RecordAuditAsync(
            int? actorUserId,
            string? actorEmail,
            string? actorRole,
            string action,
            string entityType,
            string entityId,
            string summary,
            object? details = null,
            bool saveChanges = true,
            CancellationToken cancellationToken = default);

        Task RecordMonitoringEventAsync(
            string source,
            string eventType,
            string errorCode,
            int? httpStatus,
            string? correlationId,
            string message,
            CancellationToken cancellationToken = default);

        Task<ApiResponse<PagedResult<AuditLogItemDto>>> GetAuditLogsAsync(
            int pageNumber = 1,
            int pageSize = 20,
            string? action = null,
            CancellationToken cancellationToken = default);

        Task<ApiResponse<PagedResult<MonitoringEventItemDto>>> GetMonitoringEventsAsync(
            int pageNumber = 1,
            int pageSize = 20,
            string? source = null,
            CancellationToken cancellationToken = default);
    }
}
