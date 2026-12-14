using System;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.KnowledgeBase;
using SystemService.BLL.DTOs.Identity;
using SystemService.BLL.Services.KnowledgeBase.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;

namespace SystemService.Controllers
{
    [ApiController]
    [Route("api/knowledge-base")]
    [Authorize(Roles = "Organizer,Admin")]
    public class KnowledgeBaseController : ControllerBase
    {
        private readonly IKnowledgeBaseService _knowledgeBaseService;
        private readonly SystemDbContext _db;
        private readonly INotificationService? _notifications;

        public KnowledgeBaseController(
            IKnowledgeBaseService knowledgeBaseService,
            SystemDbContext db,
            INotificationService? notifications = null)
        {
            _knowledgeBaseService = knowledgeBaseService;
            _db = db;
            _notifications = notifications;
        }

        private static int TryGetInt(JsonElement data, string propertyName, int fallback = 0)
        {
            if (data.ValueKind == JsonValueKind.Object &&
                data.TryGetProperty(propertyName, out var prop) &&
                prop.ValueKind == JsonValueKind.Number &&
                prop.TryGetInt32(out var val))
            {
                return val;
            }
            return fallback;
        }

        private int? GetCurrentUserId()
            => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        private async Task<(bool Allowed, bool IsAdmin, int? UserId, IActionResult? DeniedResult)> EnsureAdminOrTier2OrganizerAsync(
            string actionLabel,
            CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (User.IsInRole("Admin") || User.IsInRole("Administrator"))
            {
                return (true, true, userId, null);
            }

            if (!userId.HasValue)
            {
                return (false, false, null, Unauthorized(ApiResponse<object>.FailureResponse("Phiên đăng nhập không hợp lệ.")));
            }

            var user = await _db.Users.AsNoTracking()
                .Where(u => u.UserId == userId.Value)
                .Select(u => new { u.OrganizerVerificationStatus, u.CanJudgeMatches })
                .FirstOrDefaultAsync(cancellationToken);

            if (user == null || OrganizerVerificationStatuses.IsBlockedFromJudgingOverride(user.OrganizerVerificationStatus, user.CanJudgeMatches))
            {
                return (
                    false,
                    false,
                    userId,
                    StatusCode(
                        StatusCodes.Status403Forbidden,
                        ApiResponse<object>.FailureResponse(
                            $"Chỉ Quản trị viên hoặc Ban tổ chức Bậc 2 (đã xác minh năng lực chuyên môn) mới có quyền {actionLabel} trong Kho tri thức RAG.")));
            }

            return (true, false, userId, null);
        }

        [HttpGet("stats")]
        public async Task<IActionResult> GetStats(CancellationToken cancellationToken)
        {
            var (code, body) = await _knowledgeBaseService.GetStatsAsync(cancellationToken);
            return StatusCode(code, body);
        }

        [HttpGet("sources")]
        public async Task<IActionResult> ListSources(
            [FromQuery] string? topic,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            CancellationToken cancellationToken = default)
        {
            var (code, body) = await _knowledgeBaseService.ListSourcesAsync(topic, page, pageSize, cancellationToken);
            return StatusCode(code, body);
        }

        [HttpPost("sources")]
        public async Task<IActionResult> CreateSource(
            [FromBody] CreateKnowledgeSourceRequest request,
            CancellationToken cancellationToken)
        {
            var (allowed, isAdmin, userId, denied) = await EnsureAdminOrTier2OrganizerAsync("thêm nguồn tri thức", cancellationToken);
            if (!allowed) return denied!;

            request.CreatedByUserId = userId;
            if (!isAdmin)
            {
                request.AutoApprove = false;
            }
            var (code, body) = await _knowledgeBaseService.CreateSourceAsync(request, cancellationToken);
            if (code >= 200 && code < 300 && body.Success && userId.HasValue && _notifications != null)
            {
                var createdFacts = TryGetInt(body.Data, "created_facts");
                var skippedDups = TryGetInt(body.Data, "skipped_duplicates");
                await _notifications.NotifyAsync(
                    userId.Value,
                    Notices.KnowledgeBaseSourceIngested(
                        request.Title ?? "Nguồn tri thức mới",
                        1,
                        createdFacts,
                        skippedDups,
                        0,
                        isAdmin),
                    CancellationToken.None);
            }
            return StatusCode(code, body);
        }

        [HttpGet("template")]
        public async Task<IActionResult> DownloadTemplate(CancellationToken cancellationToken)
        {
            var (code, bytes, contentType, error) = await _knowledgeBaseService.DownloadTemplateAsync(cancellationToken);
            if (bytes == null)
            {
                return StatusCode(code, ApiResponse<object>.FailureResponse(error ?? "Không thể tải file mẫu."));
            }
            return File(bytes, contentType, "knowledge_base_template.xlsx");
        }

        public sealed class UploadKnowledgeSourceFormRequest
        {
            public IFormFile? File { get; set; }
            public string? Topic { get; set; }
            public string? Title { get; set; }
            public string? Url { get; set; }
            public string? Citation { get; set; }
            public string? PublishedDate { get; set; }
            public bool AutoApprove { get; set; } = false;
            public int ChunkSentences { get; set; } = 3;
            public int ChunkOverlap { get; set; } = 1;
        }

        [HttpPost("sources/upload")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(16 * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = 16 * 1024 * 1024)]
        public async Task<IActionResult> UploadSourceFile(
            [FromForm] UploadKnowledgeSourceFormRequest form,
            CancellationToken cancellationToken = default)
        {
            var (allowed, isAdmin, userId, denied) = await EnsureAdminOrTier2OrganizerAsync("tải lên nguồn tri thức", cancellationToken);
            if (!allowed) return denied!;

            if (form.File == null || form.File.Length == 0)
            {
                return BadRequest(ApiResponse<object>.FailureResponse("Vui lòng chọn file (.xlsx, .csv, .docx, .txt) để tải lên."));
            }

            await using var stream = form.File.OpenReadStream();
            var (code, body) = await _knowledgeBaseService.UploadSourceFileAsync(
                stream,
                form.File.FileName,
                form.File.ContentType,
                form.Topic,
                form.Title,
                form.Url,
                form.Citation,
                form.PublishedDate,
                isAdmin && form.AutoApprove,
                form.ChunkSentences,
                form.ChunkOverlap,
                userId,
                cancellationToken);
            if (code >= 200 && code < 300 && body.Success && userId.HasValue && _notifications != null)
            {
                var createdSources = TryGetInt(body.Data, "created_sources", 1);
                var createdFacts = TryGetInt(body.Data, "created_facts");
                var skippedDups = TryGetInt(body.Data, "skipped_duplicates");
                var skippedRows = TryGetInt(body.Data, "skipped_rows");
                await _notifications.NotifyAsync(
                    userId.Value,
                    Notices.KnowledgeBaseSourceIngested(
                        form.File.FileName,
                        createdSources,
                        createdFacts,
                        skippedDups,
                        skippedRows,
                        isAdmin),
                    CancellationToken.None);
            }
            return StatusCode(code, body);
        }

        [HttpDelete("sources/{sourceId:guid}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DeleteSource(Guid sourceId, CancellationToken cancellationToken)
        {
            var (code, body) = await _knowledgeBaseService.DeleteSourceAsync(sourceId, cancellationToken);
            return StatusCode(code, body);
        }

        [HttpGet("reviewers")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> ListReviewers(CancellationToken cancellationToken)
        {
            var reviewers = await _db.Users.AsNoTracking()
                .Where(u => u.IsActive &&
                            u.OrganizerVerificationStatus == OrganizerVerificationStatuses.Verified &&
                            u.CanJudgeMatches)
                .OrderBy(u => u.FullName)
                .Select(u => new
                {
                    userId = u.UserId,
                    fullName = u.FullName,
                    email = u.Email,
                })
                .ToListAsync(cancellationToken);

            return Ok(ApiResponse<object>.SuccessResponse(reviewers, "Success"));
        }

        [HttpGet("facts")]
        public async Task<IActionResult> ListFacts(
            [FromQuery] string? topic,
            [FromQuery] string? status,
            [FromQuery] Guid? sourceId,
            [FromQuery] string? q,
            [FromQuery] int? createdByUserId = null,
            [FromQuery] int? reviewedByUserId = null,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            CancellationToken cancellationToken = default)
        {
            var isAdmin = User.IsInRole("Admin") || User.IsInRole("Administrator");
            var currentUserId = GetCurrentUserId();
            var effectiveCreatedBy = isAdmin ? createdByUserId : (createdByUserId.HasValue ? currentUserId : null);
            var effectiveReviewedBy = isAdmin ? reviewedByUserId : (reviewedByUserId.HasValue ? currentUserId : null);

            var (code, body) = await _knowledgeBaseService.ListFactsAsync(
                topic, status, sourceId, q, page, pageSize, effectiveCreatedBy, effectiveReviewedBy, cancellationToken);
            return StatusCode(code, body);
        }

        [HttpPatch("facts/{factId:guid}")]
        [Authorize(Roles = "Organizer,Admin")]
        public async Task<IActionResult> UpdateFact(
            Guid factId,
            [FromBody] UpdateFactRequest request,
            CancellationToken cancellationToken)
        {
            var (allowed, isAdmin, userId, denied) = await EnsureAdminOrTier2OrganizerAsync("chỉnh sửa dẫn chứng", cancellationToken);
            if (!allowed) return denied!;

            request.ActorUserId = isAdmin ? null : userId;
            var (code, body) = await _knowledgeBaseService.UpdateFactAsync(factId, request, cancellationToken);
            if (code >= 200 && code < 300 && body.Success && userId.HasValue && _notifications != null)
            {
                await _notifications.NotifyAsync(
                    userId.Value,
                    Notices.KnowledgeBaseFactUpdated(isAdmin),
                    CancellationToken.None);
            }
            return StatusCode(code, body);
        }

        [HttpPatch("facts/{factId:guid}/status")]
        [Authorize(Roles = "Organizer,Admin")]
        public async Task<IActionResult> UpdateFactStatus(
            Guid factId,
            [FromBody] UpdateFactStatusRequest request,
            CancellationToken cancellationToken)
        {
            var (allowed, _, userId, denied) = await EnsureAdminOrTier2OrganizerAsync("duyệt hoặc từ chối dẫn chứng", cancellationToken);
            if (!allowed) return denied!;

            request.ReviewerUserId = userId;
            var (code, body) = await _knowledgeBaseService.UpdateFactStatusAsync(factId, request, cancellationToken);
            return StatusCode(code, body);
        }

        [HttpPost("facts/batch-status")]
        [Authorize(Roles = "Organizer,Admin")]
        public async Task<IActionResult> BatchUpdateFactStatus(
            [FromBody] BatchUpdateFactStatusRequest request,
            CancellationToken cancellationToken)
        {
            var (allowed, _, userId, denied) = await EnsureAdminOrTier2OrganizerAsync("duyệt hàng loạt dẫn chứng", cancellationToken);
            if (!allowed) return denied!;

            request.ReviewerUserId = userId;
            var (code, body) = await _knowledgeBaseService.BatchUpdateFactStatusAsync(request, cancellationToken);
            return StatusCode(code, body);
        }

        [HttpDelete("facts/{factId:guid}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DeleteFact(Guid factId, CancellationToken cancellationToken)
        {
            var (code, body) = await _knowledgeBaseService.DeleteFactAsync(factId, cancellationToken);
            return StatusCode(code, body);
        }
    }
}

