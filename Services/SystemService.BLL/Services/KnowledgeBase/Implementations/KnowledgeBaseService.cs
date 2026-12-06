using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.KnowledgeBase;
using SystemService.BLL.Services.KnowledgeBase.Interfaces;

namespace SystemService.BLL.Services.KnowledgeBase.Implementations
{
    public class KnowledgeBaseService : IKnowledgeBaseService
    {
        public const string EvaluatorKbClientName = "KnowledgeBaseEvaluatorClient";

        private static readonly HashSet<string> ValidStatuses = new(StringComparer.OrdinalIgnoreCase)
        {
            "pending",
            "approved",
            "rejected"
        };

        private static readonly JsonSerializerOptions SnakeJson = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<KnowledgeBaseService> _logger;

        public KnowledgeBaseService(
            IHttpClientFactory httpClientFactory,
            ILogger<KnowledgeBaseService> logger)
        {
            _httpClientFactory = httpClientFactory;
            _logger = logger;
        }

        public Task<(int StatusCode, ApiResponse<JsonElement> Body)> GetStatsAsync(CancellationToken cancellationToken = default)
            => ForwardAsync(HttpMethod.Get, "rag/knowledge-base/stats", null, cancellationToken);

        public Task<(int StatusCode, ApiResponse<JsonElement> Body)> ListSourcesAsync(
            string? topic, int page, int pageSize, CancellationToken cancellationToken = default)
        {
            string? normalizedTopic = null;
            if (!string.IsNullOrWhiteSpace(topic))
            {
                normalizedTopic = TopicCategories.Normalize(topic);
                if (normalizedTopic == null)
                {
                    return Task.FromResult(BadRequest(TopicCategories.InvalidMessage));
                }
            }

            var qs = $"page={Math.Max(1, page)}&page_size={Math.Clamp(pageSize, 1, 100)}";
            if (normalizedTopic != null)
            {
                qs += $"&topic={Uri.EscapeDataString(normalizedTopic)}";
            }
            return ForwardAsync(HttpMethod.Get, $"rag/knowledge-base/sources?{qs}", null, cancellationToken);
        }

        public Task<(int StatusCode, ApiResponse<JsonElement> Body)> CreateSourceAsync(
            CreateKnowledgeSourceRequest request, CancellationToken cancellationToken = default)
        {
            var normalizedTopic = TopicCategories.Normalize(request.Topic);
            if (normalizedTopic == null)
            {
                return Task.FromResult(BadRequest(TopicCategories.InvalidMessage));
            }

            var payload = new
            {
                topic = normalizedTopic,
                source_type = request.SourceType,
                title = request.Title,
                url = request.Url,
                citation = request.Citation,
                published_date = request.PublishedDate?.ToString("yyyy-MM-dd"),
                raw_text = request.RawText,
                facts = request.Facts,
                auto_approve = request.AutoApprove,
                chunk_sentences = request.ChunkSentences,
                chunk_overlap = request.ChunkOverlap,
                created_by_user_id = request.CreatedByUserId
            };

            return ForwardAsync(HttpMethod.Post, "rag/knowledge-base/sources", payload, cancellationToken);
        }

        public async Task<(int StatusCode, ApiResponse<JsonElement> Body)> UploadSourceFileAsync(
            Stream fileStream,
            string fileName,
            string? contentType,
            string? topic,
            string? title,
            string? url,
            string? citation,
            string? publishedDate,
            bool autoApprove,
            int chunkSentences,
            int chunkOverlap,
            int? createdByUserId = null,
            CancellationToken cancellationToken = default)
        {
            string? normalizedTopic = null;
            if (!string.IsNullOrWhiteSpace(topic))
            {
                normalizedTopic = TopicCategories.Normalize(topic);
                if (normalizedTopic == null)
                {
                    return BadRequest(TopicCategories.InvalidMessage);
                }
            }

            try
            {
                var client = _httpClientFactory.CreateClient(EvaluatorKbClientName);
                using var form = new MultipartFormDataContent();

                var streamContent = new StreamContent(fileStream);
                streamContent.Headers.ContentType = new MediaTypeHeaderValue(
                    string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
                form.Add(streamContent, "file", fileName);

                if (!string.IsNullOrWhiteSpace(normalizedTopic))
                    form.Add(new StringContent(normalizedTopic), "topic");
                if (!string.IsNullOrWhiteSpace(title))
                    form.Add(new StringContent(title.Trim()), "title");
                if (!string.IsNullOrWhiteSpace(url))
                    form.Add(new StringContent(url.Trim()), "url");
                if (!string.IsNullOrWhiteSpace(citation))
                    form.Add(new StringContent(citation.Trim()), "citation");
                if (!string.IsNullOrWhiteSpace(publishedDate))
                    form.Add(new StringContent(publishedDate.Trim()), "published_date");

                form.Add(new StringContent(autoApprove ? "true" : "false"), "auto_approve");
                form.Add(new StringContent(Math.Clamp(chunkSentences, 1, 10).ToString()), "chunk_sentences");
                form.Add(new StringContent(Math.Clamp(chunkOverlap, 0, 5).ToString()), "chunk_overlap");
                if (createdByUserId.HasValue)
                    form.Add(new StringContent(createdByUserId.Value.ToString()), "created_by_user_id");

                using var resp = await client.PostAsync("rag/knowledge-base/sources/upload", form, cancellationToken);
                var raw = await resp.Content.ReadAsStringAsync(cancellationToken);

                if (resp.IsSuccessStatusCode)
                {
                    var doc = string.IsNullOrWhiteSpace(raw)
                        ? JsonDocument.Parse("{}").RootElement
                        : JsonDocument.Parse(raw).RootElement.Clone();
                    return ((int)resp.StatusCode, ApiResponse<JsonElement>.SuccessResponse(doc, "Success"));
                }

                if (resp.StatusCode == HttpStatusCode.NotFound)
                {
                    return (503, FailureJson(
                        string.IsNullOrWhiteSpace(raw)
                            ? "AI Evaluator chưa bật RAG_ENABLED=true hoặc chưa hỗ trợ upload file."
                            : ExtractErrorDetail(raw, "AI Evaluator chưa bật RAG_ENABLED=true hoặc chưa hỗ trợ upload file.")));
                }

                return ((int)resp.StatusCode, FailureJson(
                    ExtractErrorDetail(raw, resp.ReasonPhrase ?? "Evaluator upload error")));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "KnowledgeBase file upload forward failed for {FileName}", fileName);
                return (503, FailureJson($"Không thể kết nối AI Evaluator RAG service: {ex.Message}"));
            }
        }

        public async Task<(int StatusCode, byte[]? Bytes, string ContentType, string? ErrorMessage)> DownloadTemplateAsync(
            CancellationToken cancellationToken = default)
        {
            try
            {
                var client = _httpClientFactory.CreateClient(EvaluatorKbClientName);
                using var resp = await client.GetAsync("rag/knowledge-base/template", cancellationToken);
                if (resp.IsSuccessStatusCode)
                {
                    var bytes = await resp.Content.ReadAsByteArrayAsync(cancellationToken);
                    var ct = resp.Content.Headers.ContentType?.ToString()
                        ?? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
                    return ((int)resp.StatusCode, bytes, ct, null);
                }

                var raw = await resp.Content.ReadAsStringAsync(cancellationToken);
                return ((int)resp.StatusCode, null, "application/json",
                    string.IsNullOrWhiteSpace(raw) ? resp.ReasonPhrase ?? "Không thể tải file mẫu." : raw);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "KnowledgeBase template download failed");
                return (503, null, "application/json", $"Không thể kết nối AI Evaluator RAG service: {ex.Message}");
            }
        }

        public Task<(int StatusCode, ApiResponse<JsonElement> Body)> DeleteSourceAsync(
            Guid sourceId, CancellationToken cancellationToken = default)
            => ForwardAsync(HttpMethod.Delete, $"rag/knowledge-base/sources/{sourceId}", null, cancellationToken);

        public Task<(int StatusCode, ApiResponse<JsonElement> Body)> ListFactsAsync(
            string? topic,
            string? status,
            Guid? sourceId,
            string? q,
            int page,
            int pageSize,
            int? createdByUserId = null,
            int? reviewedByUserId = null,
            CancellationToken cancellationToken = default)
        {
            var queryParts = new List<string>
            {
                $"page={Math.Max(1, page)}",
                $"page_size={Math.Clamp(pageSize, 1, 100)}"
            };

            if (!string.IsNullOrWhiteSpace(topic))
            {
                var normalizedTopic = TopicCategories.Normalize(topic);
                if (normalizedTopic == null)
                {
                    return Task.FromResult(BadRequest(TopicCategories.InvalidMessage));
                }
                queryParts.Add($"topic={Uri.EscapeDataString(normalizedTopic)}");
            }

            if (!string.IsNullOrWhiteSpace(status))
            {
                var s = status.Trim().ToLowerInvariant();
                if (!ValidStatuses.Contains(s))
                {
                    return Task.FromResult(BadRequest("Trạng thái không hợp lệ. Chọn: pending, approved, rejected."));
                }
                queryParts.Add($"status={Uri.EscapeDataString(s)}");
            }

            if (sourceId.HasValue)
            {
                queryParts.Add($"source_id={sourceId.Value}");
            }

            if (createdByUserId.HasValue)
            {
                queryParts.Add($"created_by_user_id={createdByUserId.Value}");
            }

            if (reviewedByUserId.HasValue)
            {
                queryParts.Add($"reviewed_by_user_id={reviewedByUserId.Value}");
            }

            if (!string.IsNullOrWhiteSpace(q))
            {
                queryParts.Add($"q={Uri.EscapeDataString(q.Trim())}");
            }

            return ForwardAsync(HttpMethod.Get, $"rag/knowledge-base/facts?{string.Join("&", queryParts)}", null, cancellationToken);
        }

        public Task<(int StatusCode, ApiResponse<JsonElement> Body)> UpdateFactAsync(
            Guid factId, UpdateFactRequest request, CancellationToken cancellationToken = default)
        {
            var payload = new
            {
                content = request.Content,
                citation = request.Citation,
                published_date = request.PublishedDate?.ToString("yyyy-MM-dd"),
                actor_user_id = request.ActorUserId
            };
            return ForwardAsync(HttpMethod.Patch, $"rag/knowledge-base/facts/{factId}", payload, cancellationToken);
        }

        public Task<(int StatusCode, ApiResponse<JsonElement> Body)> UpdateFactStatusAsync(
            Guid factId, UpdateFactStatusRequest request, CancellationToken cancellationToken = default)
        {
            var s = request.Status?.Trim().ToLowerInvariant() ?? string.Empty;
            if (!ValidStatuses.Contains(s))
            {
                return Task.FromResult(BadRequest("Trạng thái không hợp lệ. Chọn: pending, approved, rejected."));
            }
            return ForwardAsync(HttpMethod.Patch, $"rag/knowledge-base/facts/{factId}/status", new { status = s, reviewer_user_id = request.ReviewerUserId }, cancellationToken);
        }

        public Task<(int StatusCode, ApiResponse<JsonElement> Body)> BatchUpdateFactStatusAsync(
            BatchUpdateFactStatusRequest request, CancellationToken cancellationToken = default)
        {
            var s = request.Status?.Trim().ToLowerInvariant() ?? string.Empty;
            if (!ValidStatuses.Contains(s))
            {
                return Task.FromResult(BadRequest("Trạng thái không hợp lệ. Chọn: pending, approved, rejected."));
            }
            var payload = new { fact_ids = request.FactIds, status = s, reviewer_user_id = request.ReviewerUserId };
            return ForwardAsync(HttpMethod.Post, "rag/knowledge-base/facts/batch-status", payload, cancellationToken);
        }

        private static string ExtractErrorDetail(string raw, string fallback)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("detail", out var detailProp) &&
                    detailProp.ValueKind == JsonValueKind.String)
                {
                    var msg = detailProp.GetString();
                    if (!string.IsNullOrWhiteSpace(msg)) return msg;
                }
            }
            catch
            {
                // Keep raw text if not JSON
            }
            return raw;
        }

        public Task<(int StatusCode, ApiResponse<JsonElement> Body)> DeleteFactAsync(
            Guid factId, CancellationToken cancellationToken = default)
            => ForwardAsync(HttpMethod.Delete, $"rag/knowledge-base/facts/{factId}", null, cancellationToken);

        private async Task<(int StatusCode, ApiResponse<JsonElement> Body)> ForwardAsync(
            HttpMethod method,
            string relativeUrl,
            object? payload,
            CancellationToken cancellationToken)
        {
            try
            {
                var client = _httpClientFactory.CreateClient(EvaluatorKbClientName);
                using var req = new HttpRequestMessage(method, relativeUrl);
                if (payload != null)
                {
                    req.Content = JsonContent.Create(payload, options: SnakeJson);
                }

                using var resp = await client.SendAsync(req, cancellationToken);
                var raw = await resp.Content.ReadAsStringAsync(cancellationToken);

                if (resp.IsSuccessStatusCode)
                {
                    using var parsed = string.IsNullOrWhiteSpace(raw)
                        ? JsonDocument.Parse("{}")
                        : JsonDocument.Parse(raw);
                    var doc = parsed.RootElement.Clone();
                    return ((int)resp.StatusCode, ApiResponse<JsonElement>.SuccessResponse(doc, "Success"));
                }

                if (resp.StatusCode == HttpStatusCode.NotFound && relativeUrl.StartsWith("rag/knowledge-base"))
                {
                    // Could be missing item or RAG_ENABLED=false on evaluator
                    return (
                        503,
                        FailureJson(
                            string.IsNullOrWhiteSpace(raw)
                                ? "AI Evaluator chưa bật RAG_ENABLED=true hoặc không tìm thấy tài nguyên."
                                : raw
                        )
                    );
                }

                return ((int)resp.StatusCode, FailureJson(
                    ExtractErrorDetail(raw, resp.ReasonPhrase ?? "Evaluator error")));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "KnowledgeBase forward failed for {Method} {Url}", method, relativeUrl);
                return (503, FailureJson($"Không thể kết nối AI Evaluator RAG service: {ex.Message}"));
            }
        }

        private static readonly JsonElement NullJsonElement = CreateNullJsonElement();

        private static JsonElement CreateNullJsonElement()
        {
            using var doc = JsonDocument.Parse("null");
            return doc.RootElement.Clone();
        }

        private static ApiResponse<JsonElement> FailureJson(string message)
            => new(false, message, NullJsonElement);

        private static (int StatusCode, ApiResponse<JsonElement> Body) BadRequest(string message)
            => (400, FailureJson(message));
    }
}

