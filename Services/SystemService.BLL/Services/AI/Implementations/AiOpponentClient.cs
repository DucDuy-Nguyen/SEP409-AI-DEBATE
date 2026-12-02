using System;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SystemService.BLL.DTOs.AI;
using SystemService.BLL.Services.AI.Interfaces;
using SystemService.BLL.Services.Identity.Interfaces;

namespace SystemService.BLL.Services.AI.Implementations
{
    public class AiOpponentClient : IAiOpponentClient
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<AiOpponentClient> _logger;
        private readonly IServiceScopeFactory? _scopeFactory;

        public AiOpponentClient(HttpClient httpClient, ILogger<AiOpponentClient> logger, IServiceScopeFactory? scopeFactory = null)
        {
            _httpClient = httpClient;
            _logger = logger;
            _scopeFactory = scopeFactory;
        }

        public async Task<CreateOpponentSessionResponse?> InitCasePlanAsync(CreateOpponentSessionRequest req, CancellationToken ct = default)
        {
            try
            {
                var response = await _httpClient.PostAsJsonAsync("/opponent/sessions", req, ct);
                if (!response.IsSuccessStatusCode)
                {
                    await RecordErrorAsync("AI_HTTP_ERROR", "AI_HTTP_ERROR", (int)response.StatusCode, "AI Opponent session initialization failed.");
                    response.EnsureSuccessStatusCode();
                }
                return await response.Content.ReadFromJsonAsync<CreateOpponentSessionResponse>(cancellationToken: ct);
            }
            catch (Exception ex) when (ex is TaskCanceledException or TimeoutException)
            {
                _logger.LogError(ex, "AI Opponent InitCasePlanAsync timed out for external_session_id {SessionId}", req.ExternalSessionId);
                await RecordErrorAsync("AI_TIMEOUT", "AI_TIMEOUT", 504, "AI Opponent session initialization timed out.");
                throw;
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "Failed to call AI Opponent InitCasePlanAsync for external_session_id {SessionId}", req.ExternalSessionId);
                await RecordErrorAsync("AI_UNAVAILABLE", "AI_UNAVAILABLE", (int?)ex.StatusCode ?? 502, "AI Opponent service is unavailable.");
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to call AI Opponent InitCasePlanAsync for external_session_id {SessionId}", req.ExternalSessionId);
                throw;
            }
        }

        public async Task<GenerateTurnResponse?> GenerateCounterSpeechAsync(string externalSessionId, GenerateTurnRequest req, CancellationToken ct = default)
        {
            try
            {
                var response = await _httpClient.PostAsJsonAsync($"/opponent/sessions/{externalSessionId}/turns", req, ct);
                if (!response.IsSuccessStatusCode)
                {
                    await RecordErrorAsync("AI_HTTP_ERROR", "AI_HTTP_ERROR", (int)response.StatusCode, "AI Opponent turn generation failed.");
                    response.EnsureSuccessStatusCode();
                }
                return await response.Content.ReadFromJsonAsync<GenerateTurnResponse>(cancellationToken: ct);
            }
            catch (Exception ex) when (ex is TaskCanceledException or TimeoutException)
            {
                _logger.LogError(ex, "AI Opponent GenerateCounterSpeechAsync timed out for session {SessionId}, turn {TurnIndex}", externalSessionId, req.TurnIndex);
                await RecordErrorAsync("AI_TIMEOUT", "AI_TIMEOUT", 504, "AI Opponent turn generation timed out.");
                throw;
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "Failed to call AI Opponent GenerateCounterSpeechAsync for session {SessionId}, turn {TurnIndex}", externalSessionId, req.TurnIndex);
                await RecordErrorAsync("AI_UNAVAILABLE", "AI_UNAVAILABLE", (int?)ex.StatusCode ?? 502, "AI Opponent service is unavailable.");
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to call AI Opponent GenerateCounterSpeechAsync for session {SessionId}, turn {TurnIndex}", externalSessionId, req.TurnIndex);
                throw;
            }
        }

        private async Task RecordErrorAsync(string eventType, string errorCode, int? httpStatus, string message)
        {
            if (_scopeFactory == null) return;
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var monitoring = scope.ServiceProvider.GetService<IAuditMonitoringService>();
                if (monitoring != null)
                {
                    await monitoring.RecordMonitoringEventAsync(
                        source: "AI_OPPONENT",
                        eventType: eventType,
                        errorCode: errorCode,
                        httpStatus: httpStatus,
                        correlationId: Activity.Current?.Id,
                        message: message);
                }
            }
            catch
            {
                // Monitoring must never mask the primary AI call exception.
            }
        }
    }
}
