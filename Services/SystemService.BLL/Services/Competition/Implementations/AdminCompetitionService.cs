using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Admin;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;

namespace SystemService.BLL.Services.Competition.Implementations
{
    /// <summary>
    /// Admin side of competitions: list and read every competition, hide it from the public lists, or block it (hide and
    /// freeze). Admins never edit a competition: its content is the organizer's responsibility under the policy.
    /// </summary>
    public sealed class AdminCompetitionService : IAdminCompetitionService
    {
        private const int MaxPageSize = 50;
        private const int MaxBlockReason = 1000;
        private const int MaxHideReason = 500;

        private readonly SystemDbContext _db;
        private readonly ICompetitionReviewService _review;
        private readonly INotificationService? _notifications;
        private readonly ICompetitionRealtimeNotifier? _notifier;

        public AdminCompetitionService(SystemDbContext db, ICompetitionReviewService review, INotificationService? notifications = null, ICompetitionRealtimeNotifier? notifier = null)
        {
            _db = db;
            _review = review;
            _notifications = notifications;
            _notifier = notifier;
        }

        public async Task<ApiResponse<AdminCompetitionListResponse>> ListAsync(AdminCompetitionQuery q, CancellationToken ct = default)
        {
            var page = Math.Max(1, q.Page);
            var pageSize = Math.Clamp(q.PageSize, 1, MaxPageSize);

            var query = _db.Competitions.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(q.Keyword))
            {
                var k = q.Keyword.Trim();
                query = query.Where(c => c.Title.Contains(k) || c.Creator.FullName.Contains(k) || c.Creator.Email.Contains(k));
            }
            if (!string.IsNullOrWhiteSpace(q.Status)) query = query.Where(c => c.Status == q.Status);
            if (!string.IsNullOrWhiteSpace(q.ApprovalStatus)) query = query.Where(c => c.ApprovalStatus == q.ApprovalStatus);
            if (!string.IsNullOrWhiteSpace(q.CompetitionType)) query = query.Where(c => c.CompetitionType == q.CompetitionType.ToUpper());
            switch (q.Visibility?.Trim().ToLowerInvariant())
            {
                case "hidden": query = query.Where(c => c.IsHidden); break;
                case "blocked": query = query.Where(c => c.IsBlocked); break;
                case "visible": query = query.Where(c => !c.IsHidden && !c.IsBlocked); break;
            }

            var total = await query.CountAsync(ct);
            var rows = await query
                .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.CompetitionId)
                .Skip((page - 1) * pageSize).Take(pageSize)
                .Select(c => new
                {
                    Dto = new AdminCompetitionItem
                    {
                        CompetitionId = c.CompetitionId,
                        Title = c.Title,
                        CompetitionType = c.CompetitionType,
                        Status = c.Status,
                        ApprovalStatus = c.ApprovalStatus,
                        ExpectedReviewBy = c.ExpectedReviewBy,
                        IsPublic = c.IsPublic,
                        IsHidden = c.IsHidden,
                        IsBlocked = c.IsBlocked,
                        OrganizerId = c.CreatedBy,
                        OrganizerName = c.Creator.FullName,
                        OrganizerEmail = c.Creator.Email,
                        RegistrationStart = c.RegistrationStart,
                        RegistrationEnd = c.RegistrationEnd,
                        StartDate = c.StartDate,
                        CreatedAt = c.CreatedAt,
                        Participants = c.CompetitionType == "TEAM"
                            ? c.Teams.Count(t => t.Status == "Active")
                            : c.Registrations.Count(r => r.Status == "Approved"),
                        MaxParticipants = c.MaxParticipants,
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

            var all = _db.Competitions.AsNoTracking();
            return ApiResponse<AdminCompetitionListResponse>.SuccessResponse(new AdminCompetitionListResponse
            {
                Items = items,
                TotalCount = total,
                Page = page,
                PageSize = pageSize,
                HiddenCount = await all.CountAsync(c => c.IsHidden, ct),
                BlockedCount = await all.CountAsync(c => c.IsBlocked, ct),
                PendingReviewCount = await all.CountAsync(c => c.ApprovalStatus == CompetitionApprovalStatuses.Pending
                    && c.Status != "Completed" && c.Status != "Cancelled", ct),
            });
        }

        public async Task<ApiResponse<AdminCompetitionDetail>> GetAsync(int competitionId, CancellationToken ct = default)
        {
            var info = await _review.GetForAdminAsync(competitionId, ct);
            if (!info.Success) return ApiResponse<AdminCompetitionDetail>.FailureResponse(info.Message, info.Errors);

            var c = await _db.Competitions.AsNoTracking().FirstAsync(x => x.CompetitionId == competitionId, ct);
            var names = await NamesAsync(new[] { c.HiddenBy, c.BlockedBy }, ct);

            var registrations = await _db.CompetitionRegistrations.AsNoTracking()
                .Where(r => r.CompetitionId == competitionId)
                .OrderBy(r => r.RegisteredAt)
                .Select(r => new AdminParticipantRow
                {
                    UserId = r.UserId, FullName = r.User.FullName, Email = r.User.Email, Status = r.Status, RegisteredAt = r.RegisteredAt,
                })
                .ToListAsync(ct);
            var teams = await _db.CompetitionTeams.AsNoTracking()
                .Where(t => t.CompetitionId == competitionId)
                .OrderBy(t => t.CreatedAt)
                .Select(t => new AdminTeamRow
                {
                    TeamId = t.TeamId,
                    TeamName = t.TeamName,
                    Status = t.Status,
                    CaptainName = t.Captain.FullName,
                    MemberNames = t.TeamMembers.Select(m => m.User.FullName).ToList(),
                })
                .ToListAsync(ct);
            var judges = await _db.CompetitionJudges.AsNoTracking()
                .Where(j => j.CompetitionId == competitionId)
                .Select(j => new AdminJudgeRow { UserId = j.UserId, FullName = j.User.FullName, Email = j.User.Email })
                .ToListAsync(ct);
            var matches = await _db.CompetitionMatches.AsNoTracking()
                .Where(m => m.CompetitionId == competitionId)
                .GroupBy(m => m.Status)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync(ct);

            return ApiResponse<AdminCompetitionDetail>.SuccessResponse(new AdminCompetitionDetail
            {
                Competition = info.Data!.Competition,
                Organizer = info.Data.Organizer,
                Review = info.Data.Review,
                Moderation = new AdminModerationInfo
                {
                    IsHidden = c.IsHidden,
                    HiddenAt = c.HiddenAt,
                    HiddenByName = c.HiddenBy is int h && names.TryGetValue(h, out var hn) ? hn : null,
                    HiddenReason = c.HiddenReason,
                    IsBlocked = c.IsBlocked,
                    BlockedAt = c.BlockedAt,
                    BlockedByName = c.BlockedBy is int b && names.TryGetValue(b, out var bn) ? bn : null,
                    BlockReason = c.BlockReason,
                },
                Registrations = registrations,
                Teams = teams,
                Judges = judges,
                RoundCount = await _db.CompetitionRounds.CountAsync(r => r.CompetitionId == competitionId, ct),
                MatchesByStatus = matches.ToDictionary(m => m.Key, m => m.Count),
            });
        }

        public async Task<ApiResponse<AdminModerationInfo>> BlockAsync(int adminId, int competitionId, string? reason, CancellationToken ct = default)
        {
            reason = reason?.Trim();
            if (string.IsNullOrEmpty(reason))
                return Fail("Hãy nhập lý do khóa giải để ban tổ chức biết.", CompetitionErrorCodes.BadRequest);
            if (reason.Length > MaxBlockReason)
                return Fail($"Lý do tối đa {MaxBlockReason} ký tự.", CompetitionErrorCodes.BadRequest);

            var c = await _db.Competitions.FirstOrDefaultAsync(x => x.CompetitionId == competitionId, ct);
            if (c == null) return Fail("Không tìm thấy giải đấu.", CompetitionErrorCodes.NotFound);
            if (c.IsBlocked) return Fail("Giải đã bị khóa.", CompetitionErrorCodes.Conflict);

            c.IsBlocked = true;
            c.BlockedAt = DateTime.UtcNow;
            c.BlockedBy = adminId;
            c.BlockReason = reason;
            c.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            if (_notifications != null)
                await _notifications.NotifyAsync(c.CreatedBy, Notices.CompetitionBlocked(c.CompetitionId, c.Title, reason), ct);
            if (_notifier != null)
            {
                await _notifier.NotifyCompetitionListChangedAsync(c.CompetitionId, "blocked", c.Status, ct);
                await _notifier.NotifyCompetitionUpdatedAsync(c.CompetitionId, "status", new { isBlocked = true }, ct);
            }
            return ApiResponse<AdminModerationInfo>.SuccessResponse(await ModerationAsync(c, ct), "Đã khóa giải.");
        }

        public async Task<ApiResponse<AdminModerationInfo>> UnblockAsync(int adminId, int competitionId, CancellationToken ct = default)
        {
            var c = await _db.Competitions.FirstOrDefaultAsync(x => x.CompetitionId == competitionId, ct);
            if (c == null) return Fail("Không tìm thấy giải đấu.", CompetitionErrorCodes.NotFound);
            if (!c.IsBlocked) return Fail("Giải không bị khóa.", CompetitionErrorCodes.Conflict);

            c.IsBlocked = false;
            c.BlockedAt = null;
            c.BlockedBy = null;
            c.BlockReason = null;
            c.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            if (_notifications != null)
                await _notifications.NotifyAsync(c.CreatedBy, Notices.CompetitionUnblocked(c.CompetitionId, c.Title), ct);
            if (_notifier != null)
            {
                await _notifier.NotifyCompetitionListChangedAsync(c.CompetitionId, "unblocked", c.Status, ct);
                await _notifier.NotifyCompetitionUpdatedAsync(c.CompetitionId, "status", new { isBlocked = false }, ct);
            }
            return ApiResponse<AdminModerationInfo>.SuccessResponse(await ModerationAsync(c, ct), "Đã mở khóa giải.");
        }

        public async Task<ApiResponse<AdminModerationInfo>> HideAsync(int adminId, int competitionId, string? reason, CancellationToken ct = default)
        {
            reason = reason?.Trim();
            if (reason?.Length > MaxHideReason)
                return Fail($"Lý do tối đa {MaxHideReason} ký tự.", CompetitionErrorCodes.BadRequest);

            var c = await _db.Competitions.FirstOrDefaultAsync(x => x.CompetitionId == competitionId, ct);
            if (c == null) return Fail("Không tìm thấy giải đấu.", CompetitionErrorCodes.NotFound);
            if (c.IsHidden) return Fail("Giải đã bị ẩn.", CompetitionErrorCodes.Conflict);

            c.IsHidden = true;
            c.HiddenAt = DateTime.UtcNow;
            c.HiddenBy = adminId;
            c.HiddenReason = string.IsNullOrEmpty(reason) ? null : reason;
            c.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            if (_notifications != null)
                await _notifications.NotifyAsync(c.CreatedBy, Notices.CompetitionHidden(c.CompetitionId, c.Title, c.HiddenReason), ct);
            if (_notifier != null)
            {
                await _notifier.NotifyCompetitionListChangedAsync(c.CompetitionId, "hidden", c.Status, ct);
                await _notifier.NotifyCompetitionUpdatedAsync(c.CompetitionId, "status", new { isHidden = true }, ct);
            }
            return ApiResponse<AdminModerationInfo>.SuccessResponse(await ModerationAsync(c, ct), "Đã ẩn giải khỏi trang chính.");
        }

        public async Task<ApiResponse<AdminModerationInfo>> UnhideAsync(int adminId, int competitionId, CancellationToken ct = default)
        {
            var c = await _db.Competitions.FirstOrDefaultAsync(x => x.CompetitionId == competitionId, ct);
            if (c == null) return Fail("Không tìm thấy giải đấu.", CompetitionErrorCodes.NotFound);
            if (!c.IsHidden) return Fail("Giải đang hiện trên trang chính.", CompetitionErrorCodes.Conflict);

            c.IsHidden = false;
            c.HiddenAt = null;
            c.HiddenBy = null;
            c.HiddenReason = null;
            c.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            if (_notifications != null)
                await _notifications.NotifyAsync(c.CreatedBy, Notices.CompetitionUnhidden(c.CompetitionId, c.Title), ct);
            if (_notifier != null)
            {
                await _notifier.NotifyCompetitionListChangedAsync(c.CompetitionId, "unhidden", c.Status, ct);
                await _notifier.NotifyCompetitionUpdatedAsync(c.CompetitionId, "status", new { isHidden = false }, ct);
            }
            return ApiResponse<AdminModerationInfo>.SuccessResponse(await ModerationAsync(c, ct), "Giải đã hiện lại trên trang chính.");
        }

        private async Task<AdminModerationInfo> ModerationAsync(SystemService.DAL.Entities.Competition.Competition c, CancellationToken ct)
        {
            var names = await NamesAsync(new[] { c.HiddenBy, c.BlockedBy }, ct);
            return new AdminModerationInfo
            {
                IsHidden = c.IsHidden,
                HiddenAt = c.HiddenAt,
                HiddenByName = c.HiddenBy is int h && names.TryGetValue(h, out var hn) ? hn : null,
                HiddenReason = c.HiddenReason,
                IsBlocked = c.IsBlocked,
                BlockedAt = c.BlockedAt,
                BlockedByName = c.BlockedBy is int b && names.TryGetValue(b, out var bn) ? bn : null,
                BlockReason = c.BlockReason,
            };
        }

        private async Task<Dictionary<int, string>> NamesAsync(IEnumerable<int?> ids, CancellationToken ct)
        {
            var list = ids.Where(i => i.HasValue).Select(i => i!.Value).Distinct().ToList();
            if (list.Count == 0) return new Dictionary<int, string>();
            return await _db.Users.AsNoTracking().Where(u => list.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.FullName, ct);
        }

        private static ApiResponse<AdminModerationInfo> Fail(string message, string code) => ApiResponse<AdminModerationInfo>.FailureResponse(message, code);
    }
}
