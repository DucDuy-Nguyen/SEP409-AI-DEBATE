using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Identity;
using SystemService.BLL.DTOs.Notifications;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.BLL.Services.Identity.Interfaces;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Identity;

namespace SystemService.BLL.Services.Identity.Implementations
{
    public sealed class OrganizerVerificationService : IOrganizerVerificationService
    {
        public const long MaxFileBytes = 5 * 1024 * 1024; // 5 MB per document
        public const int MaxFilesPerRequest = 10;

        private static readonly IReadOnlyDictionary<string, string> AllowedMimeTypes =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["application/pdf"] = ".pdf",
                ["image/png"] = ".png",
                ["image/jpeg"] = ".jpg",
                ["image/jpg"] = ".jpg",
                ["image/webp"] = ".webp",
            };

        private static readonly IReadOnlyDictionary<string, string> OrgTypeMap =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Individual"] = "Individual",
                ["Cá nhân"] = "Individual",
                ["Club"] = "Club",
                ["Câu lạc bộ"] = "Club",
                ["School"] = "School",
                ["Trường học"] = "School",
                ["Enterprise"] = "Enterprise",
                ["Doanh nghiệp"] = "Enterprise",
            };

        private readonly SystemDbContext _db;
        private readonly IMediaStorage _storage;
        private readonly INotificationService? _notifications;
        private readonly IAuditMonitoringService? _audit;

        public OrganizerVerificationService(
            SystemDbContext db,
            IMediaStorage storage,
            INotificationService? notifications = null,
            IAuditMonitoringService? audit = null)
        {
            _db = db;
            _storage = storage;
            _notifications = notifications;
            _audit = audit;
        }

        public async Task<ApiResponse<MyOrganizerVerificationOverviewResponse>> GetMyVerificationAsync(
            int userId, CancellationToken ct = default)
        {
            var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == userId, ct);
            if (user == null)
                return ApiResponse<MyOrganizerVerificationOverviewResponse>.FailureWithCode("User not found.", "NOT_FOUND");

            var requests = await _db.OrganizerVerificationRequests
                .AsNoTracking()
                .Include(r => r.Documents)
                .Where(r => r.UserId == userId)
                .OrderByDescending(r => r.SubmittedAt)
                .ToListAsync(ct);

            var history = requests.Select(r => MapRequest(r, user)).ToList();
            return ApiResponse<MyOrganizerVerificationOverviewResponse>.SuccessResponse(new MyOrganizerVerificationOverviewResponse
            {
                VerificationStatus = user.OrganizerVerificationStatus,
                VerifiedAt = user.OrganizerVerifiedAt,
                CanJudgeMatches = user.CanJudgeMatches,
                CurrentOrganizationType = user.OrganizationType,
                CurrentOrganizationName = user.OrganizationName,
                CurrentPhoneNumber = user.PhoneNumber,
                IsEmailVerified = user.IsEmailVerified,
                LatestRequest = history.FirstOrDefault(),
                History = history,
            });
        }

        public async Task<ApiResponse<OrganizerVerificationRequestDto>> SubmitAsync(
            int userId, SubmitOrganizerVerificationRequest request, CancellationToken ct = default)
        {
            if (request == null)
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse("Request payload is required.");

            var user = await _db.Users
                .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
                .FirstOrDefaultAsync(u => u.UserId == userId, ct);
            if (user == null)
                return ApiResponse<OrganizerVerificationRequestDto>.FailureWithCode("User not found.", "NOT_FOUND");

            if (!user.IsEmailVerified)
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse("Vui lòng xác thực Email trước khi nộp hồ sơ xác minh Organizer.");

            bool hasPending = await _db.OrganizerVerificationRequests
                .AnyAsync(r => r.UserId == userId && r.Status == "Pending", ct);
            if (hasPending)
                return ApiResponse<OrganizerVerificationRequestDto>.FailureWithCode(
                    "Bạn đang có một hồ sơ xác minh chờ Admin phê duyệt. Vui lòng đợi kết quả trước khi nộp hồ sơ mới.",
                    "VERIFICATION_ALREADY_PENDING");

            if (!request.LegalDeclarationAccepted)
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse(
                    "Bạn cần đồng ý cam đoan tính xác thực pháp lý của hồ sơ trước khi gửi.");

            if (string.IsNullOrWhiteSpace(request.OrganizationType) || !OrgTypeMap.TryGetValue(request.OrganizationType.Trim(), out var normalizedOrgType))
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse(
                    "Loại đối tượng không hợp lệ. Chỉ hỗ trợ: Individual (Cá nhân), Club (CLB), School (Trường học), Enterprise (Doanh nghiệp).");

            var repName = (request.RepresentativeName ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(repName) || repName.Length > 150)
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse("Vui lòng nhập họ tên người đại diện hợp lệ.");

            var phone = (request.ContactPhone ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(phone) || phone.Length < 8 || phone.Length > 30)
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse("Vui lòng nhập số điện thoại liên hệ xác minh hợp lệ.");

            var orgName = string.IsNullOrWhiteSpace(request.OrganizationName) ? null : request.OrganizationName.Trim();
            if (normalizedOrgType != "Individual" && string.IsNullOrWhiteSpace(orgName))
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse("Vui lòng nhập tên CLB / Trường học / Doanh nghiệp.");

            if (request.RequestJudgingAuthority)
            {
                if (!request.CodeOfConductAccepted)
                    return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse(
                        "Để đăng ký thẩm quyền chấm điểm Debate (Bậc 2), bạn phải đồng ý Cam kết công tâm & Không xung đột lợi ích.");
                if (string.IsNullOrWhiteSpace(request.JudgingExperienceSummary) || request.JudgingExperienceSummary.Trim().Length < 15)
                    return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse(
                        "Vui lòng mô tả ngắn kinh nghiệm tranh biện / chấm giải của bạn (tối thiểu 15 ký tự).");
            }

            var incomingDocs = request.Documents ?? new List<VerificationDocumentUploadItem>();
            if (incomingDocs.Count > MaxFilesPerRequest)
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse($"Tối đa {MaxFilesPerRequest} tệp đính kèm cho mỗi lần nộp hồ sơ.");

            // Validate uploaded files (Tier 1 capability proofs are optional and support multiple files)
            var uploadedTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var validatedFiles = new List<(string DocType, string FileName, string Mime, string Ext, byte[] Bytes)>();

            foreach (var doc in incomingDocs)
            {
                var docType = (doc.DocType ?? string.Empty).Trim().ToUpperInvariant();
                if (!OrganizerVerificationDocTypes.All.Contains(docType))
                    return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse($"Loại giấy tờ không hợp lệ: {docType}");

                var mime = (doc.ContentType ?? string.Empty).Split(';')[0].Trim().ToLowerInvariant();
                if (!AllowedMimeTypes.TryGetValue(mime, out var ext))
                    return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse($"File '{doc.FileName}' chỉ chấp nhận định dạng PDF, PNG, JPG hoặc WebP.");

                if (doc.Length <= 0 || doc.Length > MaxFileBytes)
                    return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse($"File '{doc.FileName}' phải lớn hơn 0 và không quá 5 MB.");

                using var ms = new MemoryStream();
                await doc.Content.CopyToAsync(ms, ct);
                var bytes = ms.ToArray();
                if (bytes.Length == 0 || !HasValidFileSignature(mime, bytes))
                    return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse($"Nội dung file '{doc.FileName}' không khớp với định dạng {mime}.");

                uploadedTypes.Add(docType);
                validatedFiles.Add((docType, Path.GetFileName(doc.FileName ?? $"doc{ext}"), mime, ext, bytes));
            }

            // If user is already Verified (e.g., upgrading to Tier-2 Judging Authority only), Tier-1 docs are optional
            bool alreadyTier1Verified = string.Equals(user.OrganizerVerificationStatus, OrganizerVerificationStatuses.Verified, StringComparison.OrdinalIgnoreCase);
            if (!alreadyTier1Verified)
            {
                var required = OrganizerVerificationDocTypes.RequiredForOrgType(normalizedOrgType);
                var missing = required.Where(reqType => !uploadedTypes.Contains(reqType)).ToList();
                if (missing.Count > 0)
                {
                    var missingLabels = string.Join(", ", missing.Select(OrganizerVerificationDocTypes.LabelOf));
                    return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse($"Thiếu giấy tờ bắt buộc cho nhóm {normalizedOrgType}: {missingLabels}.");
                }
            }

            if (request.RequestJudgingAuthority && !uploadedTypes.Any(t => OrganizerVerificationDocTypes.JudgingDocTypes.Contains(t)))
            {
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse(
                    "Để đăng ký thẩm quyền chấm điểm (Bậc 2), cần tải lên ít nhất 1 minh chứng chuyên môn (Chứng chỉ Giám khảo, Minh chứng kinh nghiệm chấm giải, Thẻ giảng viên hoặc Quyết định BGK).");
            }

            var now = DateTime.UtcNow;
            var savedKeys = new List<string>();
            var entity = new OrganizerVerificationRequest
            {
                UserId = userId,
                OrganizationType = normalizedOrgType,
                OrganizationName = orgName,
                RepresentativeName = repName,
                RepresentativeRole = string.IsNullOrWhiteSpace(request.RepresentativeRole) ? null : request.RepresentativeRole.Trim(),
                ContactPhone = phone,
                OrganizationTaxOrCode = string.IsNullOrWhiteSpace(request.OrganizationTaxOrCode) ? null : request.OrganizationTaxOrCode.Trim(),
                OfficialLinkUrl = string.IsNullOrWhiteSpace(request.OfficialLinkUrl) ? null : request.OfficialLinkUrl.Trim(),
                RequestJudgingAuthority = request.RequestJudgingAuthority,
                JudgingExperienceSummary = string.IsNullOrWhiteSpace(request.JudgingExperienceSummary) ? null : request.JudgingExperienceSummary.Trim(),
                LegalDeclarationAcceptedAt = now,
                CodeOfConductAcceptedAt = request.RequestJudgingAuthority ? now : null,
                Status = "Pending",
                ApprovedJudgingAuthority = false,
                SubmittedAt = now,
            };

            try
            {
                foreach (var f in validatedFiles)
                {
                    var key = $"organizer-verifications/{userId}/{Guid.NewGuid():N}{f.Ext}";
                    await using var s = new MemoryStream(f.Bytes);
                    await _storage.SaveAsync(key, s, ct);
                    savedKeys.Add(key);

                    entity.Documents.Add(new OrganizerVerificationDocument
                    {
                        DocType = f.DocType,
                        FileName = f.FileName,
                        ContentType = f.Mime,
                        FileSizeBytes = f.Bytes.LongLength,
                        StorageKey = key,
                        UploadedAt = now,
                    });
                }

                _db.OrganizerVerificationRequests.Add(entity);
                user.OrganizationType = normalizedOrgType;
                if (!string.IsNullOrWhiteSpace(orgName)) user.OrganizationName = orgName;
                user.PhoneNumber = phone;
                if (!alreadyTier1Verified)
                {
                    user.OrganizerVerificationStatus = OrganizerVerificationStatuses.Pending;
                }
                user.UpdatedAt = now;

                await _db.SaveChangesAsync(ct);
            }
            catch
            {
                foreach (var k in savedKeys)
                    await _storage.DeleteAsync(k, CancellationToken.None);
                throw;
            }

            // Notify all active Admins in realtime (DB + SignalR "NotificationCreated")
            var adminIds = await _db.Users.AsNoTracking()
                .Where(u => u.IsActive && u.UserRoles.Any(ur => ur.Role.RoleName == "Admin"))
                .Select(u => u.UserId)
                .ToListAsync(ct);
            if (adminIds.Count > 0)
            {
                var tierLabel = entity.RequestJudgingAuthority
                    ? (alreadyTier1Verified ? "nâng cấp Bậc 2 (Giám khảo)" : "Bậc 1 + Bậc 2 (Giám khảo)")
                    : "Bậc 1 (Tổ chức giải)";
                var displayOrg = !string.IsNullOrWhiteSpace(entity.OrganizationName)
                    ? entity.OrganizationName
                    : entity.RepresentativeName;
                await NotifyManySafeAsync(
                    adminIds,
                    "ORGANIZER_VERIFICATION_SUBMITTED",
                    "Hồ sơ xác minh Organizer mới",
                    $"{displayOrg} ({user.Email}) vừa nộp hồ sơ xác minh {tierLabel}.",
                    "/admin/organizer-verifications",
                    new { requestId = entity.RequestId, userId = user.UserId, requestJudgingAuthority = entity.RequestJudgingAuthority },
                    ct);
            }

            return ApiResponse<OrganizerVerificationRequestDto>.SuccessResponse(
                MapRequest(entity, user),
                "Đã nộp hồ sơ xác minh thành công. Quản trị viên sẽ xem xét trong vòng 24–48 giờ.");
        }

        public async Task<ApiResponse<VerificationDocumentStreamResult>> OpenMyDocumentAsync(
            int userId, long documentId, CancellationToken ct = default)
        {
            var doc = await _db.OrganizerVerificationDocuments
                .AsNoTracking()
                .Include(d => d.Request)
                .FirstOrDefaultAsync(d => d.DocumentId == documentId && d.Request.UserId == userId, ct);

            if (doc == null)
                return ApiResponse<VerificationDocumentStreamResult>.FailureWithCode("Không tìm thấy tài liệu.", "NOT_FOUND");

            var stream = await _storage.OpenReadAsync(doc.StorageKey, ct);
            if (stream == null)
                return ApiResponse<VerificationDocumentStreamResult>.FailureWithCode("Tệp tài liệu không tồn tại trên hệ thống lưu trữ.", "NOT_FOUND");

            return ApiResponse<VerificationDocumentStreamResult>.SuccessResponse(new VerificationDocumentStreamResult
            {
                Stream = stream,
                ContentType = doc.ContentType,
                FileName = doc.FileName,
            });
        }

        public async Task<ApiResponse<AdminOrganizerVerificationListResponse>> AdminListAsync(
            string? status = null, string? keyword = null, int page = 1, int pageSize = 20, CancellationToken ct = default)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 100);

            var baseQuery = _db.OrganizerVerificationRequests
                .AsNoTracking()
                .Include(r => r.User)
                .Include(r => r.Documents)
                .AsQueryable();

            var pendingCount = await _db.OrganizerVerificationRequests.CountAsync(r => r.Status == "Pending", ct);
            var revisionCount = await _db.OrganizerVerificationRequests.CountAsync(r => r.Status == "NeedRevision", ct);
            var approvedCount = await _db.OrganizerVerificationRequests.CountAsync(r => r.Status == "Approved", ct);
            var rejectedCount = await _db.OrganizerVerificationRequests.CountAsync(r => r.Status == "Rejected", ct);

            if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "ALL", StringComparison.OrdinalIgnoreCase))
            {
                var s = status.Trim();
                baseQuery = baseQuery.Where(r => r.Status == s);
            }

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                var kw = keyword.Trim().ToLower();
                baseQuery = baseQuery.Where(r =>
                    r.RepresentativeName.ToLower().Contains(kw) ||
                    (r.OrganizationName != null && r.OrganizationName.ToLower().Contains(kw)) ||
                    r.User.Email.ToLower().Contains(kw) ||
                    r.User.FullName.ToLower().Contains(kw));
            }

            var totalCount = await baseQuery.CountAsync(ct);
            var rows = await baseQuery
                .OrderByDescending(r => r.SubmittedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);

            return ApiResponse<AdminOrganizerVerificationListResponse>.SuccessResponse(new AdminOrganizerVerificationListResponse
            {
                Items = rows.Select(r => MapRequest(r, r.User)).ToList(),
                Page = page,
                PageSize = pageSize,
                TotalCount = totalCount,
                PendingCount = pendingCount,
                NeedRevisionCount = revisionCount,
                ApprovedCount = approvedCount,
                RejectedCount = rejectedCount,
            });
        }

        public async Task<ApiResponse<OrganizerVerificationRequestDto>> AdminGetDetailAsync(
            long requestId, CancellationToken ct = default)
        {
            var row = await _db.OrganizerVerificationRequests
                .AsNoTracking()
                .Include(r => r.User)
                .Include(r => r.Documents)
                .FirstOrDefaultAsync(r => r.RequestId == requestId, ct);

            if (row == null)
                return ApiResponse<OrganizerVerificationRequestDto>.FailureWithCode("Không tìm thấy hồ sơ xác minh.", "NOT_FOUND");

            return ApiResponse<OrganizerVerificationRequestDto>.SuccessResponse(MapRequest(row, row.User));
        }

        public async Task<ApiResponse<VerificationDocumentStreamResult>> AdminOpenDocumentAsync(
            long requestId, long documentId, CancellationToken ct = default)
        {
            var doc = await _db.OrganizerVerificationDocuments
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.DocumentId == documentId && d.RequestId == requestId, ct);

            if (doc == null)
                return ApiResponse<VerificationDocumentStreamResult>.FailureWithCode("Không tìm thấy tài liệu.", "NOT_FOUND");

            var stream = await _storage.OpenReadAsync(doc.StorageKey, ct);
            if (stream == null)
                return ApiResponse<VerificationDocumentStreamResult>.FailureWithCode("Tệp tài liệu không tồn tại trên hệ thống lưu trữ.", "NOT_FOUND");

            return ApiResponse<VerificationDocumentStreamResult>.SuccessResponse(new VerificationDocumentStreamResult
            {
                Stream = stream,
                ContentType = doc.ContentType,
                FileName = doc.FileName,
            });
        }

        public async Task<ApiResponse<OrganizerVerificationRequestDto>> AdminApproveAsync(
            int adminUserId, long requestId, ApproveOrganizerVerificationRequest request, CancellationToken ct = default)
        {
            var row = await _db.OrganizerVerificationRequests
                .Include(r => r.User)
                .Include(r => r.Documents)
                .FirstOrDefaultAsync(r => r.RequestId == requestId, ct);

            if (row == null)
                return ApiResponse<OrganizerVerificationRequestDto>.FailureWithCode("Không tìm thấy hồ sơ xác minh.", "NOT_FOUND");

            if (row.Status != "Pending")
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse($"Hồ sơ đang ở trạng thái '{row.Status}', chỉ có thể duyệt hồ sơ đang chờ (Pending).");

            var now = DateTime.UtcNow;
            bool grantJudging = (request?.ApproveJudgingAuthority ?? false) && row.RequestJudgingAuthority;

            row.Status = "Approved";
            row.ApprovedJudgingAuthority = grantJudging;
            row.ReviewedBy = adminUserId;
            row.ReviewedAt = now;
            row.ReviewNote = string.IsNullOrWhiteSpace(request?.Note) ? null : request!.Note!.Trim();

            row.User.OrganizerVerificationStatus = OrganizerVerificationStatuses.Verified;
            row.User.OrganizerVerifiedAt = row.User.OrganizerVerifiedAt ?? now;
            if (grantJudging)
            {
                row.User.CanJudgeMatches = true;
            }
            row.User.UpdatedAt = now;

            await _db.SaveChangesAsync(ct);

            await RecordAuditSafeAsync(adminUserId, "ORGANIZER_VERIFICATION_APPROVED", row.RequestId.ToString(),
                $"Approved organizer verification for {row.User.Email} (JudgingAuthority={grantJudging})",
                new { row.RequestId, row.UserId, row.User.Email, grantJudging, row.ReviewNote }, ct);

            await NotifySafeAsync(
                row.UserId,
                "ORGANIZER_VERIFICATION_APPROVED",
                "Hồ sơ Organizer đã được phê duyệt",
                grantJudging
                    ? "Chúc mừng! Tài khoản của bạn đã chính thức trở thành Organizer đã xác minh kèm thẩm quyền Giám khảo chấm điểm Debate."
                    : "Chúc mừng! Tài khoản của bạn đã chính thức trở thành Organizer đã xác minh và có thể tạo giải đấu ngay bây giờ.",
                "/organizer/verification",
                new { requestId = row.RequestId, canJudgeMatches = row.User.CanJudgeMatches },
                ct);

            return ApiResponse<OrganizerVerificationRequestDto>.SuccessResponse(
                MapRequest(row, row.User),
                "Đã phê duyệt hồ sơ Organizer thành công.");
        }

        public async Task<ApiResponse<OrganizerVerificationRequestDto>> AdminRequestRevisionAsync(
            int adminUserId, long requestId, RejectOrReviseVerificationRequest request, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(request?.Note))
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse("Vui lòng nhập ghi chú nêu rõ giấy tờ cần bổ sung.");

            var row = await _db.OrganizerVerificationRequests
                .Include(r => r.User)
                .Include(r => r.Documents)
                .FirstOrDefaultAsync(r => r.RequestId == requestId, ct);

            if (row == null)
                return ApiResponse<OrganizerVerificationRequestDto>.FailureWithCode("Không tìm thấy hồ sơ xác minh.", "NOT_FOUND");

            if (row.Status != "Pending")
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse("Chỉ có thể yêu cầu bổ sung đối với hồ sơ đang chờ duyệt.");

            var now = DateTime.UtcNow;
            row.Status = "NeedRevision";
            row.ReviewedBy = adminUserId;
            row.ReviewedAt = now;
            row.ReviewNote = request.Note.Trim();

            if (!string.Equals(row.User.OrganizerVerificationStatus, OrganizerVerificationStatuses.Verified, StringComparison.OrdinalIgnoreCase))
            {
                row.User.OrganizerVerificationStatus = OrganizerVerificationStatuses.NeedRevision;
                row.User.UpdatedAt = now;
            }

            await _db.SaveChangesAsync(ct);

            await RecordAuditSafeAsync(adminUserId, "ORGANIZER_VERIFICATION_NEED_REVISION", row.RequestId.ToString(),
                $"Requested revision for organizer verification of {row.User.Email}",
                new { row.RequestId, row.UserId, row.ReviewNote }, ct);

            await NotifySafeAsync(
                row.UserId,
                "ORGANIZER_VERIFICATION_NEED_REVISION",
                "Hồ sơ Organizer cần bổ sung giấy tờ",
                $"Quản trị viên yêu cầu bổ sung hồ sơ xác minh: {row.ReviewNote}",
                "/organizer/verification",
                new { requestId = row.RequestId },
                ct);

            return ApiResponse<OrganizerVerificationRequestDto>.SuccessResponse(
                MapRequest(row, row.User),
                "Đã gửi yêu cầu bổ sung hồ sơ tới Organizer.");
        }

        public async Task<ApiResponse<OrganizerVerificationRequestDto>> AdminRejectAsync(
            int adminUserId, long requestId, RejectOrReviseVerificationRequest request, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(request?.Note))
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse("Vui lòng nhập lý do từ chối hồ sơ.");

            var row = await _db.OrganizerVerificationRequests
                .Include(r => r.User)
                .Include(r => r.Documents)
                .FirstOrDefaultAsync(r => r.RequestId == requestId, ct);

            if (row == null)
                return ApiResponse<OrganizerVerificationRequestDto>.FailureWithCode("Không tìm thấy hồ sơ xác minh.", "NOT_FOUND");

            if (row.Status != "Pending")
                return ApiResponse<OrganizerVerificationRequestDto>.FailureResponse("Chỉ có thể từ chối hồ sơ đang chờ duyệt.");

            var now = DateTime.UtcNow;
            row.Status = "Rejected";
            row.ReviewedBy = adminUserId;
            row.ReviewedAt = now;
            row.ReviewNote = request.Note.Trim();

            if (!string.Equals(row.User.OrganizerVerificationStatus, OrganizerVerificationStatuses.Verified, StringComparison.OrdinalIgnoreCase))
            {
                row.User.OrganizerVerificationStatus = OrganizerVerificationStatuses.Rejected;
                row.User.UpdatedAt = now;
            }

            await _db.SaveChangesAsync(ct);

            await RecordAuditSafeAsync(adminUserId, "ORGANIZER_VERIFICATION_REJECTED", row.RequestId.ToString(),
                $"Rejected organizer verification for {row.User.Email}",
                new { row.RequestId, row.UserId, row.ReviewNote }, ct);

            await NotifySafeAsync(
                row.UserId,
                "ORGANIZER_VERIFICATION_REJECTED",
                "Hồ sơ xác minh Organizer bị từ chối",
                $"Lý do từ chối: {row.ReviewNote}. Bạn có thể chuẩn bị lại giấy tờ hợp lệ và nộp lại hồ sơ.",
                "/organizer/verification",
                new { requestId = row.RequestId },
                ct);

            return ApiResponse<OrganizerVerificationRequestDto>.SuccessResponse(
                MapRequest(row, row.User),
                "Đã từ chối hồ sơ xác minh.");
        }

        public async Task<ApiResponse<object>> AdminRevokeUserAsync(
            int adminUserId, int targetUserId, RevokeOrganizerVerificationRequest request, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(request?.Reason))
                return ApiResponse<object>.FailureResponse("Vui lòng nhập lý do thu hồi xác minh.");

            var user = await _db.Users.FirstOrDefaultAsync(u => u.UserId == targetUserId, ct);
            if (user == null)
                return ApiResponse<object>.FailureWithCode("Không tìm thấy người dùng.", "NOT_FOUND");

            user.OrganizerVerificationStatus = OrganizerVerificationStatuses.Revoked;
            user.CanJudgeMatches = false;
            user.UpdatedAt = DateTime.UtcNow;

            await _db.SaveChangesAsync(ct);

            await RecordAuditSafeAsync(adminUserId, "ORGANIZER_VERIFICATION_REVOKED", targetUserId.ToString(),
                $"Revoked organizer verification for {user.Email}: {request.Reason.Trim()}",
                new { targetUserId, user.Email, reason = request.Reason.Trim() }, ct);

            await NotifySafeAsync(
                targetUserId,
                "ORGANIZER_VERIFICATION_REVOKED",
                "Trạng thái Organizer đã xác minh bị thu hồi",
                $"Quản trị viên đã thu hồi xác minh Organizer của bạn. Lý do: {request.Reason.Trim()}",
                "/organizer/verification",
                new { targetUserId },
                ct);

            return ApiResponse<object>.SuccessResponse(
                new { targetUserId, status = user.OrganizerVerificationStatus, canJudgeMatches = false },
                "Đã thu hồi trạng thái xác minh Organizer.");
        }

        private async Task RecordAuditSafeAsync(int adminUserId, string action, string entityId, string summary, object details, CancellationToken ct)
        {
            if (_audit == null) return;
            try
            {
                await _audit.RecordAuditAsync(
                    actorUserId: adminUserId,
                    actorEmail: null,
                    actorRole: "Admin",
                    action: action,
                    entityType: "OrganizerVerification",
                    entityId: entityId,
                    summary: summary,
                    details: details,
                    saveChanges: true,
                    cancellationToken: ct);
            }
            catch { /* audit failure should not break verification flow */ }
        }

        private async Task NotifySafeAsync(int userId, string type, string title, string body, string link, object? data, CancellationToken ct)
        {
            if (_notifications == null) return;
            try
            {
                await _notifications.NotifyAsync(userId, new NotificationMessage(type, title, body, link, data), ct);
            }
            catch { /* notification failure should not break verification flow */ }
        }

        private async Task NotifyManySafeAsync(IEnumerable<int> userIds, string type, string title, string body, string link, object? data, CancellationToken ct)
        {
            if (_notifications == null) return;
            try
            {
                await _notifications.NotifyAsync(userIds, new NotificationMessage(type, title, body, link, data), ct);
            }
            catch { /* notification failure should not break verification flow */ }
        }

        private static bool HasValidFileSignature(string mime, byte[] bytes)
        {
            if (bytes.Length < 4) return false;
            return mime switch
            {
                "application/pdf" => bytes[0] == 0x25 && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x46, // %PDF
                "image/png" => bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47,
                "image/jpeg" or "image/jpg" => bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
                "image/webp" => bytes.Length >= 12
                                && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
                                && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50,
                _ => false,
            };
        }

        private static OrganizerVerificationRequestDto MapRequest(OrganizerVerificationRequest r, User? u) => new()
        {
            RequestId = r.RequestId,
            UserId = r.UserId,
            UserFullName = u?.FullName,
            UserEmail = u?.Email,
            OrganizationType = r.OrganizationType,
            OrganizationName = r.OrganizationName,
            RepresentativeName = r.RepresentativeName,
            RepresentativeRole = r.RepresentativeRole,
            ContactPhone = r.ContactPhone,
            OrganizationTaxOrCode = r.OrganizationTaxOrCode,
            OfficialLinkUrl = r.OfficialLinkUrl,
            RequestJudgingAuthority = r.RequestJudgingAuthority,
            JudgingExperienceSummary = r.JudgingExperienceSummary,
            LegalDeclarationAcceptedAt = r.LegalDeclarationAcceptedAt,
            CodeOfConductAcceptedAt = r.CodeOfConductAcceptedAt,
            Status = r.Status,
            ApprovedJudgingAuthority = r.ApprovedJudgingAuthority,
            SubmittedAt = r.SubmittedAt,
            ReviewedBy = r.ReviewedBy,
            ReviewedAt = r.ReviewedAt,
            ReviewNote = r.ReviewNote,
            Documents = r.Documents.OrderBy(d => d.DocumentId).Select(d => new OrganizerVerificationDocumentDto
            {
                DocumentId = d.DocumentId,
                DocType = d.DocType,
                DocLabel = OrganizerVerificationDocTypes.LabelOf(d.DocType),
                FileName = d.FileName,
                ContentType = d.ContentType,
                FileSizeBytes = d.FileSizeBytes,
                UploadedAt = d.UploadedAt,
            }).ToList(),
        };
    }
}
