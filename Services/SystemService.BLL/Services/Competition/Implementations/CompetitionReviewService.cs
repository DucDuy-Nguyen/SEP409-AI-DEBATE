using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Review;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Competition.Review;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.BLL.Services.Competition.Implementations
{
    public sealed class CompetitionReviewService : ICompetitionReviewService
    {
        private const int MaxNoteLength = 1000;
        private const int MaxDocumentNoteLength = 500;
        private const int MaxPageSize = 50;
        internal const string ChampionCertificateDocumentType = "CHAMPION_CERTIFICATE";
        private const int MaxChampionCertificatesPerCompetition = 5;

        /// <summary>Accepted files: content type → extension of the stored file.</summary>
        private static readonly Dictionary<string, string> AllowedTypes = new()
        {
            ["application/pdf"] = ".pdf",
            ["image/png"] = ".png",
            ["image/jpeg"] = ".jpg",
            ["application/msword"] = ".doc",
            ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"] = ".docx",
        };

        /// <summary>Competitions that are over: nothing to review.</summary>
        private static readonly string[] ClosedStatuses = { "Completed", "Cancelled" };

        private readonly SystemDbContext _db;
        private readonly IMediaStorage _storage;
        private readonly INotificationService? _notifications;
        private readonly CompetitionReviewOptions _options;
        private readonly SystemService.BLL.Services.Terms.ITermsService? _terms;
        private readonly ICompetitionRealtimeNotifier? _notifier;
        private readonly ICertificateService? _certificates;
        private readonly IEntitlementService? _entitlements;

        public CompetitionReviewService(
            SystemDbContext db,
            IMediaStorage storage,
            INotificationService? notifications = null,
            CompetitionReviewOptions? options = null,
            SystemService.BLL.Services.Terms.ITermsService? terms = null,
            ICompetitionRealtimeNotifier? notifier = null,
            ICertificateService? certificates = null,
            IEntitlementService? entitlements = null)
        {
            _entitlements = entitlements;
            _terms = terms;
            _db = db;
            _storage = storage;
            _notifications = notifications;
            _options = options ?? new CompetitionReviewOptions();
            _notifier = notifier;
            _certificates = certificates;
        }

        // ================================================================ organizer

        public async Task<ApiResponse<CompetitionReviewResponse>> GetReviewAsync(int userId, bool isAdmin, int competitionId, CancellationToken ct = default)
        {
            var competition = await _db.Competitions.AsNoTracking().FirstOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return NotFound<CompetitionReviewResponse>();
            if (competition.CreatedBy != userId && !isAdmin) return Forbidden<CompetitionReviewResponse>();
            return ApiResponse<CompetitionReviewResponse>.SuccessResponse(await BuildReviewAsync(competition, ct));
        }

        public async Task<ApiResponse<CompetitionDocumentDto>> UploadDocumentAsync(int userId, int competitionId, string? documentType, string? note,
            string? fileName, string? contentType, long length, Stream content, CancellationToken ct = default)
        {
            var type = CompetitionDocumentTypes.Normalize(documentType);
            if (type == null)
                return Bad<CompetitionDocumentDto>($"Loại giấy tờ không hợp lệ. Chọn một trong: {string.Join(", ", CompetitionDocumentTypes.All.Keys)}.");

            var mime = (contentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
            if (!AllowedTypes.TryGetValue(mime, out var extension))
                return Bad<CompetitionDocumentDto>("Chỉ nhận file PDF, Word (.doc, .docx) hoặc ảnh (PNG, JPG).");
            if (length <= 0 || length > _options.MaxDocumentBytes)
                return Bad<CompetitionDocumentDto>($"File phải lớn hơn 0 và không quá {_options.MaxDocumentBytes / (1024 * 1024)} MB.");
            if (note?.Trim().Length > MaxDocumentNoteLength)
                return Bad<CompetitionDocumentDto>($"Ghi chú tối đa {MaxDocumentNoteLength} ký tự.");

            var competition = await _db.Competitions.FirstOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return NotFound<CompetitionDocumentDto>();
            if (competition.CreatedBy != userId) return Forbidden<CompetitionDocumentDto>();
            if (!CanEdit(competition))
                return Conflict<CompetitionDocumentDto>(LockedMessage(competition));

            var count = await _db.CompetitionDocuments.CountAsync(
                d => d.CompetitionId == competitionId && d.DocumentType != ChampionCertificateDocumentType, ct);
            if (count >= _options.MaxDocumentsPerCompetition)
                return Conflict<CompetitionDocumentDto>($"Mỗi giải tối đa {_options.MaxDocumentsPerCompetition} giấy tờ. Hãy xóa bớt trước khi tải thêm.");

            // The content type comes from the client: check the file signature before storing it
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, ct);
            if (buffer.Length != length)
                return Bad<CompetitionDocumentDto>("Dung lượng file không khớp với dữ liệu gửi lên.");
            if (!HasSignatureOf(mime, buffer.GetBuffer().AsSpan(0, (int)Math.Min(buffer.Length, 8))))
                return Bad<CompetitionDocumentDto>("Nội dung file không đúng định dạng đã khai báo.");
            buffer.Position = 0;

            var key = $"competitions/{competitionId}/documents/{Guid.NewGuid():N}{extension}";
            await _storage.SaveAsync(key, buffer, ct);

            var document = new CompetitionDocument
            {
                CompetitionId = competitionId,
                UploadedBy = userId,
                DocumentType = type,
                FileName = CleanFileName(fileName, extension),
                ContentType = mime,
                SizeBytes = length,
                StorageKey = key,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                UploadedAt = DateTime.UtcNow,
            };
            _db.CompetitionDocuments.Add(document);
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch
            {
                await _storage.DeleteAsync(key, CancellationToken.None); // no orphan file
                throw;
            }

            return ApiResponse<CompetitionDocumentDto>.SuccessResponse(MapDocument(document), "Đã tải giấy tờ lên.");
        }

        public async Task<ApiResponse<object>> DeleteDocumentAsync(int userId, int competitionId, long documentId, CancellationToken ct = default)
        {
            var document = await _db.CompetitionDocuments.Include(d => d.Competition)
                .FirstOrDefaultAsync(d => d.CompetitionDocumentId == documentId && d.CompetitionId == competitionId, ct);
            if (document == null) return NotFound<object>("Không tìm thấy giấy tờ.");
            if (document.Competition.CreatedBy != userId) return Forbidden<object>();
            if (!CanEdit(document.Competition)) return Conflict<object>(LockedMessage(document.Competition));

            _db.CompetitionDocuments.Remove(document);
            await _db.SaveChangesAsync(ct);
            await _storage.DeleteAsync(document.StorageKey, CancellationToken.None);
            return ApiResponse<object>.SuccessResponse(new { documentId }, "Đã xóa giấy tờ.");
        }

        public async Task<ApiResponse<DocumentContent>> OpenDocumentAsync(int userId, bool isAdmin, int competitionId, long documentId, CancellationToken ct = default)
        {
            var document = await _db.CompetitionDocuments.AsNoTracking().Include(d => d.Competition)
                .FirstOrDefaultAsync(d => d.CompetitionDocumentId == documentId && d.CompetitionId == competitionId, ct);
            if (document == null) return NotFound<DocumentContent>("Không tìm thấy giấy tờ.");
            if (document.Competition.CreatedBy != userId && !isAdmin) return Forbidden<DocumentContent>();

            var stream = await _storage.OpenReadAsync(document.StorageKey, ct);
            if (stream == null) return NotFound<DocumentContent>("File không còn trên máy chủ.");
            return ApiResponse<DocumentContent>.SuccessResponse(new DocumentContent(stream, document.ContentType, document.FileName));
        }

        public async Task<ApiResponse<CompetitionReviewResponse>> SubmitAsync(int userId, int competitionId, SubmitCompetitionReviewRequest request, CancellationToken ct = default)
        {
            var note = request?.Note?.Trim();
            if (note?.Length > MaxNoteLength) return Bad<CompetitionReviewResponse>($"Lời nhắn tối đa {MaxNoteLength} ký tự.");

            var competition = await _db.Competitions.Include(c => c.Creator).FirstOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return NotFound<CompetitionReviewResponse>();
            if (competition.CreatedBy != userId) return Forbidden<CompetitionReviewResponse>();
            if (ClosedStatuses.Contains(competition.Status))
                return Conflict<CompetitionReviewResponse>("Giải đã kết thúc hoặc đã hủy, không thể gửi duyệt.");
            if (!CanEdit(competition))
                return Conflict<CompetitionReviewResponse>(LockedMessage(competition));

            if (_terms != null && !await _terms.HasAcceptedOrganizerTermsAsync(userId, ct))
                return ApiResponse<CompetitionReviewResponse>.FailureWithCode("Hãy đọc và xác nhận Quy định dành cho ban tổ chức trước khi tạo hoặc gửi duyệt giải.",
                    SystemService.BLL.Services.Terms.TermsErrorCodes.OrganizerTermsRequired, CompetitionErrorCodes.Conflict);

            var missing = await MissingTypesAsync(competitionId, ct);
            if (missing.Count > 0)
                return Conflict<CompetitionReviewResponse>(
                    $"Còn thiếu giấy tờ: {string.Join(", ", missing.Select(CompetitionDocumentTypes.LabelOf))}.");

            // The right is charged on approval: make sure there is still one to charge before the admins spend time on it
            var rightProblem = await OrganizerRightProblemAsync(competition, ct);
            if (rightProblem != null)
                return Conflict<CompetitionReviewResponse>(rightProblem + " Hãy mua thêm gói Organizer rồi gửi duyệt lại.");

            var now = DateTime.UtcNow;
            competition.ApprovalStatus = CompetitionApprovalStatuses.Pending;
            competition.SubmittedForReviewAt = now;
            competition.ExpectedReviewBy = ReviewSchedule.AddWorkingDays(now, _options.ExpectedWorkingDays, _options.Holidays);
            competition.ReviewRequestNote = string.IsNullOrEmpty(note) ? null : note;
            competition.ReviewedAt = null;
            competition.ReviewedBy = null;
            competition.ReviewNote = null;
            competition.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);

            if (_notifications != null)
            {
                var admins = await AdminIdsAsync(ct);
                await _notifications.NotifyAsync(admins,
                    Notices.CompetitionReviewSubmitted(competitionId, competition.Title, competition.Creator?.FullName, competition.ExpectedReviewBy.Value), ct);
            }
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "review", new { approvalStatus = competition.ApprovalStatus }, ct);

            return ApiResponse<CompetitionReviewResponse>.SuccessResponse(await BuildReviewAsync(competition, ct), "Đã gửi giải để duyệt.");
        }

        public async Task<ApiResponse<CompetitionReviewResponse>> WithdrawAsync(int userId, int competitionId, CancellationToken ct = default)
        {
            var competition = await _db.Competitions.FirstOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return NotFound<CompetitionReviewResponse>();
            if (competition.CreatedBy != userId) return Forbidden<CompetitionReviewResponse>();
            if (ClosedStatuses.Contains(competition.Status))
                return Conflict<CompetitionReviewResponse>("Giải đã kết thúc hoặc đã hủy.");
            if (competition.ApprovalStatus != CompetitionApprovalStatuses.Pending)
                return Conflict<CompetitionReviewResponse>("Chỉ rút lại được khi giải đang chờ duyệt.");

            competition.ApprovalStatus = CompetitionApprovalStatuses.NotSubmitted;
            competition.SubmittedForReviewAt = null;
            competition.ExpectedReviewBy = null;
            competition.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "review", new { approvalStatus = competition.ApprovalStatus }, ct);
            return ApiResponse<CompetitionReviewResponse>.SuccessResponse(await BuildReviewAsync(competition, ct), "Đã rút lại yêu cầu duyệt.");
        }

        // ================================================================ admin

        public async Task<ApiResponse<AdminCompetitionReviewListResponse>> ListForAdminAsync(string? approvalStatus, string? keyword, int page, int pageSize, CancellationToken ct = default)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, MaxPageSize);
            var now = DateTime.UtcNow;

            var status = string.IsNullOrWhiteSpace(approvalStatus) ? CompetitionApprovalStatuses.Pending : approvalStatus.Trim();
            var query = _db.Competitions.AsNoTracking().Where(c => !ClosedStatuses.Contains(c.Status) || c.ApprovalStatus != CompetitionApprovalStatuses.Pending);
            if (!status.Equals("All", StringComparison.OrdinalIgnoreCase))
                query = query.Where(c => c.ApprovalStatus == status);
            else
                query = query.Where(c => c.SubmittedForReviewAt != null);
            if (!string.IsNullOrWhiteSpace(keyword))
            {
                var k = keyword.Trim();
                query = query.Where(c => c.Title.Contains(k) || c.Creator.FullName.Contains(k) || c.Creator.Email.Contains(k));
            }

            var total = await query.CountAsync(ct);
            // Pending: the oldest due first. Decided: the latest decision first.
            var ordered = status == CompetitionApprovalStatuses.Pending
                ? query.OrderBy(c => c.ExpectedReviewBy).ThenBy(c => c.CompetitionId)
                : query.OrderByDescending(c => c.ReviewedAt ?? c.SubmittedForReviewAt).ThenByDescending(c => c.CompetitionId);
            var rows = await ordered
                .Skip((page - 1) * pageSize).Take(pageSize)
                .Select(c => new
                {
                    Dto = new AdminCompetitionReviewItem
                    {
                        CompetitionId = c.CompetitionId,
                        Title = c.Title,
                        CompetitionType = c.CompetitionType,
                        Status = c.Status,
                        ApprovalStatus = c.ApprovalStatus,
                        OrganizerId = c.CreatedBy,
                        OrganizerName = c.Creator.FullName,
                        OrganizerEmail = c.Creator.Email,
                        SubmittedAt = c.SubmittedForReviewAt,
                        ExpectedReviewBy = c.ExpectedReviewBy,
                        IsOverdue = c.ApprovalStatus == CompetitionApprovalStatuses.Pending && c.ExpectedReviewBy != null && c.ExpectedReviewBy < now,
                        RegistrationStart = c.RegistrationStart,
                        StartDate = c.StartDate,
                        DocumentCount = c.Documents.Count,
                        ReviewedAt = c.ReviewedAt,
                        ImageUpdatedAt = c.ImageUpdatedAt,
                    },
                    c.ImageKey,
                })
                .ToListAsync(ct);

            foreach (var r in rows)
            {
                r.Dto.ImageUrl = CompetitionImages.UrlOf(r.Dto.CompetitionId, r.ImageKey, r.Dto.ImageUpdatedAt);
            }
            var items = rows.Select(r => r.Dto).ToList();

            var pending = _db.Competitions.AsNoTracking()
                .Where(c => c.ApprovalStatus == CompetitionApprovalStatuses.Pending && !ClosedStatuses.Contains(c.Status));
            return ApiResponse<AdminCompetitionReviewListResponse>.SuccessResponse(new AdminCompetitionReviewListResponse
            {
                Items = items,
                TotalCount = total,
                Page = page,
                PageSize = pageSize,
                PendingCount = await pending.CountAsync(ct),
                OverdueCount = await pending.CountAsync(c => c.ExpectedReviewBy != null && c.ExpectedReviewBy < now, ct),
            });
        }

        public async Task<ApiResponse<AdminCompetitionReviewDetail>> GetForAdminAsync(int competitionId, CancellationToken ct = default)
        {
            var c = await _db.Competitions.AsNoTracking().Include(x => x.Creator).Include(x => x.Format)
                .FirstOrDefaultAsync(x => x.CompetitionId == competitionId, ct);
            if (c == null) return NotFound<AdminCompetitionReviewDetail>();

            return ApiResponse<AdminCompetitionReviewDetail>.SuccessResponse(new AdminCompetitionReviewDetail
            {
                Competition = new AdminCompetitionInfo
                {
                    CompetitionId = c.CompetitionId,
                    Title = c.Title,
                    ImageUrl = CompetitionImages.UrlOf(c.CompetitionId, c.ImageKey, c.ImageUpdatedAt),
                    Description = c.Description,
                    CompetitionType = c.CompetitionType,
                    Status = c.Status,
                    ApprovalStatus = c.ApprovalStatus,
                    FormatId = c.FormatId,
                    FormatName = c.Format?.FormatName,
                    MaxParticipants = c.MaxParticipants,
                    RegistrationStart = c.RegistrationStart,
                    RegistrationEnd = c.RegistrationEnd,
                    StartDate = c.StartDate,
                    EndDate = c.EndDate,
                    StartedAt = c.StartedAt,
                    CompletedAt = c.CompletedAt,
                    IsPublic = c.IsPublic,
                    AllowSpectators = c.AllowSpectators,
                    ForfeitAfterMinutes = c.ForfeitAfterMinutes,
                    CreatedAt = c.CreatedAt,
                    UpdatedAt = c.UpdatedAt,
                    ImageUpdatedAt = c.ImageUpdatedAt,
                },
                Organizer = new AdminOrganizerInfo
                {
                    UserId = c.CreatedBy,
                    FullName = c.Creator?.FullName ?? string.Empty,
                    Email = c.Creator?.Email,
                    PhoneNumber = c.Creator?.PhoneNumber,
                    UserCode = c.Creator?.UserCode,
                },
                Review = await BuildReviewAsync(c, ct),
            });
        }

        public Task<ApiResponse<CompetitionReviewResponse>> ApproveAsync(int adminId, int competitionId, CompetitionReviewDecisionRequest request, CancellationToken ct = default)
            => DecideAsync(adminId, competitionId, request?.Note, approve: true, ct);

        public Task<ApiResponse<CompetitionReviewResponse>> RejectAsync(int adminId, int competitionId, CompetitionReviewDecisionRequest request, CancellationToken ct = default)
            => DecideAsync(adminId, competitionId, request?.Note, approve: false, ct);

        private async Task<ApiResponse<CompetitionReviewResponse>> DecideAsync(int adminId, int competitionId, string? note, bool approve, CancellationToken ct)
        {
            note = note?.Trim();
            if (!approve && string.IsNullOrEmpty(note)) return Bad<CompetitionReviewResponse>("Hãy nhập lý do từ chối để ban tổ chức biết cần sửa gì.");
            if (note?.Length > MaxNoteLength) return Bad<CompetitionReviewResponse>($"Ghi chú tối đa {MaxNoteLength} ký tự.");

            // Approving charges the organizer right (none is charged when the competition is created): the charge and the
            // approval are saved together. The row stays locked until the commit, so two admins approving at once (or a
            // double click) cannot charge twice: the second one waits, then sees it is no longer pending.
            // On the InMemory test database there is no transaction; the steps then simply run in order.
            await using var tx = approve && _db.Database.IsRelational() ? await _db.Database.BeginTransactionAsync(ct) : null;
            var competition = approve && _db.Database.IsSqlServer()
                ? await _db.Competitions
                    .FromSqlInterpolated($"SELECT * FROM Competitions WITH (UPDLOCK, ROWLOCK) WHERE CompetitionId = {competitionId}")
                    .FirstOrDefaultAsync(ct)
                : await _db.Competitions.FirstOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return NotFound<CompetitionReviewResponse>();
            if (competition.ApprovalStatus != CompetitionApprovalStatuses.Pending)
                return Conflict<CompetitionReviewResponse>("Giải không ở trạng thái chờ duyệt (có thể đã được xử lý hoặc ban tổ chức đã rút lại).");
            if (ClosedStatuses.Contains(competition.Status))
                return Conflict<CompetitionReviewResponse>("Giải đã kết thúc hoặc đã hủy.");

            if (approve && _entitlements != null)
            {
                if (!TryResolveScale(competition, out var scale))
                    return Conflict<CompetitionReviewResponse>("Quy mô giải không hợp lệ nên chưa thể duyệt.");
                // Idempotent: a competition charged when it was created (before this rule) is not charged again.
                // It also sends the realtime "rights changed" event to the organizer.
                var charge = await _entitlements.ConsumeOrganizerRightAsync(competition.CreatedBy, scale, competitionId, ct);
                if (!charge.Success)
                {
                    if (tx != null) await tx.RollbackAsync(ct);
                    return Conflict<CompetitionReviewResponse>(
                        $"Ban tổ chức không còn quyền tổ chức giải quy mô {scale} nên chưa thể duyệt. Hãy báo họ mua thêm gói Organizer, hoặc từ chối giải.");
                }
            }

            var now = DateTime.UtcNow;
            competition.ApprovalStatus = approve ? CompetitionApprovalStatuses.Approved : CompetitionApprovalStatuses.Rejected;
            competition.ReviewedAt = now;
            competition.ReviewedBy = adminId;
            competition.ReviewNote = string.IsNullOrEmpty(note) ? null : note;
            competition.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
            if (tx != null) await tx.CommitAsync(ct);

            if (_notifications != null)
                await _notifications.NotifyAsync(competition.CreatedBy, approve
                    ? Notices.CompetitionApproved(competitionId, competition.Title, note)
                    : Notices.CompetitionReviewRejected(competitionId, competition.Title, note), ct);
            if (_notifier != null)
            {
                if (approve)
                    await _notifier.NotifyCompetitionListChangedAsync(competitionId, "approved", competition.Status, ct);
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "review", new { approvalStatus = competition.ApprovalStatus }, ct);
            }

            return ApiResponse<CompetitionReviewResponse>.SuccessResponse(await BuildReviewAsync(competition, ct),
                approve ? "Đã duyệt giải." : "Đã từ chối giải.");
        }

        private static bool TryResolveScale(CompetitionEntity competition, out string scale)
            => CreditRuleCodes.TryResolveCompetitionScale(
                competition.CompetitionType, competition.MaxParticipants, null, out scale, out _, out _, out _, out _);

        /// <summary>Null when the organizer still owns a right for the competition's scale (or rights are not checked).</summary>
        private async Task<string?> OrganizerRightProblemAsync(CompetitionEntity competition, CancellationToken ct)
        {
            if (_entitlements == null) return null;
            // Already charged (created before rights were charged on approval): nothing more is needed
            if (await _db.PackageUsageTransactions.AnyAsync(u =>
                    u.UsageType == PackageConstants.UsageTypeCreateCompetition
                    && u.ReferenceType == PackageConstants.ReferenceTypeCompetition
                    && u.ReferenceId == competition.CompetitionId
                    && u.Status == PackageConstants.UsageStatusConsumed, ct))
                return null;
            if (!TryResolveScale(competition, out var scale)) return "Quy mô giải không hợp lệ.";

            var owned = await _entitlements.GetMyOrganizerEntitlementsAsync(competition.CreatedBy, ct);
            var eligible = PackageConstants.GetEligibleOrganizerScalesInPriorityOrder(scale);
            bool hasRight = owned.Success && owned.Data != null && owned.Data.Entitlements.Any(e =>
                e.RemainingUses > 0 && e.CompetitionScale != null && eligible.Contains(e.CompetitionScale));
            return hasRight ? null : $"Bạn không còn quyền tổ chức giải quy mô {scale}.";
        }

        // ================================================================ champion certificates

        public async Task<ApiResponse<List<CompetitionDocumentDto>>> GetChampionCertificatesAsync(int userId, bool isAdmin, int competitionId, CancellationToken ct = default)
        {
            var competition = await _db.Competitions.AsNoTracking().FirstOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return NotFound<List<CompetitionDocumentDto>>();
            if (!await CanViewChampionCertificateAsync(competition, userId, isAdmin, ct))
                return Forbidden<List<CompetitionDocumentDto>>();

            bool isOwnerOrAdmin = isAdmin || competition.CreatedBy == userId;
            var query = _db.CompetitionDocuments.AsNoTracking()
                .Include(d => d.Recipient)
                .Where(d => d.CompetitionId == competitionId && d.DocumentType == ChampionCertificateDocumentType);
            if (!isOwnerOrAdmin)
            {
                // Non-organizers only see supplementary certificates explicitly published to them
                query = query.Where(d => d.IsPublished && d.RecipientUserId == userId);
            }

            var docs = await query
                .OrderByDescending(d => d.UploadedAt).ThenByDescending(d => d.CompetitionDocumentId)
                .ToListAsync(ct);

            return ApiResponse<List<CompetitionDocumentDto>>.SuccessResponse(docs.Select(MapChampionCertificate).ToList());
        }

        public async Task<ApiResponse<CompetitionDocumentDto>> UploadChampionCertificateAsync(int userId, int competitionId, string? note,
            string? fileName, string? contentType, long length, Stream content, CancellationToken ct = default,
            int? recipientUserId = null, string? achievement = null)
        {
            var mime = (contentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
            if (!AllowedTypes.TryGetValue(mime, out var extension))
                return Bad<CompetitionDocumentDto>("Chỉ nhận ảnh (PNG, JPG) hoặc file (PDF, DOC, DOCX).");
            if (length <= 0 || length > _options.MaxDocumentBytes)
                return Bad<CompetitionDocumentDto>($"File phải lớn hơn 0 và không quá {_options.MaxDocumentBytes / (1024 * 1024)} MB.");
            if (note?.Trim().Length > MaxDocumentNoteLength)
                return Bad<CompetitionDocumentDto>($"Ghi chú tối đa {MaxDocumentNoteLength} ký tự.");

            var competition = await _db.Competitions.FirstOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return NotFound<CompetitionDocumentDto>();
            if (competition.CreatedBy != userId) return Forbidden<CompetitionDocumentDto>();
            if (!string.Equals(competition.Status, "Completed", StringComparison.OrdinalIgnoreCase))
                return Conflict<CompetitionDocumentDto>("Chỉ có thể tải lên giấy chứng nhận khi giải đấu đã hoàn thành.");

            var hasChampion = await _db.CompetitionMatches.AnyAsync(
                m => m.CompetitionId == competitionId
                     && m.NextMatchId == null
                     && (m.WinnerUserId != null || m.WinnerTeamId != null), ct);
            if (!hasChampion)
                return Conflict<CompetitionDocumentDto>("Giải đấu chưa xác định nhà vô địch nên chưa thể tải lên giấy chứng nhận.");

            var count = await _db.CompetitionDocuments.CountAsync(
                d => d.CompetitionId == competitionId && d.DocumentType == ChampionCertificateDocumentType, ct);
            if (count >= MaxChampionCertificatesPerCompetition)
                return Conflict<CompetitionDocumentDto>($"Mỗi giải tối đa {MaxChampionCertificatesPerCompetition} tệp giấy chứng nhận. Hãy xóa bớt trước khi tải thêm.");

            if (recipientUserId.HasValue && !await _db.Users.AnyAsync(u => u.UserId == recipientUserId.Value, ct))
                return Bad<CompetitionDocumentDto>("Không tìm thấy thí sinh được chọn.");

            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, ct);
            if (buffer.Length != length)
                return Bad<CompetitionDocumentDto>("Dung lượng file không khớp với dữ liệu gửi lên.");
            if (!HasSignatureOf(mime, buffer.GetBuffer().AsSpan(0, (int)Math.Min(buffer.Length, 8))))
                return Bad<CompetitionDocumentDto>("Nội dung file không đúng định dạng đã khai báo.");
            buffer.Position = 0;

            var key = $"competitions/{competitionId}/certificates/{Guid.NewGuid():N}{extension}";
            await _storage.SaveAsync(key, buffer, ct);

            var cleanAchievement = string.IsNullOrWhiteSpace(achievement) ? null : achievement.Trim();
            var document = new CompetitionDocument
            {
                CompetitionId = competitionId,
                UploadedBy = userId,
                DocumentType = ChampionCertificateDocumentType,
                FileName = CleanFileName(fileName, extension),
                ContentType = mime,
                SizeBytes = length,
                StorageKey = key,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                UploadedAt = DateTime.UtcNow,
                RecipientUserId = recipientUserId,
                Achievement = cleanAchievement,
                IsPublished = false,
                PublishedAt = null,
            };
            _db.CompetitionDocuments.Add(document);
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch
            {
                await _storage.DeleteAsync(key, CancellationToken.None);
                throw;
            }

            if (document.RecipientUserId.HasValue)
            {
                document.Recipient = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == document.RecipientUserId.Value, ct);
            }

            return ApiResponse<CompetitionDocumentDto>.SuccessResponse(MapChampionCertificate(document), "Đã tải tệp giấy chứng nhận lên (chưa phát hành).");
        }

        public async Task<ApiResponse<CompetitionDocumentDto>> PublishChampionCertificateAsync(
            int userId, int competitionId, long documentId, PublishChampionCertificateRequest? request = null, CancellationToken ct = default)
        {
            var document = await _db.CompetitionDocuments
                .Include(d => d.Competition)
                .Include(d => d.Recipient)
                .FirstOrDefaultAsync(d => d.CompetitionDocumentId == documentId
                    && d.CompetitionId == competitionId
                    && d.DocumentType == ChampionCertificateDocumentType, ct);
            if (document == null) return NotFound<CompetitionDocumentDto>("Không tìm thấy tệp giấy chứng nhận.");
            if (document.Competition.CreatedBy != userId) return Forbidden<CompetitionDocumentDto>();
            if (!string.Equals(document.Competition.Status, "Completed", StringComparison.OrdinalIgnoreCase))
                return Conflict<CompetitionDocumentDto>("Chỉ có thể phát hành giấy chứng nhận khi giải đấu đã hoàn thành.");

            if (request?.RecipientUserId is int reqUserId)
                document.RecipientUserId = reqUserId;
            if (!string.IsNullOrWhiteSpace(request?.Achievement))
                document.Achievement = request!.Achievement.Trim();

            if (!document.RecipientUserId.HasValue)
                return Bad<CompetitionDocumentDto>("Vui lòng chọn thí sinh nhận giấy chứng nhận trước khi phát hành.");

            var recipient = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == document.RecipientUserId.Value, ct);
            if (recipient == null)
                return Bad<CompetitionDocumentDto>("Không tìm thấy thí sinh được chọn.");

            document.IsPublished = true;
            document.PublishedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            document.Recipient = recipient;

            if (_notifications != null)
            {
                await _notifications.NotifyAsync(
                    document.RecipientUserId.Value,
                    Notices.CertificateIssued(
                        document.CompetitionDocumentId,
                        competitionId,
                        document.Competition.Title,
                        AchievementLabelOf(document.Achievement),
                        document.FileName),
                    ct);
            }
            if (_notifier != null)
            {
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "certificates", new { recipientUserId = document.RecipientUserId.Value, action = "custom_published" }, ct);
            }

            return ApiResponse<CompetitionDocumentDto>.SuccessResponse(
                MapChampionCertificate(document),
                $"Đã phát hành thêm giấy chứng nhận cho {recipient.FullName}.");
        }

        public async Task<ApiResponse<List<CompetitionDocumentDto>>> GetMyPublishedCustomCertificatesAsync(int userId, CancellationToken ct = default)
        {
            var docs = await _db.CompetitionDocuments.AsNoTracking()
                .Include(d => d.Competition)
                    .ThenInclude(c => c.Creator)
                .Include(d => d.Recipient)
                .Where(d => d.DocumentType == ChampionCertificateDocumentType
                    && d.IsPublished
                    && d.RecipientUserId == userId)
                .OrderByDescending(d => d.PublishedAt ?? d.UploadedAt)
                .ThenByDescending(d => d.CompetitionDocumentId)
                .ToListAsync(ct);

            var compIds = docs.Select(d => d.CompetitionId).Distinct().ToList();
            var orgMeta = await _db.TournamentCertificates.AsNoTracking()
                .Where(c => compIds.Contains(c.TournamentId))
                .OrderByDescending(c => c.IssuedAt)
                .Select(c => new { c.TournamentId, c.OrganizerName, c.OrganizerLogoUrl })
                .ToListAsync(ct);

            var metaByComp = orgMeta
                .GroupBy(x => x.TournamentId)
                .ToDictionary(
                    g => g.Key,
                    g => (
                        OrganizerName: g.Select(x => x.OrganizerName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)),
                        OrganizerLogoUrl: g.Select(x => x.OrganizerLogoUrl).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u))
                    ));

            var result = docs.Select(d =>
            {
                var dto = MapChampionCertificate(d);
                if (metaByComp.TryGetValue(d.CompetitionId, out var meta))
                {
                    if (!string.IsNullOrWhiteSpace(meta.OrganizerName)) dto.OrganizerName = meta.OrganizerName;
                    if (!string.IsNullOrWhiteSpace(meta.OrganizerLogoUrl)) dto.OrganizerLogoUrl = meta.OrganizerLogoUrl;
                }
                return dto;
            }).ToList();

            return ApiResponse<List<CompetitionDocumentDto>>.SuccessResponse(result);
        }

        public async Task<ApiResponse<object>> DeleteChampionCertificateAsync(int userId, int competitionId, long documentId, CancellationToken ct = default)
        {
            var document = await _db.CompetitionDocuments.Include(d => d.Competition)
                .FirstOrDefaultAsync(d => d.CompetitionDocumentId == documentId
                    && d.CompetitionId == competitionId
                    && d.DocumentType == ChampionCertificateDocumentType, ct);
            if (document == null) return NotFound<object>("Không tìm thấy giấy chứng nhận.");
            if (document.Competition.CreatedBy != userId) return Forbidden<object>();

            var wasPublished = document.IsPublished;
            var deletedRecipientId = document.RecipientUserId;
            _db.CompetitionDocuments.Remove(document);
            await _db.SaveChangesAsync(ct);
            await _storage.DeleteAsync(document.StorageKey, CancellationToken.None);
            if (wasPublished && _notifier != null)
            {
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "certificates", new { recipientUserId = deletedRecipientId, action = "custom_deleted" }, ct);
            }
            return ApiResponse<object>.SuccessResponse(new { documentId }, "Đã xóa giấy chứng nhận.");
        }

        public async Task<ApiResponse<DocumentContent>> OpenChampionCertificateAsync(int userId, bool isAdmin, int competitionId, long documentId, CancellationToken ct = default)
        {
            var document = await _db.CompetitionDocuments.AsNoTracking().Include(d => d.Competition)
                .FirstOrDefaultAsync(d => d.CompetitionDocumentId == documentId
                    && d.CompetitionId == competitionId
                    && d.DocumentType == ChampionCertificateDocumentType, ct);
            if (document == null) return NotFound<DocumentContent>("Không tìm thấy giấy chứng nhận.");
            if (!await CanViewChampionCertificateAsync(document.Competition, userId, isAdmin, ct))
                return Forbidden<DocumentContent>();

            bool isOwnerOrAdmin = isAdmin || document.Competition.CreatedBy == userId;
            if (!isOwnerOrAdmin && (!document.IsPublished || document.RecipientUserId != userId))
                return Forbidden<DocumentContent>();

            var stream = await _storage.OpenReadAsync(document.StorageKey, ct);
            if (stream == null) return NotFound<DocumentContent>("File không còn trên máy chủ.");
            return ApiResponse<DocumentContent>.SuccessResponse(new DocumentContent(stream, document.ContentType, document.FileName));
        }

        private async Task<bool> CanViewChampionCertificateAsync(CompetitionEntity competition, int userId, bool isAdmin, CancellationToken ct)
        {
            if (isAdmin || competition.CreatedBy == userId || competition.IsPublic) return true;
            var isJudge = await _db.CompetitionJudges.AnyAsync(j => j.CompetitionId == competition.CompetitionId && j.UserId == userId, ct);
            if (isJudge) return true;
            var isRegistered = await _db.CompetitionRegistrations.AnyAsync(r => r.CompetitionId == competition.CompetitionId && r.UserId == userId, ct);
            if (isRegistered) return true;
            return await _db.CompetitionTeamMembers.AnyAsync(m => m.Team.CompetitionId == competition.CompetitionId && m.UserId == userId, ct);
        }

        private static string AchievementLabelOf(string? achievement) => achievement switch
        {
            "Champion" => "Quán quân",
            "RunnerUp" => "Á quân",
            "Runner-up" => "Á quân",
            "SemiFinalist" => "Giải Ba / Bán kết",
            "QuarterFinalist" => "Tứ kết",
            "Participant" => "Chứng nhận tham gia",
            "BestSpeaker" => "Diễn giả xuất sắc",
            _ => string.IsNullOrWhiteSpace(achievement) ? "Giấy chứng nhận bổ sung" : achievement.Trim(),
        };

        private static string? ResolveOrganizerName(CompetitionEntity? competition)
        {
            if (competition?.Creator == null) return null;
            if (!string.IsNullOrWhiteSpace(competition.Creator.OrganizationName))
                return competition.Creator.OrganizationName.Trim();
            if (!string.IsNullOrWhiteSpace(competition.Creator.FullName))
                return $"Ban Tổ Chức · {competition.Creator.FullName.Trim()}";
            return null;
        }

        private static CompetitionDocumentDto MapChampionCertificate(CompetitionDocument d) => new()
        {
            DocumentId = d.CompetitionDocumentId,
            DocumentType = d.DocumentType,
            DocumentTypeLabel = AchievementLabelOf(d.Achievement),
            FileName = d.FileName,
            ContentType = d.ContentType,
            SizeBytes = d.SizeBytes,
            Note = d.Note,
            UploadedAt = d.UploadedAt,
            DownloadUrl = $"/api/competitions/{d.CompetitionId}/champion-certificates/{d.CompetitionDocumentId}/content",
            RecipientUserId = d.RecipientUserId,
            RecipientName = d.Recipient?.FullName,
            Achievement = d.Achievement,
            AchievementLabel = AchievementLabelOf(d.Achievement),
            IsPublished = d.IsPublished,
            PublishedAt = d.PublishedAt,
            CompetitionId = d.CompetitionId,
            CompetitionTitle = d.Competition?.Title,
            OrganizerName = ResolveOrganizerName(d.Competition),
        };

        // ================================================================ helpers

        /// <summary>The organizer may change the papers (and submit) before submitting and after a rejection.</summary>
        private static bool CanEdit(CompetitionEntity c)
            => !ClosedStatuses.Contains(c.Status)
               && !c.IsBlocked
               && (c.ApprovalStatus == CompetitionApprovalStatuses.NotSubmitted || c.ApprovalStatus == CompetitionApprovalStatuses.Rejected);

        private static string LockedMessage(CompetitionEntity c) => c.IsBlocked ? "Giải đấu đang bị quản trị viên tạm khóa." : c.ApprovalStatus switch
        {
            CompetitionApprovalStatuses.Pending => "Giải đang chờ duyệt nên không sửa được giấy tờ. Rút lại yêu cầu duyệt nếu cần sửa.",
            CompetitionApprovalStatuses.Approved => "Giải đã được duyệt, giấy tờ đã khóa.",
            _ => "Giải đã kết thúc hoặc đã hủy.",
        };

        private async Task<List<string>> MissingTypesAsync(int competitionId, CancellationToken ct)
        {
            var required = _options.NormalizedRequiredTypes;
            if (required.Count == 0) return new List<string>();
            var present = await _db.CompetitionDocuments
                .Where(d => d.CompetitionId == competitionId && d.DocumentType != ChampionCertificateDocumentType)
                .Select(d => d.DocumentType).Distinct().ToListAsync(ct);
            return required.Except(present).ToList();
        }

        private Task<List<int>> AdminIdsAsync(CancellationToken ct)
            => _db.UserRoles.Where(ur => ur.Role.RoleName == "Admin" && ur.User.IsActive)
                .Select(ur => ur.UserId).Distinct().ToListAsync(ct);

        private async Task<CompetitionReviewResponse> BuildReviewAsync(CompetitionEntity c, CancellationToken ct)
        {
            var documents = await _db.CompetitionDocuments.AsNoTracking()
                .Where(d => d.CompetitionId == c.CompetitionId && d.DocumentType != ChampionCertificateDocumentType)
                .OrderBy(d => d.UploadedAt).ThenBy(d => d.CompetitionDocumentId)
                .ToListAsync(ct);
            var reviewer = c.ReviewedBy is int rid
                ? await _db.Users.AsNoTracking().Where(u => u.UserId == rid).Select(u => u.FullName).FirstOrDefaultAsync(ct)
                : null;
            var required = _options.NormalizedRequiredTypes;
            var missing = required.Except(documents.Select(d => d.DocumentType)).ToList();
            var canEdit = CanEdit(c);
            var pending = c.ApprovalStatus == CompetitionApprovalStatuses.Pending;

            return new CompetitionReviewResponse
            {
                CompetitionId = c.CompetitionId,
                ApprovalStatus = c.ApprovalStatus,
                SubmittedAt = c.SubmittedForReviewAt,
                ExpectedReviewBy = c.ExpectedReviewBy,
                IsOverdue = pending && c.ExpectedReviewBy < DateTime.UtcNow,
                MayDelayRegistration = pending && c.ExpectedReviewBy > c.RegistrationStart,
                ExpectedWorkingDays = _options.ExpectedWorkingDays,
                RequestNote = c.ReviewRequestNote,
                ReviewedAt = c.ReviewedAt,
                ReviewedByName = reviewer,
                ReviewNote = c.ReviewNote,
                CanEdit = canEdit,
                CanSubmit = canEdit && missing.Count == 0,
                MissingDocumentTypes = missing,
                Documents = documents.Select(MapDocument).ToList(),
                DocumentTypes = CompetitionDocumentTypes.All
                    .Select(t => new DocumentTypeDto { Code = t.Key, Label = t.Value, Required = required.Contains(t.Key) })
                    .ToList(),
                MaxDocumentBytes = _options.MaxDocumentBytes,
                MaxDocuments = _options.MaxDocumentsPerCompetition,
            };
        }

        private static CompetitionDocumentDto MapDocument(CompetitionDocument d) => new()
        {
            DocumentId = d.CompetitionDocumentId,
            DocumentType = d.DocumentType,
            DocumentTypeLabel = CompetitionDocumentTypes.LabelOf(d.DocumentType),
            FileName = d.FileName,
            ContentType = d.ContentType,
            SizeBytes = d.SizeBytes,
            Note = d.Note,
            UploadedAt = d.UploadedAt,
            DownloadUrl = $"/api/competitions/{d.CompetitionId}/documents/{d.CompetitionDocumentId}/content",
        };

        /// <summary>Magic bytes: PDF "%PDF", PNG, JPEG, DOCX (zip "PK\x03\x04"), DOC (OLE2).</summary>
        private static bool HasSignatureOf(string mime, ReadOnlySpan<byte> head)
        {
            static bool Starts(ReadOnlySpan<byte> h, params byte[] sig) => h.Length >= sig.Length && h[..sig.Length].SequenceEqual(sig);
            return mime switch
            {
                "application/pdf" => Starts(head, 0x25, 0x50, 0x44, 0x46),
                "image/png" => Starts(head, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A),
                "image/jpeg" => Starts(head, 0xFF, 0xD8, 0xFF),
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document" => Starts(head, 0x50, 0x4B, 0x03, 0x04),
                "application/msword" => Starts(head, 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1),
                _ => false,
            };
        }

        /// <summary>The name shown and used for downloads: no folders, no control characters, and the stored extension.</summary>
        private static string CleanFileName(string? fileName, string extension)
        {
            var name = Path.GetFileNameWithoutExtension(Path.GetFileName((fileName ?? "").Replace('\\', '/').Split('/').Last()));
            name = new string(name.Where(ch => !char.IsControl(ch) && !Path.GetInvalidFileNameChars().Contains(ch)).ToArray()).Trim();
            if (string.IsNullOrEmpty(name)) name = "giay-to";
            if (name.Length > 200) name = name[..200];
            return name + extension;
        }

        private static ApiResponse<T> NotFound<T>(string message = "Không tìm thấy giải đấu.") => ApiResponse<T>.FailureResponse(message, CompetitionErrorCodes.NotFound);
        private static ApiResponse<T> Forbidden<T>() => ApiResponse<T>.FailureResponse("Chỉ ban tổ chức của giải mới được thực hiện.", CompetitionErrorCodes.Forbidden);
        private static ApiResponse<T> Conflict<T>(string message) => ApiResponse<T>.FailureResponse(message, CompetitionErrorCodes.Conflict);
        private static ApiResponse<T> Bad<T>(string message) => ApiResponse<T>.FailureResponse(message, CompetitionErrorCodes.BadRequest);
    }
}
