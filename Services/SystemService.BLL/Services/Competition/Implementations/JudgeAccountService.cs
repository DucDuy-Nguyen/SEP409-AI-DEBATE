using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Judge;
using SystemService.BLL.DTOs.Identity;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Identity;
using SystemService.BLL.Services.Identity.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Identity;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.BLL.Services.Competition.Implementations
{
    public sealed class JudgeAccountService : IJudgeAccountService
    {
        /// <summary>A JudgeOnly account is locked this long after the last of its competitions ended (time to look back at results).</summary>
        public static readonly TimeSpan LockAfter = TimeSpan.FromDays(3);
        public const int MaxInvitesPerRequest = 50;
        private const int MaxNameLength = 150;
        private static readonly string[] FinishedStatuses = { "Completed", "Cancelled" };
        private static readonly string[] DefaultOrigins = { "http://localhost:5173", "http://localhost:5174" };

        private readonly SystemDbContext _db;
        private readonly IConfiguration _configuration;
        private readonly IEmailService? _email;
        private readonly INotificationService? _notifications;
        private readonly ICompetitionRealtimeNotifier? _notifier;

        public JudgeAccountService(SystemDbContext db, IConfiguration configuration, IEmailService? email = null,
            INotificationService? notifications = null, ICompetitionRealtimeNotifier? notifier = null)
        {
            _db = db;
            _configuration = configuration;
            _email = email;
            _notifications = notifications;
            _notifier = notifier;
        }

        private string SigningKey => _configuration["Jwt:Key"]
            ?? throw new InvalidOperationException("Jwt:Key is not configured.");

        // ---------------------------------------------------------------- invite

        public async Task<ApiResponse<InviteJudgesResponse>> InviteAsync(int competitionId, int actorId, InviteJudgesRequest request,
            CancellationToken ct = default)
        {
            var items = request?.Judges ?? new List<InviteJudgeItem>();
            if (items.Count == 0 || items.Any(i => i == null))
                return Fail("Hãy nhập ít nhất một email giám khảo.", CompetitionErrorCodes.BadRequest);
            if (items.Count > MaxInvitesPerRequest)
                return Fail($"Mỗi lần mời tối đa {MaxInvitesPerRequest} giám khảo.", CompetitionErrorCodes.BadRequest);
            if (!TryResolveOrigin(request!.FrontendOrigin, out var origin))
                return Fail("Invalid frontend origin.", CompetitionErrorCodes.BadRequest);
            if (await CompetitionStaff.IsBlockedAsync(_db, competitionId, ct))
                return Fail(CompetitionStaff.BlockedMessage, CompetitionErrorCodes.Conflict);

            var results = new List<InviteJudgeResult>();
            var resolved = new List<(InviteJudgeResult Result, User User)>();
            var toEmail = new List<(User User, bool SendLink, bool NewOnPanel)>();
            CompetitionEntity? competition;

            await using (var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct))
            {
                competition = await LockCompetitionAsync(competitionId, ct);
                if (competition == null) return Fail("Competition not found.", CompetitionErrorCodes.NotFound);
                if (competition.CreatedBy != actorId)
                    return Fail("Only the competition creator may manage judges.", CompetitionErrorCodes.Forbidden);
                if (FinishedStatuses.Contains(competition.Status))
                    return Fail("Judges cannot change after the competition has ended.", CompetitionErrorCodes.Conflict);

                var organizerRole = await _db.Roles.SingleOrDefaultAsync(r => r.RoleName == "Organizer", ct)
                    ?? throw new InvalidOperationException("Role 'Organizer' is missing in the database configuration.");
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var item in items)
                {
                    var email = item.Email?.Trim().ToLowerInvariant() ?? string.Empty;
                    var result = new InviteJudgeResult { Email = email };
                    results.Add(result);
                    if (email.Length == 0 || email.Length > 255 || !new EmailAddressAttribute().IsValid(email))
                    {
                        Failed(result, "Email không hợp lệ.");
                        continue;
                    }
                    if (!seen.Add(email))
                    {
                        Failed(result, "Email bị lặp trong danh sách.");
                        continue;
                    }

                    var user = await _db.Users.SingleOrDefaultAsync(u => u.Email == email, ct);
                    bool created = false;
                    if (user == null)
                    {
                        var name = item.FullName?.Trim();
                        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
                        {
                            Failed(result, $"Email chưa có tài khoản: hãy nhập họ tên (tối đa {MaxNameLength} ký tự) để tạo tài khoản giám khảo.");
                            continue;
                        }
                        user = new User
                        {
                            FullName = name,
                            Email = email,
                            PasswordHash = null,
                            OrganizerVerificationStatus = OrganizerVerificationStatuses.JudgeOnly,
                            CanJudgeMatches = false,
                            IsActive = true,
                            IsEmailVerified = false,
                            CreatedAt = DateTime.UtcNow,
                        };
                        user.UserRoles.Add(new UserRole { Role = organizerRole, AssignedAt = DateTime.UtcNow });
                        _db.Users.Add(user);
                        created = true;
                    }
                    else
                    {
                        // A JudgeOnly account locked after an earlier competition opens again when it is invited again
                        bool reopen = !user.IsActive && OrganizerVerificationStatuses.IsJudgeOnly(user.OrganizerVerificationStatus);
                        if (reopen) user.IsActive = true;
                        if (await CompetitionStaff.JudgeIneligibilityAsync(_db, competition, user, ct) is { } ineligible)
                        {
                            if (reopen) user.IsActive = false;
                            Failed(result, ineligible);
                            continue;
                        }
                        if (reopen) user.UpdatedAt = DateTime.UtcNow;
                    }

                    bool alreadyJudge = !created && await _db.CompetitionJudges
                        .AnyAsync(j => j.CompetitionId == competitionId && j.UserId == user.UserId, ct);
                    if (!alreadyJudge)
                        _db.CompetitionJudges.Add(new CompetitionJudge { Competition = competition, User = user, AssignedAt = DateTime.UtcNow });

                    bool sendLink = OrganizerVerificationStatuses.IsJudgeOnly(user.OrganizerVerificationStatus) && user.PasswordHash == null;
                    result.Outcome = created ? InviteJudgeOutcomes.AccountCreated
                        : alreadyJudge ? InviteJudgeOutcomes.AlreadyJudge : InviteJudgeOutcomes.Added;
                    result.FullName = user.FullName;
                    result.SetupLinkSent = sendLink;
                    resolved.Add((result, user));
                    if (!alreadyJudge || sendLink) toEmail.Add((user, sendLink, !alreadyJudge));
                }

                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }

            // After the commit: ids exist, and nothing is sent for invitations that were not saved
            foreach (var (result, user) in resolved) result.UserId = user.UserId;

            foreach (var (user, sendLink, newOnPanel) in toEmail)
            {
                string? link = sendLink
                    ? $"{origin}/judge-setup?token={Uri.EscapeDataString(JudgeSetupTokens.Create(user.UserId, user.PasswordHash, SigningKey, DateTime.UtcNow))}"
                    : null;
                if (_email != null)
                    await _email.SendJudgeInvitationAsync(user.Email, user.FullName, competition!.Title, link, ct);
                if (newOnPanel && _notifications != null)
                    await _notifications.NotifyAsync(user.UserId, Notices.CompetitionJudgeAdded(competitionId, competition!.Title), ct);
                if (newOnPanel && _notifier != null)
                    await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "judges", new { judgeUserId = user.UserId, action = "added" }, ct);
            }

            int ok = results.Count(r => r.Outcome != InviteJudgeOutcomes.Failed);
            return ApiResponse<InviteJudgesResponse>.SuccessResponse(
                new InviteJudgesResponse { CompetitionId = competitionId, Results = results },
                $"Đã xử lý {ok}/{results.Count} giám khảo.");
        }

        public async Task<ApiResponse<InviteJudgesResponse>> InviteFromExcelAsync(int competitionId, int actorId, Stream file,
            string? frontendOrigin, CancellationToken ct = default)
        {
            // Who may invite first, so a stranger learns nothing from reading their file
            var owner = await _db.Competitions.AsNoTracking().Where(c => c.CompetitionId == competitionId)
                .Select(c => (int?)c.CreatedBy).SingleOrDefaultAsync(ct);
            if (owner == null) return Fail("Competition not found.", CompetitionErrorCodes.NotFound);
            if (owner != actorId) return Fail("Only the competition creator may manage judges.", CompetitionErrorCodes.Forbidden);

            var parsed = JudgeInviteExcel.Parse(file, MaxInvitesPerRequest);
            if (parsed.Error != null) return Fail(parsed.Error, CompetitionErrorCodes.BadRequest);

            var request = new InviteJudgesRequest
            {
                Judges = parsed.Rows.Select(r => new InviteJudgeItem { Email = r.Email, FullName = r.FullName }).ToList(),
                FrontendOrigin = frontendOrigin,
            };
            var response = await InviteAsync(competitionId, actorId, request, ct);
            // InviteAsync gives one result per item, in order: the rows are only tagged while that holds
            if (response.Success && response.Data!.Results.Count == parsed.Rows.Count)
                for (int i = 0; i < parsed.Rows.Count; i++)
                    response.Data.Results[i].Row = parsed.Rows[i].RowNumber;
            return response;
        }

        private static void Failed(InviteJudgeResult result, string message)
        {
            result.Outcome = InviteJudgeOutcomes.Failed;
            result.Message = message;
        }

        /// <summary>The FE origin the link points to: the requested one if allowed, else the configured one.</summary>
        private bool TryResolveOrigin(string? requested, out string origin)
        {
            var configured = (_configuration["App:FrontendBaseUrl"] ?? _configuration["PayOS:FrontendOrigin"])?.Trim().TrimEnd('/');
            var allowed = new HashSet<string>(DefaultOrigins, StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(configured)) allowed.Add(configured);
            origin = (string.IsNullOrWhiteSpace(requested) ? configured ?? DefaultOrigins[0] : requested).Trim().TrimEnd('/');
            return allowed.Contains(origin);
        }

        // ---------------------------------------------------------------- set password

        public async Task<ApiResponse<JudgeSetupInfoResponse>> GetSetupInfoAsync(string? token, CancellationToken ct = default)
        {
            var user = await UserForTokenAsync(token, ct);
            if (user == null) return ApiResponse<JudgeSetupInfoResponse>.FailureResponse(InvalidLink, CompetitionErrorCodes.BadRequest);

            // Cancelled competitions are left out; finished ones stay (results may still be looked at)
            var competitions = await _db.CompetitionJudges.AsNoTracking()
                .Where(j => j.UserId == user.UserId && j.Competition.Status != "Cancelled")
                .OrderBy(j => j.Competition.StartDate).ThenBy(j => j.CompetitionId)
                .Select(j => new JudgeCompetitionItem
                {
                    CompetitionId = j.CompetitionId,
                    Title = j.Competition.Title,
                    Status = j.Competition.Status,
                    StartDate = j.Competition.StartDate,
                    EndDate = j.Competition.EndDate,
                    OrganizerName = _db.Users.Where(u => u.UserId == j.Competition.CreatedBy).Select(u => u.FullName).FirstOrDefault() ?? string.Empty,
                })
                .ToListAsync(ct);
            return ApiResponse<JudgeSetupInfoResponse>.SuccessResponse(new JudgeSetupInfoResponse
            {
                Email = user.Email, FullName = user.FullName, Competitions = competitions,
            });
        }

        public async Task<ApiResponse<object>> CompleteSetupAsync(CompleteJudgeSetupRequest request, CancellationToken ct = default)
        {
            if (string.IsNullOrEmpty(request?.NewPassword) || request.NewPassword.Length < 8)
                return ApiResponse<object>.FailureResponse("Password must be at least 8 characters.", CompetitionErrorCodes.BadRequest);
            var user = await UserForTokenAsync(request.Token, ct);
            if (user == null) return ApiResponse<object>.FailureResponse(InvalidLink, CompetitionErrorCodes.BadRequest);

            // A new hash spends this link and every other one sent before
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
            user.IsEmailVerified = true; // the link reached this mailbox
            user.UpdatedAt = DateTime.UtcNow;
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                return ApiResponse<object>.FailureResponse(InvalidLink, CompetitionErrorCodes.BadRequest);
            }
            return ApiResponse<object>.SuccessResponse(new { user.Email }, "Đã đặt mật khẩu. Bạn có thể đăng nhập bằng email và mật khẩu này.");
        }

        private const string InvalidLink = "Liên kết không hợp lệ, đã hết hạn hoặc đã được dùng. Hãy nhờ ban tổ chức gửi lại lời mời.";

        private async Task<User?> UserForTokenAsync(string? token, CancellationToken ct)
        {
            if (!JudgeSetupTokens.TryRead(token, DateTime.UtcNow, out int userId)) return null;
            var user = await _db.Users.SingleOrDefaultAsync(u => u.UserId == userId, ct);
            if (user == null || !user.IsActive || !OrganizerVerificationStatuses.IsJudgeOnly(user.OrganizerVerificationStatus))
                return null;
            return JudgeSetupTokens.Matches(token!, user.UserId, user.PasswordHash, SigningKey) ? user : null;
        }

        // ---------------------------------------------------------------- lock after the competitions

        public async Task<int> LockFinishedJudgeAccountsAsync(DateTime nowUtc, CancellationToken ct = default)
        {
            var cutoff = nowUtc - LockAfter;
            var candidates = await _db.Users
                .Where(u => u.IsActive && u.OrganizerVerificationStatus == OrganizerVerificationStatuses.JudgeOnly
                    && !_db.CompetitionJudges.Any(j => j.UserId == u.UserId && !FinishedStatuses.Contains(j.Competition.Status)))
                .ToListAsync(ct);
            if (candidates.Count == 0) return 0;

            // When each one's last competition ended (none at all: counted from the account's creation)
            var candidateIds = candidates.Select(u => u.UserId).ToList();
            var ends = await _db.CompetitionJudges.AsNoTracking()
                .Where(j => candidateIds.Contains(j.UserId))
                .Select(j => new { j.UserId, End = j.Competition.CompletedAt ?? j.Competition.UpdatedAt ?? j.Competition.CreatedAt })
                .ToListAsync(ct);
            var lastEnd = ends.GroupBy(e => e.UserId).ToDictionary(g => g.Key, g => g.Max(e => e.End));
            var users = candidates.Where(u => (lastEnd.TryGetValue(u.UserId, out var end) ? end : u.CreatedAt) <= cutoff).ToList();
            if (users.Count == 0) return 0;

            var ids = users.Select(u => u.UserId).ToList();
            foreach (var user in users)
            {
                user.IsActive = false;
                user.UpdatedAt = nowUtc;
            }
            var tokens = await _db.RefreshTokens.Where(t => ids.Contains(t.UserId) && !t.IsRevoked).ToListAsync(ct);
            foreach (var token in tokens) token.IsRevoked = true;
            await _db.SaveChangesAsync(ct);
            return users.Count;
        }

        // ---------------------------------------------------------------- helpers

        private async Task<CompetitionEntity?> LockCompetitionAsync(int id, CancellationToken ct)
        {
            if (_db.Database.IsSqlServer())
                return await _db.Competitions.FromSqlInterpolated($"SELECT * FROM Competitions WITH (UPDLOCK, HOLDLOCK) WHERE CompetitionId = {id}").SingleOrDefaultAsync(ct);
            return await _db.Competitions.SingleOrDefaultAsync(c => c.CompetitionId == id, ct);
        }

        private static ApiResponse<InviteJudgesResponse> Fail(string message, string code)
            => ApiResponse<InviteJudgesResponse>.FailureResponse(message, code);
    }
}
