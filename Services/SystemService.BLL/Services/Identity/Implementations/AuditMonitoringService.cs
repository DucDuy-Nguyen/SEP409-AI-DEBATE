using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Identity.Admin;
using SystemService.BLL.Services.Identity.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Admin;

namespace SystemService.BLL.Services.Identity.Implementations
{
    public class AuditMonitoringService : IAuditMonitoringService
    {
        private readonly SystemDbContext _db;

        public AuditMonitoringService(SystemDbContext db)
        {
            _db = db;
        }

        public async Task RecordAuditAsync(
            int? actorUserId,
            string? actorEmail,
            string? actorRole,
            string action,
            string entityType,
            string entityId,
            string summary,
            object? details = null,
            bool saveChanges = true,
            CancellationToken cancellationToken = default)
        {
            var entry = new AuditLog
            {
                ActorUserId = actorUserId,
                ActorEmail = Truncate(actorEmail, 255),
                ActorRole = Truncate(actorRole, 100),
                Action = Truncate(action, 80) ?? "UNKNOWN",
                EntityType = Truncate(entityType, 80) ?? "Unknown",
                EntityId = Truncate(entityId, 100) ?? string.Empty,
                Summary = Truncate(summary, 500) ?? string.Empty,
                DetailsJson = details == null ? null : JsonSerializer.Serialize(details),
                CreatedAt = DateTime.UtcNow
            };

            await _db.AuditLogs.AddAsync(entry, cancellationToken);
            if (saveChanges)
            {
                await _db.SaveChangesAsync(cancellationToken);
            }
        }

        public async Task RecordMonitoringEventAsync(
            string source,
            string eventType,
            string errorCode,
            int? httpStatus,
            string? correlationId,
            string message,
            CancellationToken cancellationToken = default)
        {
            var entry = new MonitoringEvent
            {
                Source = Truncate(source, 50) ?? "SYSTEM",
                EventType = Truncate(eventType, 80) ?? "ERROR",
                ErrorCode = Truncate(errorCode, 80) ?? "UNKNOWN_ERROR",
                HttpStatus = httpStatus,
                CorrelationId = Truncate(correlationId, 100),
                Message = Truncate(message, 300) ?? "Operational error recorded.",
                CreatedAt = DateTime.UtcNow
            };

            await _db.MonitoringEvents.AddAsync(entry, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
        }

        public async Task<ApiResponse<PagedResult<AuditLogItemDto>>> GetAuditLogsAsync(
            int pageNumber = 1,
            int pageSize = 20,
            string? action = null,
            CancellationToken cancellationToken = default)
        {
            var page = pageNumber < 1 ? 1 : pageNumber;
            var size = pageSize < 1 ? 20 : (pageSize > 100 ? 100 : pageSize);

            var query = _db.AuditLogs.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(action))
            {
                var trimmedAction = action.Trim();
                query = query.Where(a => a.Action == trimmedAction);
            }

            var totalCount = await query.CountAsync(cancellationToken);
            var items = await query
                .OrderByDescending(a => a.CreatedAt)
                .ThenByDescending(a => a.AuditLogId)
                .Skip((page - 1) * size)
                .Take(size)
                .Select(a => new AuditLogItemDto
                {
                    AuditLogId = a.AuditLogId,
                    ActorUserId = a.ActorUserId,
                    ActorEmail = a.ActorEmail,
                    ActorRole = a.ActorRole,
                    Action = a.Action,
                    EntityType = a.EntityType,
                    EntityId = a.EntityId,
                    Summary = a.Summary,
                    DetailsJson = a.DetailsJson,
                    CreatedAt = a.CreatedAt
                })
                .ToListAsync(cancellationToken);

            var result = new PagedResult<AuditLogItemDto>
            {
                Items = items,
                TotalCount = totalCount,
                PageNumber = page,
                PageSize = size
            };
            return ApiResponse<PagedResult<AuditLogItemDto>>.SuccessResponse(result);
        }

        public async Task<ApiResponse<PagedResult<MonitoringEventItemDto>>> GetMonitoringEventsAsync(
            int pageNumber = 1,
            int pageSize = 20,
            string? source = null,
            CancellationToken cancellationToken = default)
        {
            var page = pageNumber < 1 ? 1 : pageNumber;
            var size = pageSize < 1 ? 20 : (pageSize > 100 ? 100 : pageSize);

            var query = _db.MonitoringEvents.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(source))
            {
                var trimmedSource = source.Trim();
                query = query.Where(m => m.Source == trimmedSource);
            }

            var totalCount = await query.CountAsync(cancellationToken);
            var items = await query
                .OrderByDescending(m => m.CreatedAt)
                .ThenByDescending(m => m.MonitoringEventId)
                .Skip((page - 1) * size)
                .Take(size)
                .Select(m => new MonitoringEventItemDto
                {
                    MonitoringEventId = m.MonitoringEventId,
                    Source = m.Source,
                    EventType = m.EventType,
                    ErrorCode = m.ErrorCode,
                    HttpStatus = m.HttpStatus,
                    CorrelationId = m.CorrelationId,
                    Message = m.Message,
                    CreatedAt = m.CreatedAt
                })
                .ToListAsync(cancellationToken);

            var result = new PagedResult<MonitoringEventItemDto>
            {
                Items = items,
                TotalCount = totalCount,
                PageNumber = page,
                PageSize = size
            };
            return ApiResponse<PagedResult<MonitoringEventItemDto>>.SuccessResponse(result);
        }

        private static string? Truncate(string? value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var trimmed = value.Trim();
            return trimmed.Length <= maxLength ? trimmed : trimmed.Substring(0, maxLength);
        }
    }
}
