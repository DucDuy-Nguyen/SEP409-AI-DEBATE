using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.BLL.Services.Competition.Implementations
{
    public sealed class CompetitionDraftService : ICompetitionDraftService
    {
        private readonly SystemDbContext _db;
        private readonly IMediaStorage _storage;
        private readonly IEntitlementService _entitlements;
        private readonly ILogger<CompetitionDraftService> _logger;

        public CompetitionDraftService(SystemDbContext db, IMediaStorage storage, IEntitlementService entitlements,
            ILogger<CompetitionDraftService> logger)
        {
            _db = db;
            _storage = storage;
            _entitlements = entitlements;
            _logger = logger;
        }

        public async Task<ApiResponse<DeleteDraftCompetitionResponse>> DeleteDraftAsync(int userId, int competitionId,
            CancellationToken ct = default)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            // Locked until the commit: a submit for review, an approval or a second click waits, then sees the result
            var competition = _db.Database.IsSqlServer()
                ? await _db.Competitions
                    .FromSqlInterpolated($"SELECT * FROM Competitions WITH (UPDLOCK, ROWLOCK) WHERE CompetitionId = {competitionId}")
                    .FirstOrDefaultAsync(ct)
                : await _db.Competitions.FirstOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null)
                return Fail("Không tìm thấy giải đấu.", CompetitionErrorCodes.NotFound);
            if (competition.CreatedBy != userId)
                return Fail("Chỉ ban tổ chức của giải mới được xoá bản nháp.", CompetitionErrorCodes.Forbidden);
            if (competition.IsBlocked)
                return Fail("Giải đấu đang bị quản trị viên khóa nên không thể xoá.", CompetitionErrorCodes.Conflict);
            if (!IsDeletableDraft(competition))
                return Fail("Chỉ xoá được bản nháp chưa gửi duyệt hoặc đã bị từ chối.", CompetitionErrorCodes.Conflict);

            if (await HasActivityAsync(competitionId, ct))
                return Fail("Giải đã có đăng ký, đội, vòng đấu hoặc phiên tranh biện nên không thể xoá.", CompetitionErrorCodes.Conflict);

            var documents = await _db.CompetitionDocuments.Where(d => d.CompetitionId == competitionId).ToListAsync(ct);
            var fileKeys = documents.Select(d => d.StorageKey).ToList();
            if (!string.IsNullOrEmpty(competition.ImageKey)) fileKeys.Add(competition.ImageKey);

            _db.CompetitionDocuments.RemoveRange(documents);
            _db.CompetitionCriteriaWeights.RemoveRange(
                await _db.CompetitionCriteriaWeights.Where(w => w.CompetitionId == competitionId).ToListAsync(ct));
            _db.CompetitionJudges.RemoveRange(
                await _db.CompetitionJudges.Where(j => j.CompetitionId == competitionId).ToListAsync(ct));
            _db.Topics.RemoveRange(await _db.Topics.Where(t => t.CompetitionId == competitionId).ToListAsync(ct));
            _db.Competitions.Remove(competition);
            await _db.SaveChangesAsync(ct);

            var refund = await _entitlements.RefundOrganizerRightAsync(userId, competitionId, ct);
            if (!refund.Success)
            {
                await tx.RollbackAsync(ct);
                return Fail("Không hoàn được quyền tổ chức nên bản nháp chưa bị xoá.", CompetitionErrorCodes.Conflict);
            }

            await tx.CommitAsync(ct);

            await DeleteFilesAsync(competitionId, fileKeys);

            return ApiResponse<DeleteDraftCompetitionResponse>.SuccessResponse(new DeleteDraftCompetitionResponse
            {
                CompetitionId = competitionId,
                RefundedRights = refund.Data,
            }, refund.Data > 0
                ? "Đã xoá bản nháp và hoàn 1 quyền tổ chức."
                : "Đã xoá bản nháp.");
        }

        private static bool IsDeletableDraft(CompetitionEntity c)
            => string.Equals(c.Status, "Draft", StringComparison.OrdinalIgnoreCase)
               && (c.ApprovalStatus == CompetitionApprovalStatuses.NotSubmitted
                   || c.ApprovalStatus == CompetitionApprovalStatuses.Rejected);

        /// <summary>Anything that people already took part in keeps the competition (and its history) alive.</summary>
        private async Task<bool> HasActivityAsync(int competitionId, CancellationToken ct)
        {
            if (await _db.CompetitionRegistrations.AnyAsync(r => r.CompetitionId == competitionId, ct)) return true;
            if (await _db.CompetitionTeams.AnyAsync(t => t.CompetitionId == competitionId, ct)) return true;
            if (await _db.CompetitionRounds.AnyAsync(r => r.CompetitionId == competitionId, ct)) return true;
            if (await _db.CompetitionMatches.AnyAsync(m => m.CompetitionId == competitionId, ct)) return true;
            if (await _db.TournamentCertificates.AnyAsync(c => c.TournamentId == competitionId, ct)) return true;

            var topicIds = _db.Topics.Where(t => t.CompetitionId == competitionId).Select(t => t.TopicId);
            if (await _db.DebateSessions.AnyAsync(s => topicIds.Contains(s.TopicId), ct)) return true;
            return await _db.DebateChallenges.AnyAsync(c => topicIds.Contains(c.TopicId), ct);
        }

        /// <summary>After the commit: a file left behind is only wasted space, so failures are logged and ignored.</summary>
        private async Task DeleteFilesAsync(int competitionId, IEnumerable<string> keys)
        {
            foreach (var key in keys.Where(k => !string.IsNullOrEmpty(k)).Distinct())
            {
                try
                {
                    await _storage.DeleteAsync(key, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not delete file {Key} of deleted draft competition {CompetitionId}", key, competitionId);
                }
            }
        }

        private static ApiResponse<DeleteDraftCompetitionResponse> Fail(string message, string code)
            => ApiResponse<DeleteDraftCompetitionResponse>.FailureResponse(message, code);
    }
}
