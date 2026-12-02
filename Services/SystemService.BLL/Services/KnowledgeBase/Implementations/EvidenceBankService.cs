using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.KnowledgeBase;
using SystemService.BLL.Services.KnowledgeBase.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;

namespace SystemService.BLL.Services.KnowledgeBase.Implementations
{
    /// <summary>
    /// Evidence bank: reads the approved facts of the AI Evaluator's fact base (GET rag/evidence-bank/*) and keeps each
    /// user's saved evidence in SQL Server. Only approved evidence is ever shown; the organizer/admin workflow stays in
    /// KnowledgeBaseService.
    /// </summary>
    public class EvidenceBankService : IEvidenceBankService
    {
        public const int MaxPageSize = 50;
        public const int MaxSuggestions = 20;
        public const int MaxSavedPerUser = 500;
        private const string Semantic = "semantic";
        private const string Keyword = "keyword";

        private static readonly JsonSerializerOptions SnakeJson = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = true,
        };

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly SystemDbContext _db;
        private readonly ILogger<EvidenceBankService> _logger;

        public EvidenceBankService(IHttpClientFactory httpClientFactory, SystemDbContext db, ILogger<EvidenceBankService> logger)
        {
            _httpClientFactory = httpClientFactory;
            _db = db;
            _logger = logger;
        }

        public async Task<ApiResponse<List<EvidenceTopicDto>>> GetTopicsAsync(CancellationToken ct = default)
        {
            var (ok, body, error) = await GetAsync<EvaluatorTopics>("rag/evidence-bank/topics", ct);
            if (!ok) return Fail<List<EvidenceTopicDto>>(error!);
            var counts = (body?.Items ?? new()).ToDictionary(t => t.Topic, t => t.Count, StringComparer.OrdinalIgnoreCase);
            var topics = EvidenceBankTopics.All
                .Select(t => new EvidenceTopicDto { Code = t.Code, Label = t.Label, Count = counts.GetValueOrDefault(t.Code) })
                .ToList();
            return ApiResponse<List<EvidenceTopicDto>>.SuccessResponse(topics);
        }

        public async Task<ApiResponse<EvidenceSearchResult>> SearchAsync(
            int userId, string? topic, string? query, string? mode, int page, int pageSize, CancellationToken ct = default)
        {
            string? topicCode = null;
            if (!string.IsNullOrWhiteSpace(topic))
            {
                topicCode = EvidenceBankTopics.Normalize(topic);
                if (topicCode == null) return Invalid<EvidenceSearchResult>(EvidenceBankTopics.InvalidMessage);
            }
            var searchMode = string.IsNullOrWhiteSpace(mode) ? Keyword : mode.Trim().ToLowerInvariant();
            if (searchMode != Keyword && searchMode != Semantic)
                return Invalid<EvidenceSearchResult>("Kiểu tìm không hợp lệ (keyword hoặc semantic).");
            var q = query?.Trim() ?? string.Empty;
            if (q.Length > 500) return Invalid<EvidenceSearchResult>("Nội dung tìm tối đa 500 ký tự.");
            if (searchMode == Semantic && q.Length == 0)
                return Invalid<EvidenceSearchResult>("Tìm theo ý nghĩa cần nhập nội dung cần tìm.");

            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
            var url = $"rag/evidence-bank/facts?mode={searchMode}&page={page}&page_size={pageSize}";
            if (topicCode != null) url += $"&topic={Uri.EscapeDataString(topicCode)}";
            if (q.Length > 0) url += $"&q={Uri.EscapeDataString(q)}";

            var (ok, body, error) = await GetAsync<EvaluatorPage>(url, ct);
            if (!ok) return Fail<EvidenceSearchResult>(error!);

            var items = await WithSavedFlagsAsync(userId, (body?.Items ?? new()).Select(ToDto).ToList(), ct);
            return ApiResponse<EvidenceSearchResult>.SuccessResponse(new EvidenceSearchResult
            {
                Items = items,
                Total = body?.Total,
                Page = page,
                PageSize = pageSize,
                Mode = searchMode,
                HasMore = body?.HasMore ?? false,
            });
        }

        public async Task<ApiResponse<SessionEvidenceSuggestions>> GetSessionSuggestionsAsync(
            int userId, int sessionId, string? query, int limit, CancellationToken ct = default)
        {
            var session = await _db.DebateSessions.AsNoTracking()
                .Include(s => s.Topic)
                .Include(s => s.Participants)
                .SingleOrDefaultAsync(s => s.DebateSessionId == sessionId, ct);
            if (session == null)
                return ApiResponse<SessionEvidenceSuggestions>.FailureWithCode("Không tìm thấy phiên tranh biện.", EvidenceBankErrorCodes.NotFound);
            if (!session.Participants.Any(p => p.ParticipantType == ParticipantType.USER && p.UserId == userId))
                return ApiResponse<SessionEvidenceSuggestions>.FailureWithCode(
                    "Bạn không tham gia phiên tranh biện này.", EvidenceBankErrorCodes.NotParticipant);
            if (await _db.CompetitionMatches.AsNoTracking().AnyAsync(m => m.DebateSessionId == sessionId, ct))
                return ApiResponse<SessionEvidenceSuggestions>.FailureWithCode(
                    "Không thể dùng ngân hàng dẫn chứng trong trận đấu của giải.", EvidenceBankErrorCodes.NotAllowedInCompetition);

            var motion = session.Topic?.Title ?? string.Empty;
            var q = string.IsNullOrWhiteSpace(query) ? motion : query.Trim();
            if (q.Length > 500) q = q[..500];
            if (q.Length == 0) return Invalid<SessionEvidenceSuggestions>("Phiên chưa có đề tranh biện để gợi ý dẫn chứng.");
            limit = Math.Clamp(limit, 1, MaxSuggestions);

            // The motion's category picks the evidence topic; a category without evidence (or none) searches every topic.
            var topicCode = TopicCategories.EvidenceTopic(session.Topic?.Category);
            var found = await SemanticAsync(q, topicCode, limit, ct);
            if (!found.ok) return Fail<SessionEvidenceSuggestions>(found.error!);
            var rows = found.items;
            if (rows.Count == 0 && topicCode != null)
            {
                topicCode = null;
                found = await SemanticAsync(q, null, limit, ct);
                if (!found.ok) return Fail<SessionEvidenceSuggestions>(found.error!);
                rows = found.items;
            }

            return ApiResponse<SessionEvidenceSuggestions>.SuccessResponse(new SessionEvidenceSuggestions
            {
                SessionId = sessionId,
                Motion = motion,
                Topic = topicCode,
                Query = q,
                Items = await WithSavedFlagsAsync(userId, rows.Select(ToDto).ToList(), ct),
            });
        }

        public async Task<ApiResponse<EvidenceSearchResult>> ListSavedAsync(
            int userId, string? topic, int page, int pageSize, CancellationToken ct = default)
        {
            string? topicCode = null;
            if (!string.IsNullOrWhiteSpace(topic))
            {
                topicCode = EvidenceBankTopics.Normalize(topic);
                if (topicCode == null) return Invalid<EvidenceSearchResult>(EvidenceBankTopics.InvalidMessage);
            }
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

            var saved = _db.SavedEvidence.AsNoTracking().Where(s => s.UserId == userId);
            if (topicCode != null) saved = saved.Where(s => s.Topic == topicCode);
            var total = await saved.CountAsync(ct);
            var rows = await saved.OrderByDescending(s => s.SavedAt).ThenByDescending(s => s.SavedEvidenceId)
                .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

            return ApiResponse<EvidenceSearchResult>.SuccessResponse(new EvidenceSearchResult
            {
                Items = rows.Select(ToDto).ToList(),
                Total = total,
                Page = page,
                PageSize = pageSize,
                Mode = "saved",
                HasMore = (page - 1) * pageSize + rows.Count < total,
            });
        }

        public async Task<ApiResponse<EvidenceItemDto>> SaveAsync(int userId, Guid factId, CancellationToken ct = default)
        {
            if (factId == Guid.Empty) return Invalid<EvidenceItemDto>("Thiếu mã dẫn chứng (factId).");

            var existing = await _db.SavedEvidence.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == userId && s.FactId == factId, ct);
            if (existing != null) return ApiResponse<EvidenceItemDto>.SuccessResponse(ToDto(existing), "Dẫn chứng đã có trong danh sách đã lưu.");

            if (await _db.SavedEvidence.CountAsync(s => s.UserId == userId, ct) >= MaxSavedPerUser)
                return ApiResponse<EvidenceItemDto>.FailureWithCode(
                    $"Bạn đã lưu tối đa {MaxSavedPerUser} dẫn chứng. Bỏ lưu bớt để lưu thêm.", EvidenceBankErrorCodes.SavedLimitReached);

            var (ok, fact, error) = await GetAsync<EvaluatorFact>($"rag/evidence-bank/facts/{factId}", ct);
            if (!ok) return Fail<EvidenceItemDto>(error!);
            if (fact == null || string.IsNullOrWhiteSpace(fact.Content))
                return ApiResponse<EvidenceItemDto>.FailureWithCode("Không tìm thấy dẫn chứng.", EvidenceBankErrorCodes.NotFound);

            var row = new SavedEvidence
            {
                UserId = userId,
                FactId = factId,
                Topic = Truncate(fact.Topic, 30) ?? string.Empty,
                Content = fact.Content,
                Citation = Truncate(fact.Citation, 500),
                Publisher = Truncate(fact.Publisher, 200),
                Url = fact.Url != null && fact.Url.Length <= 1000 ? fact.Url : null,
                PublishedDate = ParseDate(fact.PublishedDate),
                SavedAt = DateTime.UtcNow,
            };
            _db.SavedEvidence.Add(row);
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Saved twice at the same time: the unique index kept one row, which is the answer.
                _db.ChangeTracker.Clear();
                var kept = await _db.SavedEvidence.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == userId && s.FactId == factId, ct);
                if (kept == null) throw;
                return ApiResponse<EvidenceItemDto>.SuccessResponse(ToDto(kept), "Dẫn chứng đã có trong danh sách đã lưu.");
            }
            return ApiResponse<EvidenceItemDto>.SuccessResponse(ToDto(row), "Đã lưu dẫn chứng.");
        }

        public async Task<ApiResponse<object>> RemoveSavedAsync(int userId, Guid factId, CancellationToken ct = default)
        {
            var row = await _db.SavedEvidence.SingleOrDefaultAsync(s => s.UserId == userId && s.FactId == factId, ct);
            if (row == null)
                return ApiResponse<object>.FailureWithCode("Dẫn chứng này không có trong danh sách đã lưu.", EvidenceBankErrorCodes.NotFound);
            _db.SavedEvidence.Remove(row);
            await _db.SaveChangesAsync(ct);
            return ApiResponse<object>.SuccessResponse(new { factId }, "Đã bỏ lưu dẫn chứng.");
        }

        // ---------- helpers ----------

        private async Task<(bool ok, List<EvaluatorFact> items, string? error)> SemanticAsync(
            string query, string? topic, int limit, CancellationToken ct)
        {
            var url = $"rag/evidence-bank/facts?mode={Semantic}&page=1&page_size={limit}&q={Uri.EscapeDataString(query)}";
            if (topic != null) url += $"&topic={Uri.EscapeDataString(topic)}";
            var (ok, body, error) = await GetAsync<EvaluatorPage>(url, ct);
            return (ok, body?.Items ?? new(), error);
        }

        private async Task<List<EvidenceItemDto>> WithSavedFlagsAsync(int userId, List<EvidenceItemDto> items, CancellationToken ct)
        {
            if (items.Count == 0) return items;
            var ids = items.Select(i => i.FactId).ToList();
            var saved = (await _db.SavedEvidence.AsNoTracking()
                .Where(s => s.UserId == userId && ids.Contains(s.FactId))
                .Select(s => s.FactId).ToListAsync(ct)).ToHashSet();
            foreach (var item in items) item.IsSaved = saved.Contains(item.FactId);
            return items;
        }

        /// <summary>GET from the evaluator. A 404 on a single fact is "not found", not an outage.</summary>
        private async Task<(bool ok, T? body, string? error)> GetAsync<T>(string relativeUrl, CancellationToken ct) where T : class
        {
            try
            {
                var client = _httpClientFactory.CreateClient(KnowledgeBaseService.EvaluatorKbClientName);
                using var resp = await client.GetAsync(relativeUrl, ct);
                var raw = await resp.Content.ReadAsStringAsync(ct);
                if (resp.IsSuccessStatusCode)
                    return (true, string.IsNullOrWhiteSpace(raw) ? null : JsonSerializer.Deserialize<T>(raw, SnakeJson), null);
                if (resp.StatusCode == HttpStatusCode.NotFound && relativeUrl.StartsWith("rag/evidence-bank/facts/"))
                    return (true, null, null);
                // 400 = rule broken, 422 = parameter rejected by validation: the request is wrong, the service is up
                if (resp.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
                    return (false, null, "400:" + Detail(raw));
                _logger.LogWarning("Evidence bank: evaluator returned {Status} for {Url}: {Body}", (int)resp.StatusCode, relativeUrl, raw);
                return (false, null, "503:Ngân hàng dẫn chứng đang tạm thời không khả dụng. Vui lòng thử lại sau.");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                if (ct.IsCancellationRequested) throw;
                _logger.LogWarning(ex, "Evidence bank: evaluator call failed for {Url}", relativeUrl);
                return (false, null, "503:Ngân hàng dẫn chứng đang tạm thời không khả dụng. Vui lòng thử lại sau.");
            }
        }

        private static string Detail(string raw)
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String) return d.GetString()!;
            }
            catch (JsonException) { }
            return "Yêu cầu không hợp lệ.";
        }

        private static ApiResponse<T> Fail<T>(string error)
        {
            // error = "<status>:<message>" from GetAsync
            var status = error[..3];
            var message = error[4..];
            return status == "400"
                ? ApiResponse<T>.FailureWithCode(message, EvidenceBankErrorCodes.InvalidRequest)
                : ApiResponse<T>.FailureWithCode(message, EvidenceBankErrorCodes.Unavailable);
        }

        private static ApiResponse<T> Invalid<T>(string message) => ApiResponse<T>.FailureWithCode(message, EvidenceBankErrorCodes.InvalidRequest);

        private static EvidenceItemDto ToDto(EvaluatorFact f) => new()
        {
            FactId = Guid.TryParse(f.Id, out var id) ? id : Guid.Empty,
            Topic = f.Topic ?? string.Empty,
            TopicLabel = EvidenceBankTopics.LabelOf(f.Topic),
            Content = f.Content ?? string.Empty,
            Citation = f.Citation,
            Publisher = f.Publisher,
            Url = f.Url,
            PublishedDate = ParseDate(f.PublishedDate),
            Score = f.Score,
        };

        private static EvidenceItemDto ToDto(SavedEvidence s) => new()
        {
            FactId = s.FactId,
            Topic = s.Topic,
            TopicLabel = EvidenceBankTopics.LabelOf(s.Topic),
            Content = s.Content,
            Citation = s.Citation,
            Publisher = s.Publisher,
            Url = s.Url,
            PublishedDate = s.PublishedDate,
            IsSaved = true,
            SavedAt = s.SavedAt,
        };

        private static DateOnly? ParseDate(string? value) => DateOnly.TryParse(value, out var d) ? d : null;

        private static string? Truncate(string? value, int max) => value == null ? null : value.Length <= max ? value : value[..max];

        // ---- evaluator payloads (snake_case) ----
        private sealed class EvaluatorFact
        {
            public string? Id { get; set; }
            public string? Topic { get; set; }
            public string? Content { get; set; }
            public string? Citation { get; set; }
            public string? Publisher { get; set; }
            public string? Url { get; set; }
            public string? PublishedDate { get; set; }
            public double? Score { get; set; }
        }

        private sealed class EvaluatorPage
        {
            public List<EvaluatorFact> Items { get; set; } = new();
            public int? Total { get; set; }
            public bool HasMore { get; set; }
        }

        private sealed class EvaluatorTopics
        {
            public List<EvaluatorTopicCount> Items { get; set; } = new();
        }

        private sealed class EvaluatorTopicCount
        {
            public string Topic { get; set; } = string.Empty;
            public int Count { get; set; }
        }
    }
}
