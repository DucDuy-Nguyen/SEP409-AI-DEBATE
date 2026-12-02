using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Identity.Admin;
using SystemService.BLL.Services.Identity.Interfaces;

namespace SystemService.Controllers.Identity
{
    [ApiController]
    [Route("api/monitoring")]
    [Authorize]
    public class MonitoringController : ControllerBase
    {
        private static readonly HashSet<string> AllowedSources = new(StringComparer.OrdinalIgnoreCase)
        {
            "AI_OPPONENT",
            "AI_EVALUATOR"
        };

        private static readonly HashSet<string> AllowedErrorCodes = new(StringComparer.OrdinalIgnoreCase)
        {
            "AI_TIMEOUT",
            "AI_UNAVAILABLE",
            "AI_HTTP_ERROR"
        };

        private readonly IAuditMonitoringService _auditMonitoring;

        public MonitoringController(IAuditMonitoringService auditMonitoring)
        {
            _auditMonitoring = auditMonitoring;
        }

        [HttpPost("ai-client-error")]
        public async Task<IActionResult> ReportAiClientError(
            [FromBody] ReportClientAiErrorRequest request,
            CancellationToken cancellationToken)
        {
            var source = AllowedSources.Contains(request.Source) ? request.Source.ToUpperInvariant() : "AI_OPPONENT";
            var errorCode = AllowedErrorCodes.Contains(request.ErrorCode) ? request.ErrorCode.ToUpperInvariant() : "AI_UNAVAILABLE";
            var eventType = errorCode == "AI_TIMEOUT" ? "AI_TIMEOUT" : "AI_CLIENT_ERROR";
            var httpStatus = request.HttpStatus is >= 400 and <= 599 ? request.HttpStatus : (errorCode == "AI_TIMEOUT" ? 504 : 502);
            var correlationId = Activity.Current?.Id ?? HttpContext.TraceIdentifier;

            // Strictly map message from whitelisted codes — never persist raw client strings/headers/tokens.
            var message = errorCode == "AI_TIMEOUT"
                ? $"{source} request timed out before completing."
                : $"{source} request failed with HTTP {httpStatus}.";

            await _auditMonitoring.RecordMonitoringEventAsync(
                source: source,
                eventType: eventType,
                errorCode: errorCode,
                httpStatus: httpStatus,
                correlationId: correlationId,
                message: message,
                cancellationToken: cancellationToken);

            return Ok(ApiResponse<object>.SuccessResponse(new { recorded = true }));
        }
    }
}
