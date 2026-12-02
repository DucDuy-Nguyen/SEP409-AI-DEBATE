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
    public class AiEvaluatorClient : IAiEvaluatorClient
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<AiEvaluatorClient> _logger;
        private readonly IServiceScopeFactory? _scopeFactory;

        public AiEvaluatorClient(HttpClient httpClient, ILogger<AiEvaluatorClient> logger, IServiceScopeFactory? scopeFactory = null)
        {
            _httpClient = httpClient;
            _logger = logger;
            _scopeFactory = scopeFactory;
        }

        public Task<EvaluateArgumentResponse?> EvaluateArgumentAsync(EvaluateArgumentRequest req, CancellationToken ct = default)
            => PostJsonAsync<EvaluateArgumentRequest, EvaluateArgumentResponse>("evaluate", req, "EvaluateArgumentAsync", ct);

        public Task<EvaluateRoundResponse?> EvaluateRoundAsync(EvaluateRoundRequest req, CancellationToken ct = default)
            => PostJsonAsync<EvaluateRoundRequest, EvaluateRoundResponse>("evaluate/round", req, "EvaluateRoundAsync", ct);

        public Task<EvaluateSessionResponse?> EvaluateSessionAsync(EvaluateSessionRequest req, CancellationToken ct = default)
            => PostJsonAsync<EvaluateSessionRequest, EvaluateSessionResponse>("evaluate/session", req, "EvaluateSessionAsync", ct);

        public Task<CoachingResultDto?> CoachArgumentAsync(ArgumentCoachingRequest req, CancellationToken ct = default)
            => PostJsonAsync<ArgumentCoachingRequest, CoachingResultDto>("coaching/argument", req, "CoachArgumentAsync", ct);

        public Task<CoachingResultDto?> CoachRoundAsync(RoundCoachingRequest req, CancellationToken ct = default)
            => PostJsonAsync<RoundCoachingRequest, CoachingResultDto>("coaching/round", req, "CoachRoundAsync", ct);

        private async Task<TRes?> PostJsonAsync<TReq, TRes>(string relativeUrl, TReq req, string operation, CancellationToken ct)
        {
            try
            {
                var response = await _httpClient.PostAsJsonAsync(relativeUrl, req, ct);
                if (!response.IsSuccessStatusCode)
                {
                    var errorBody = await response.Content.ReadAsStringAsync(ct);
                    _logger.LogError("AI Evaluator {Operation} returned status {StatusCode}: {ErrorBody}", operation, response.StatusCode, errorBody);
                    await RecordErrorAsync("AI_HTTP_ERROR", "AI_HTTP_ERROR", (int)response.StatusCode, $"AI Evaluator {operation} returned HTTP {(int)response.StatusCode}.");
                    throw new HttpRequestException($"AI Evaluator returned {(int)response.StatusCode}: {errorBody}");
                }
                return await response.Content.ReadFromJsonAsync<TRes>(cancellationToken: ct);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == null && !ex.Message.StartsWith("AI Evaluator returned ", StringComparison.Ordinal))
            {
                _logger.LogError(ex, "Failed to call AI Evaluator {Operation}", operation);
                await RecordErrorAsync("AI_UNAVAILABLE", "AI_UNAVAILABLE", 502, $"AI Evaluator {operation} is unavailable.");
                throw;
            }
            catch (Exception ex) when (ex is TaskCanceledException or TimeoutException)
            {
                _logger.LogError(ex, "AI Evaluator {Operation} timed out", operation);
                await RecordErrorAsync("AI_TIMEOUT", "AI_TIMEOUT", 504, $"AI Evaluator {operation} timed out.");
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to call AI Evaluator {Operation}", operation);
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
                        source: "AI_EVALUATOR",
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
