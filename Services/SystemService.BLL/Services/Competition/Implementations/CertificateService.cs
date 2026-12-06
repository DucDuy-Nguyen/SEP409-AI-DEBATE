using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Certificate;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.BLL.Services.Competition.Implementations
{
    public sealed class CertificateService : ICertificateService
    {
        private const int MaxPageSize = 50;
        private const int MaxRevocationReasonLength = 1000;

        private static readonly Dictionary<string, (string Canonical, string Label, string Citation)> AchievementMeta =
            new(StringComparer.OrdinalIgnoreCase)
            {
                [CertificateAchievements.Champion] = (
                    CertificateAchievements.Champion,
                    "Quán quân",
                    "Đã xuất sắc vượt qua các vòng tranh biện và giành danh hiệu Quán quân của giải đấu."
                ),
                [CertificateAchievements.RunnerUp] = (
                    CertificateAchievements.RunnerUp,
                    "Á quân",
                    "Đã thể hiện năng lực tranh biện ấn tượng và đạt danh hiệu Á quân của giải đấu."
                ),
                [CertificateAchievements.ThirdPlace] = (
                    CertificateAchievements.ThirdPlace,
                    "Giải ba",
                    "Đã thể hiện tư duy phản biện sắc bén và đạt danh hiệu Giải ba của giải đấu."
                ),
                [CertificateAchievements.BestSpeaker] = (
                    CertificateAchievements.BestSpeaker,
                    "Thí sinh tranh biện xuất sắc nhất",
                    "Đã đạt điểm chuyên môn cao nhất và được vinh danh Thí sinh tranh biện xuất sắc nhất giải đấu."
                ),
                [CertificateAchievements.Participant] = (
                    CertificateAchievements.Participant,
                    "Chứng nhận tham gia",
                    "Đã tích cực tham gia và hoàn thành xuất sắc phần thi tranh biện tại giải đấu."
                ),
            };

        private readonly SystemDbContext _db;
        private readonly INotificationService? _notifications;
        private readonly ICompetitionRealtimeNotifier? _notifier;

        public CertificateService(SystemDbContext db, INotificationService? notifications = null, ICompetitionRealtimeNotifier? notifier = null)
        {
            _db = db;
            _notifications = notifications;
            _notifier = notifier;
        }

        public async Task<ApiResponse<TournamentCertificatesOverviewDto>> GetTournamentOverviewAsync(
            int userId, bool isAdmin, int tournamentId, CancellationToken ct = default)
        {
            var competition = await _db.Competitions.AsNoTracking()
                .Include(c => c.Creator)
                .FirstOrDefaultAsync(c => c.CompetitionId == tournamentId, ct);

            if (competition == null)
                return NotFound<TournamentCertificatesOverviewDto>("Không tìm thấy giải đấu.");

            if (!isAdmin && competition.CreatedBy != userId)
                return Forbidden<TournamentCertificatesOverviewDto>("Chỉ ban tổ chức của giải đấu mới có quyền quản lý giấy chứng nhận.");

            var (hasConfirmedResults, eligible) = await ComputeEligibleRecipientsAsync(competition, ct);
            var issued = await LoadTournamentCertificatesAsync(tournamentId, ct);

            MergeExistingStatus(eligible, issued);

            var overview = new TournamentCertificatesOverviewDto
            {
                TournamentId = competition.CompetitionId,
                TournamentName = competition.Title,
                TournamentStatus = competition.Status,
                IsCompleted = string.Equals(competition.Status, "Completed", StringComparison.OrdinalIgnoreCase),
                HasConfirmedResults = hasConfirmedResults,
                OrganizerName = ResolveOfficialOrganizerName(competition),
                RepresentativeName = ResolveRealName(competition.Creator?.FullName, "Đại diện Ban Tổ Chức"),
                TournamentStartDate = competition.StartedAt ?? competition.StartDate,
                TournamentEndDate = competition.CompletedAt ?? competition.EndDate ?? DateTime.UtcNow,
                EligibleRecipients = eligible,
                IssuedCertificates = issued,
            };

            return ApiResponse<TournamentCertificatesOverviewDto>.SuccessResponse(overview);
        }

        public async Task<ApiResponse<CertificateDto>> IssueAsync(
            int actorUserId, bool isAdmin, IssueCertificateRequest request, CancellationToken ct = default)
        {
            if (request == null)
                return Bad<CertificateDto>("Dữ liệu yêu cầu không hợp lệ.");

            if (!AchievementMeta.TryGetValue(request.Achievement?.Trim() ?? string.Empty, out var meta))
                return Bad<CertificateDto>("Danh hiệu không hợp lệ. Chỉ chấp nhận các danh hiệu được hệ thống hỗ trợ.");

            var competition = await _db.Competitions.AsNoTracking()
                .Include(c => c.Creator)
                .FirstOrDefaultAsync(c => c.CompetitionId == request.TournamentId, ct);

            if (competition == null)
                return NotFound<CertificateDto>("Không tìm thấy giải đấu.");

            // BR-04: Only owning organizer (or admin) may issue certificates
            if (!isAdmin && competition.CreatedBy != actorUserId)
                return Forbidden<CertificateDto>("Chỉ ban tổ chức quản lý giải đấu này mới được phát hành giấy chứng nhận.");

            // BR-01: Tournament must be completed and results confirmed
            if (!string.Equals(competition.Status, "Completed", StringComparison.OrdinalIgnoreCase))
                return Conflict<CertificateDto>("Chỉ được phát hành giấy chứng nhận khi giải đấu đã kết thúc.");

            var (hasConfirmedResults, eligible) = await ComputeEligibleRecipientsAsync(competition, ct);
            if (!hasConfirmedResults)
                return Conflict<CertificateDto>("Kết quả chung kết của giải đấu chưa được xác nhận nên chưa thể phát hành giấy chứng nhận.");

            // BR-03 & BR-14: Verify recipient + achievement against actual tournament results
            var matched = eligible.FirstOrDefault(e =>
                e.UserId == request.UserId &&
                string.Equals(e.Achievement, meta.Canonical, StringComparison.OrdinalIgnoreCase));

            if (matched == null)
                return Bad<CertificateDto>("Người nhận không đủ điều kiện cho danh hiệu này theo kết quả thực tế của giải đấu.");

            // BR-09: Prevent duplicate valid certificate for same (UserId, TournamentId, Achievement)
            var duplicateExists = await _db.TournamentCertificates.AnyAsync(c =>
                c.UserId == request.UserId &&
                c.TournamentId == request.TournamentId &&
                c.Achievement == meta.Canonical &&
                c.Status == CertificateStatuses.Valid, ct);

            if (duplicateExists)
                return Conflict<CertificateDto>("Chứng nhận hợp lệ cho người nhận và danh hiệu này trong giải đấu đã được phát hành.");

            var now = DateTime.UtcNow;
            var code = await GenerateUniqueCodeAsync(now.Year, ct);

            var entity = new TournamentCertificate
            {
                CertificateCode = code,
                UserId = matched.UserId,
                TournamentId = competition.CompetitionId,
                OrganizerId = competition.CreatedBy,
                TeamId = matched.TeamId,
                RecipientName = matched.RecipientName,
                TournamentName = competition.Title.Trim(),
                OrganizerName = ResolveCustomOrDefault(request.OrganizerName, ResolveOfficialOrganizerName(competition), 250),
                RepresentativeName = ResolveCustomOrDefault(request.RepresentativeName, ResolveRealName(competition.Creator?.FullName, "Đại diện Ban Tổ Chức"), 200),
                RepresentativeTitle = ResolveCustomOrDefault(request.RepresentativeTitle, "TRƯỞNG BAN TỔ CHỨC", 150),
                Achievement = meta.Canonical,
                AchievementLabel = meta.Label,
                Citation = meta.Citation,
                OrganizerLogoUrl = SanitizeOptionalUrl(request.OrganizerLogoUrl),
                SignatureUrl = SanitizeOptionalUrl(request.SignatureUrl),
                TournamentStartDate = competition.StartedAt ?? competition.StartDate,
                TournamentEndDate = competition.CompletedAt ?? competition.EndDate ?? now,
                IssuedAt = now,
                IssuedBy = actorUserId,
                Status = CertificateStatuses.Valid,
                CreatedAt = now,
            };

            _db.TournamentCertificates.Add(entity);
            await _db.SaveChangesAsync(ct);
            await NotifyIssuedAsync(entity, ct);

            var issuerName = await _db.Users.AsNoTracking()
                .Where(u => u.UserId == actorUserId)
                .Select(u => u.FullName)
                .FirstOrDefaultAsync(ct);

            return ApiResponse<CertificateDto>.SuccessResponse(MapDto(entity, issuerName, null), "Đã phát hành giấy chứng nhận.");
        }

        public async Task<ApiResponse<BatchIssueCertificatesResponse>> BatchIssueAsync(
            int actorUserId, bool isAdmin, BatchIssueCertificatesRequest request, CancellationToken ct = default)
        {
            if (request == null || request.Items == null || request.Items.Count == 0)
                return Bad<BatchIssueCertificatesResponse>("Vui lòng chọn ít nhất một người nhận để phát hành.");

            var competition = await _db.Competitions.AsNoTracking()
                .Include(c => c.Creator)
                .FirstOrDefaultAsync(c => c.CompetitionId == request.TournamentId, ct);

            if (competition == null)
                return NotFound<BatchIssueCertificatesResponse>("Không tìm thấy giải đấu.");

            if (!isAdmin && competition.CreatedBy != actorUserId)
                return Forbidden<BatchIssueCertificatesResponse>("Chỉ ban tổ chức quản lý giải đấu này mới được phát hành giấy chứng nhận.");

            if (!string.Equals(competition.Status, "Completed", StringComparison.OrdinalIgnoreCase))
                return Conflict<BatchIssueCertificatesResponse>("Chỉ được phát hành giấy chứng nhận khi giải đấu đã kết thúc.");

            var (hasConfirmedResults, eligible) = await ComputeEligibleRecipientsAsync(competition, ct);
            if (!hasConfirmedResults)
                return Conflict<BatchIssueCertificatesResponse>("Kết quả chung kết của giải đấu chưa được xác nhận.");

            var existingActiveKeys = (await _db.TournamentCertificates.AsNoTracking()
                .Where(c => c.TournamentId == request.TournamentId && c.Status == CertificateStatuses.Valid)
                .Select(c => new { c.UserId, c.Achievement })
                .ToListAsync(ct))
                .Select(x => (x.UserId, x.Achievement.ToUpperInvariant()))
                .ToHashSet();

            var issuerName = await _db.Users.AsNoTracking()
                .Where(u => u.UserId == actorUserId)
                .Select(u => u.FullName)
                .FirstOrDefaultAsync(ct);

            var response = new BatchIssueCertificatesResponse();
            var now = DateTime.UtcNow;
            var createdEntities = new List<TournamentCertificate>();

            foreach (var item in request.Items)
            {
                if (!AchievementMeta.TryGetValue(item.Achievement?.Trim() ?? string.Empty, out var meta))
                {
                    response.Errors.Add($"Danh hiệu không hợp lệ cho người dùng #{item.UserId}.");
                    continue;
                }

                var matched = eligible.FirstOrDefault(e =>
                    e.UserId == item.UserId &&
                    string.Equals(e.Achievement, meta.Canonical, StringComparison.OrdinalIgnoreCase));

                if (matched == null)
                {
                    response.Errors.Add($"Người dùng #{item.UserId} không đủ điều kiện nhận danh hiệu {meta.Label}.");
                    continue;
                }

                var key = (matched.UserId, meta.Canonical.ToUpperInvariant());
                if (existingActiveKeys.Contains(key))
                {
                    response.SkippedCount++;
                    continue;
                }

                var code = await GenerateUniqueCodeAsync(now.Year, ct);
                var entity = new TournamentCertificate
                {
                    CertificateCode = code,
                    UserId = matched.UserId,
                    TournamentId = competition.CompetitionId,
                    OrganizerId = competition.CreatedBy,
                    TeamId = matched.TeamId,
                    RecipientName = matched.RecipientName,
                    TournamentName = competition.Title.Trim(),
                    OrganizerName = ResolveCustomOrDefault(request.OrganizerName, ResolveOfficialOrganizerName(competition), 250),
                    RepresentativeName = ResolveCustomOrDefault(request.RepresentativeName, ResolveRealName(competition.Creator?.FullName, "Đại diện Ban Tổ Chức"), 200),
                    RepresentativeTitle = ResolveCustomOrDefault(request.RepresentativeTitle, "TRƯỞNG BAN TỔ CHỨC", 150),
                    Achievement = meta.Canonical,
                    AchievementLabel = meta.Label,
                    Citation = meta.Citation,
                    OrganizerLogoUrl = SanitizeOptionalUrl(request.OrganizerLogoUrl),
                    SignatureUrl = SanitizeOptionalUrl(request.SignatureUrl),
                    TournamentStartDate = competition.StartedAt ?? competition.StartDate,
                    TournamentEndDate = competition.CompletedAt ?? competition.EndDate ?? now,
                    IssuedAt = now,
                    IssuedBy = actorUserId,
                    Status = CertificateStatuses.Valid,
                    CreatedAt = now,
                };

                _db.TournamentCertificates.Add(entity);
                createdEntities.Add(entity);
                existingActiveKeys.Add(key);
            }

            if (createdEntities.Count > 0)
            {
                await _db.SaveChangesAsync(ct);
                response.Issued.AddRange(createdEntities.Select(e => MapDto(e, issuerName, null)));
                foreach (var created in createdEntities)
                    await NotifyIssuedAsync(created, ct);
            }

            return ApiResponse<BatchIssueCertificatesResponse>.SuccessResponse(
                response,
                $"Đã phát hành {response.Issued.Count} giấy chứng nhận" +
                (response.SkippedCount > 0 ? $" (bỏ qua {response.SkippedCount} chứng nhận đã tồn tại)." : "."));
        }

        public async Task<ApiResponse<List<CertificateDto>>> GetMyCertificatesAsync(int userId, CancellationToken ct = default)
        {
            var list = await _db.TournamentCertificates.AsNoTracking()
                .Include(c => c.Issuer)
                .Include(c => c.Revoker)
                .Where(c => c.UserId == userId)
                .OrderByDescending(c => c.IssuedAt)
                .ThenByDescending(c => c.Id)
                .ToListAsync(ct);

            var customDocs = await _db.CompetitionDocuments.AsNoTracking()
                .Where(d => d.DocumentType == CompetitionReviewService.ChampionCertificateDocumentType
                    && d.IsPublished
                    && d.RecipientUserId == userId)
                .OrderByDescending(d => d.PublishedAt ?? d.UploadedAt)
                .ToListAsync(ct);

            var dtos = list.Select(c =>
            {
                var dto = MapDto(c, c.Issuer?.FullName, c.Revoker?.FullName);
                dto.CustomAttachments = customDocs
                    .Where(d => d.CompetitionId == c.TournamentId
                        && (string.IsNullOrWhiteSpace(d.Achievement)
                            || string.Equals(d.Achievement, c.Achievement, StringComparison.OrdinalIgnoreCase)))
                    .Select(d => new SystemService.BLL.DTOs.Competition.Review.CompetitionDocumentDto
                    {
                        DocumentId = d.CompetitionDocumentId,
                        DocumentType = d.DocumentType,
                        DocumentTypeLabel = c.AchievementLabel,
                        FileName = d.FileName,
                        ContentType = d.ContentType,
                        SizeBytes = d.SizeBytes,
                        Note = d.Note,
                        UploadedAt = d.UploadedAt,
                        DownloadUrl = $"/api/competitions/{d.CompetitionId}/champion-certificates/{d.CompetitionDocumentId}/content",
                        RecipientUserId = d.RecipientUserId,
                        RecipientName = c.RecipientName,
                        Achievement = d.Achievement,
                        AchievementLabel = c.AchievementLabel,
                        IsPublished = d.IsPublished,
                        PublishedAt = d.PublishedAt,
                        CompetitionId = d.CompetitionId,
                        CompetitionTitle = c.TournamentName,
                        OrganizerName = c.OrganizerName,
                        OrganizerLogoUrl = c.OrganizerLogoUrl,
                    })
                    .ToList();
                return dto;
            }).ToList();

            return ApiResponse<List<CertificateDto>>.SuccessResponse(dtos);
        }

        public async Task<ApiResponse<CertificateDto>> GetByIdAsync(int userId, bool isAdmin, long id, CancellationToken ct = default)
        {
            var cert = await _db.TournamentCertificates.AsNoTracking()
                .Include(c => c.Issuer)
                .Include(c => c.Revoker)
                .FirstOrDefaultAsync(c => c.Id == id, ct);

            if (cert == null)
                return NotFound<CertificateDto>("Không tìm thấy giấy chứng nhận.");

            if (!isAdmin && cert.UserId != userId && cert.OrganizerId != userId)
                return Forbidden<CertificateDto>("Bạn không có quyền truy cập giấy chứng nhận này.");

            return ApiResponse<CertificateDto>.SuccessResponse(MapDto(cert, cert.Issuer?.FullName, cert.Revoker?.FullName));
        }

        public async Task<ApiResponse<PublicCertificateVerificationDto>> VerifyByCodeAsync(string certificateCode, CancellationToken ct = default)
        {
            var normalized = (certificateCode ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(normalized) || normalized.Length > 40)
            {
                return ApiResponse<PublicCertificateVerificationDto>.SuccessResponse(new PublicCertificateVerificationDto
                {
                    VerificationStatus = "NotFound",
                    CertificateCode = normalized,
                });
            }

            var cert = await _db.TournamentCertificates.AsNoTracking()
                .FirstOrDefaultAsync(c => c.CertificateCode == normalized, ct);

            if (cert == null)
            {
                return ApiResponse<PublicCertificateVerificationDto>.SuccessResponse(new PublicCertificateVerificationDto
                {
                    VerificationStatus = "NotFound",
                    CertificateCode = normalized,
                });
            }

            var isRevoked = string.Equals(cert.Status, CertificateStatuses.Revoked, StringComparison.OrdinalIgnoreCase);

            // BR-10 & BR-13: Return strictly verified snapshot without personal data (no email, phone, userCode, IDs)
            return ApiResponse<PublicCertificateVerificationDto>.SuccessResponse(new PublicCertificateVerificationDto
            {
                VerificationStatus = isRevoked ? "Revoked" : "Valid",
                CertificateCode = cert.CertificateCode,
                RecipientName = cert.RecipientName,
                TournamentName = cert.TournamentName,
                Achievement = cert.Achievement,
                AchievementLabel = cert.AchievementLabel,
                TournamentStartDate = cert.TournamentStartDate,
                TournamentEndDate = cert.TournamentEndDate,
                IssuedAt = cert.IssuedAt,
                OrganizerName = cert.OrganizerName,
                Status = cert.Status,
                RevokedAt = isRevoked ? cert.RevokedAt : null,
                RevocationReason = isRevoked ? cert.RevocationReason : null,
            });
        }

        public async Task<ApiResponse<CertificateDto>> RevokeAsync(
            int actorUserId, bool isAdmin, long id, RevokeCertificateRequest request, CancellationToken ct = default)
        {
            // BR-06: Only Admin may revoke certificates
            if (!isAdmin)
                return Forbidden<CertificateDto>("Chỉ quản trị viên mới có quyền thu hồi giấy chứng nhận.");

            // BR-07: Revocation reason is mandatory
            var reason = (request?.Reason ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(reason))
                return Bad<CertificateDto>("Bắt buộc phải nhập lý do thu hồi giấy chứng nhận.");
            if (reason.Length > MaxRevocationReasonLength)
                return Bad<CertificateDto>($"Lý do thu hồi tối đa {MaxRevocationReasonLength} ký tự.");

            var cert = await _db.TournamentCertificates
                .Include(c => c.Issuer)
                .FirstOrDefaultAsync(c => c.Id == id, ct);

            if (cert == null)
                return NotFound<CertificateDto>("Không tìm thấy giấy chứng nhận.");

            if (string.Equals(cert.Status, CertificateStatuses.Revoked, StringComparison.OrdinalIgnoreCase))
                return Conflict<CertificateDto>("Giấy chứng nhận này đã bị thu hồi trước đó.");

            // BR-11: Never delete; mark Revoked and preserve full history
            cert.Status = CertificateStatuses.Revoked;
            cert.RevokedAt = DateTime.UtcNow;
            cert.RevokedBy = actorUserId;
            cert.RevocationReason = reason;

            await _db.SaveChangesAsync(ct);
            await NotifyRevokedAsync(cert, actorUserId, ct);

            var revokerName = await _db.Users.AsNoTracking()
                .Where(u => u.UserId == actorUserId)
                .Select(u => u.FullName)
                .FirstOrDefaultAsync(ct);

            return ApiResponse<CertificateDto>.SuccessResponse(
                MapDto(cert, cert.Issuer?.FullName, revokerName),
                "Đã thu hồi giấy chứng nhận.");
        }

        public async Task<ApiResponse<AdminCertificateListResponse>> ListForAdminAsync(
            string? search, string? status, int? tournamentId, int page, int pageSize, CancellationToken ct = default)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

            var query = _db.TournamentCertificates.AsNoTracking()
                .Include(c => c.Issuer)
                .Include(c => c.Revoker)
                .AsQueryable();

            if (tournamentId.HasValue)
                query = query.Where(c => c.TournamentId == tournamentId.Value);

            var totalValid = await query.CountAsync(c => c.Status == CertificateStatuses.Valid, ct);
            var totalRevoked = await query.CountAsync(c => c.Status == CertificateStatuses.Revoked, ct);

            if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
            {
                var normalizedStatus = status.Trim();
                query = query.Where(c => c.Status == normalizedStatus);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                query = query.Where(c =>
                    c.CertificateCode.ToLower().Contains(term) ||
                    c.RecipientName.ToLower().Contains(term) ||
                    c.TournamentName.ToLower().Contains(term));
            }

            var totalCount = await query.CountAsync(ct);
            var items = await query
                .OrderByDescending(c => c.IssuedAt)
                .ThenByDescending(c => c.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);

            return ApiResponse<AdminCertificateListResponse>.SuccessResponse(new AdminCertificateListResponse
            {
                Items = items.Select(c => MapDto(c, c.Issuer?.FullName, c.Revoker?.FullName)).ToList(),
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize,
                ValidCount = totalValid,
                RevokedCount = totalRevoked,
            });
        }

        // ================================================================ eligibility computation

        private async Task<(bool HasConfirmedResults, List<EligibleCertificateRecipientDto> Recipients)> ComputeEligibleRecipientsAsync(
            CompetitionEntity competition, CancellationToken ct)
        {
            var matches = await _db.CompetitionMatches.AsNoTracking()
                .Include(m => m.Participants)
                    .ThenInclude(p => p.User)
                .Include(m => m.Participants)
                    .ThenInclude(p => p.Team)
                        .ThenInclude(t => t!.TeamMembers)
                            .ThenInclude(tm => tm.User)
                .Where(m => m.CompetitionId == competition.CompetitionId)
                .ToListAsync(ct);

            var finalMatch = matches.FirstOrDefault(m => m.NextMatchId == null);
            bool hasConfirmedResults = finalMatch != null
                && string.Equals(finalMatch.Status, "Completed", StringComparison.OrdinalIgnoreCase)
                && (finalMatch.WinnerUserId.HasValue || finalMatch.WinnerTeamId.HasValue);

            var result = new List<EligibleCertificateRecipientDto>();
            var addedKeys = new HashSet<(int UserId, string Achievement)>();

            if (!hasConfirmedResults || finalMatch == null)
                return (false, result);

            void AddEntry(int userId, string? fullName, int? teamId, string? teamName, string achievement)
            {
                if (userId <= 0) return;
                if (!AchievementMeta.TryGetValue(achievement, out var meta)) return;
                if (!addedKeys.Add((userId, meta.Canonical))) return;

                result.Add(new EligibleCertificateRecipientDto
                {
                    UserId = userId,
                    TeamId = teamId,
                    RecipientName = ResolveRealName(fullName, "Thí sinh"),
                    TeamName = teamName,
                    Achievement = meta.Canonical,
                    AchievementLabel = meta.Label,
                    Citation = meta.Citation,
                });
            }

            void AddSide(MatchParticipant side, string achievement)
            {
                if (side.UserId.HasValue)
                {
                    AddEntry(side.UserId.Value, side.User?.FullName, null, null, achievement);
                }
                else if (side.TeamId.HasValue && side.Team != null)
                {
                    foreach (var member in side.Team.TeamMembers)
                    {
                        AddEntry(member.UserId, member.User?.FullName, side.TeamId, side.Team.TeamName, achievement);
                    }
                }
            }

            // 1. Champion & Runner-up from the Final match
            var finalWinner = finalMatch.Participants.FirstOrDefault(p =>
                p.IsWinner ||
                (finalMatch.WinnerUserId.HasValue && p.UserId == finalMatch.WinnerUserId) ||
                (finalMatch.WinnerTeamId.HasValue && p.TeamId == finalMatch.WinnerTeamId));

            if (finalWinner != null)
            {
                AddSide(finalWinner, CertificateAchievements.Champion);
            }
            else if (finalMatch.WinnerUserId.HasValue)
            {
                var winnerName = await _db.Users.AsNoTracking()
                    .Where(u => u.UserId == finalMatch.WinnerUserId.Value)
                    .Select(u => u.FullName)
                    .FirstOrDefaultAsync(ct);
                AddEntry(finalMatch.WinnerUserId.Value, winnerName, null, null, CertificateAchievements.Champion);
            }
            else if (finalMatch.WinnerTeamId.HasValue)
            {
                var team = await _db.CompetitionTeams.AsNoTracking()
                    .Include(t => t.TeamMembers).ThenInclude(m => m.User)
                    .FirstOrDefaultAsync(t => t.TeamId == finalMatch.WinnerTeamId.Value, ct);
                if (team != null)
                {
                    foreach (var member in team.TeamMembers)
                        AddEntry(member.UserId, member.User?.FullName, team.TeamId, team.TeamName, CertificateAchievements.Champion);
                }
            }

            var finalLoser = finalMatch.Participants.FirstOrDefault(p =>
                finalWinner == null ? !p.IsWinner : p.MatchParticipantId != finalWinner.MatchParticipantId);
            if (finalLoser != null)
                AddSide(finalLoser, CertificateAchievements.RunnerUp);

            // 2. Third Place from Semi-final losers
            var semiFinals = matches.Where(m =>
                m.NextMatchId == finalMatch.CompetitionMatchId &&
                string.Equals(m.Status, "Completed", StringComparison.OrdinalIgnoreCase));

            foreach (var sf in semiFinals)
            {
                var sfLoser = sf.Participants.FirstOrDefault(p =>
                    !p.IsWinner &&
                    (!sf.WinnerUserId.HasValue || p.UserId != sf.WinnerUserId) &&
                    (!sf.WinnerTeamId.HasValue || p.TeamId != sf.WinnerTeamId));
                if (sfLoser != null)
                    AddSide(sfLoser, CertificateAchievements.ThirdPlace);
            }

            // 3. Best Speaker (INDIVIDUAL competitions with recorded FinalScore)
            if (string.Equals(competition.CompetitionType, "INDIVIDUAL", StringComparison.OrdinalIgnoreCase))
            {
                var scoredParticipants = matches
                    .Where(m => string.Equals(m.Status, "Completed", StringComparison.OrdinalIgnoreCase))
                    .SelectMany(m => m.Participants)
                    .Where(p => p.UserId.HasValue && p.FinalScore.HasValue)
                    .GroupBy(p => p.UserId!.Value)
                    .Select(g => new
                    {
                        UserId = g.Key,
                        FullName = g.Select(x => x.User?.FullName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)),
                        AvgScore = g.Average(x => x.FinalScore!.Value),
                    })
                    .OrderByDescending(x => x.AvgScore)
                    .FirstOrDefault();

                if (scoredParticipants != null)
                {
                    AddEntry(scoredParticipants.UserId, scoredParticipants.FullName, null, null, CertificateAchievements.BestSpeaker);
                }
            }

            // 4. Participant (everyone who competed in at least 1 completed match)
            var completedParticipants = matches
                .Where(m => string.Equals(m.Status, "Completed", StringComparison.OrdinalIgnoreCase))
                .SelectMany(m => m.Participants);

            foreach (var p in completedParticipants)
                AddSide(p, CertificateAchievements.Participant);

            return (true, result);
        }

        private async Task<List<CertificateDto>> LoadTournamentCertificatesAsync(int tournamentId, CancellationToken ct)
        {
            var rows = await _db.TournamentCertificates.AsNoTracking()
                .Include(c => c.Issuer)
                .Include(c => c.Revoker)
                .Where(c => c.TournamentId == tournamentId)
                .OrderByDescending(c => c.IssuedAt)
                .ThenByDescending(c => c.Id)
                .ToListAsync(ct);

            return rows.Select(c => MapDto(c, c.Issuer?.FullName, c.Revoker?.FullName)).ToList();
        }

        private static void MergeExistingStatus(
            List<EligibleCertificateRecipientDto> eligible,
            List<CertificateDto> issued)
        {
            foreach (var item in eligible)
            {
                var matching = issued.Where(c =>
                    c.UserId == item.UserId &&
                    string.Equals(c.Achievement, item.Achievement, StringComparison.OrdinalIgnoreCase)).ToList();

                var active = matching.FirstOrDefault(c =>
                    string.Equals(c.Status, CertificateStatuses.Valid, StringComparison.OrdinalIgnoreCase));

                item.AlreadyIssued = active != null;
                item.ExistingCertificateId = active?.Id;
                item.ExistingCertificateCode = active?.CertificateCode;
                item.RevokedCount = matching.Count(c =>
                    string.Equals(c.Status, CertificateStatuses.Revoked, StringComparison.OrdinalIgnoreCase));
            }
        }

        // Thông báo gửi sau khi đã lưu; NotificationService không ném lỗi nên không làm hỏng việc cấp/thu hồi.
        private async Task NotifyIssuedAsync(TournamentCertificate cert, CancellationToken ct)
        {
            if (_notifications != null)
            {
                await _notifications.NotifyAsync(cert.UserId, Notices.CertificateIssued(
                    cert.Id, cert.TournamentId, cert.TournamentName, cert.AchievementLabel, cert.CertificateCode), ct);
            }
            if (_notifier != null)
            {
                await _notifier.NotifyCompetitionUpdatedAsync(cert.TournamentId, "certificates", new { recipientUserId = cert.UserId, action = "issued" }, ct);
            }
        }

        private async Task NotifyRevokedAsync(TournamentCertificate cert, int actorUserId, CancellationToken ct)
        {
            if (_notifications != null)
            {
                await _notifications.NotifyAsync(cert.UserId, Notices.CertificateRevoked(
                    cert.Id, cert.TournamentId, cert.TournamentName, cert.AchievementLabel, cert.CertificateCode,
                    cert.RevocationReason, forOrganizer: false), ct);

                // Ban tổ chức đã cấp chứng nhận cũng được báo (trừ khi chính họ thu hồi hoặc họ là người nhận)
                if (cert.OrganizerId != actorUserId && cert.OrganizerId != cert.UserId)
                    await _notifications.NotifyAsync(cert.OrganizerId, Notices.CertificateRevoked(
                        cert.Id, cert.TournamentId, cert.TournamentName, cert.AchievementLabel, cert.CertificateCode,
                        cert.RevocationReason, forOrganizer: true), ct);
            }
            if (_notifier != null)
            {
                await _notifier.NotifyCompetitionUpdatedAsync(cert.TournamentId, "certificates", new { recipientUserId = cert.UserId, action = "revoked" }, ct);
            }
        }

        private async Task<string> GenerateUniqueCodeAsync(int year, CancellationToken ct)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                var randomBytes = RandomNumberGenerator.GetBytes(4);
                var token = Convert.ToHexString(randomBytes);
                var code = $"ADPP-{year}-{token}";
                var exists = await _db.TournamentCertificates.AsNoTracking()
                    .AnyAsync(c => c.CertificateCode == code, ct);
                if (!exists)
                    return code;
            }
            return $"ADPP-{year}-{Guid.NewGuid():N}"[..21].ToUpperInvariant();
        }

        private static string ResolveOfficialOrganizerName(CompetitionEntity competition)
        {
            if (!string.IsNullOrWhiteSpace(competition.Creator?.OrganizationName))
                return competition.Creator.OrganizationName.Trim();
            if (!string.IsNullOrWhiteSpace(competition.Creator?.FullName))
                return $"Ban Tổ Chức · {competition.Creator.FullName.Trim()}";
            return "Ban Tổ Chức Giải Tranh Biện ADPP";
        }

        private static string ResolveRealName(string? fullName, string fallback)
        {
            var trimmed = (fullName ?? string.Empty).Trim();
            return string.IsNullOrWhiteSpace(trimmed) ? fallback : trimmed;
        }

        private static string ResolveCustomOrDefault(string? custom, string fallback, int maxLen)
        {
            var value = string.IsNullOrWhiteSpace(custom) ? fallback : custom.Trim();
            return value.Length > maxLen ? value[..maxLen] : value;
        }

        private static string? SanitizeOptionalUrl(string? url)
        {
            var trimmed = (url ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 500)
                return null;
            if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("/"))
            {
                return trimmed;
            }
            return null;
        }

        private static CertificateDto MapDto(TournamentCertificate c, string? issuerName, string? revokerName) => new()
        {
            Id = c.Id,
            CertificateCode = c.CertificateCode,
            UserId = c.UserId,
            TournamentId = c.TournamentId,
            OrganizerId = c.OrganizerId,
            TeamId = c.TeamId,
            RecipientName = c.RecipientName,
            TournamentName = c.TournamentName,
            OrganizerName = c.OrganizerName,
            RepresentativeName = c.RepresentativeName,
            RepresentativeTitle = c.RepresentativeTitle,
            Achievement = c.Achievement,
            AchievementLabel = c.AchievementLabel,
            Citation = c.Citation,
            OrganizerLogoUrl = c.OrganizerLogoUrl,
            SignatureUrl = c.SignatureUrl,
            TournamentStartDate = c.TournamentStartDate,
            TournamentEndDate = c.TournamentEndDate,
            IssuedAt = c.IssuedAt,
            IssuedBy = c.IssuedBy,
            IssuedByName = issuerName,
            Status = c.Status,
            RevokedAt = c.RevokedAt,
            RevokedBy = c.RevokedBy,
            RevokedByName = revokerName,
            RevocationReason = c.RevocationReason,
            CreatedAt = c.CreatedAt,
        };

        private static ApiResponse<T> NotFound<T>(string message) => ApiResponse<T>.FailureResponse(message, CompetitionErrorCodes.NotFound);
        private static ApiResponse<T> Forbidden<T>(string message) => ApiResponse<T>.FailureResponse(message, CompetitionErrorCodes.Forbidden);
        private static ApiResponse<T> Conflict<T>(string message) => ApiResponse<T>.FailureResponse(message, CompetitionErrorCodes.Conflict);
        private static ApiResponse<T> Bad<T>(string message) => ApiResponse<T>.FailureResponse(message, CompetitionErrorCodes.BadRequest);
    }
}
