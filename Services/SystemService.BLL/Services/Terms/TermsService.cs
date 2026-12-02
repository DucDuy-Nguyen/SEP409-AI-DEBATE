using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Terms;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Identity;

namespace SystemService.BLL.Services.Terms
{
    public interface ITermsService
    {
        ApiResponse<TermsDocumentDto> Get(string? type);
        Task<ApiResponse<MyTermsStatusResponse>> GetMyStatusAsync(int userId, CancellationToken ct = default);
        Task<ApiResponse<AcceptTermsResponse>> AcceptAsync(int userId, string? type, AcceptTermsRequest request, CancellationToken ct = default);

        /// <summary>The organizer agreed to the current organizer terms.</summary>
        Task<bool> HasAcceptedOrganizerTermsAsync(int userId, CancellationToken ct = default);
        /// <summary>The participant agreed to the current participant terms for this competition.</summary>
        Task<bool> HasAcceptedParticipantTermsAsync(int userId, int competitionId, CancellationToken ct = default);
    }

    public sealed class TermsService : ITermsService
    {
        private readonly SystemDbContext _db;

        public TermsService(SystemDbContext db) => _db = db;

        public ApiResponse<TermsDocumentDto> Get(string? type)
        {
            var t = TermsCatalog.Normalize(type);
            if (t == null) return ApiResponse<TermsDocumentDto>.FailureResponse("Loại quy định không hợp lệ (participant hoặc organizer).");
            var d = TermsCatalog.Get(t);
            return ApiResponse<TermsDocumentDto>.SuccessResponse(new TermsDocumentDto
            {
                Type = d.Type, Version = d.Version, EffectiveDate = d.EffectiveDate, Title = d.Title, Content = d.Content,
            });
        }

        public async Task<ApiResponse<MyTermsStatusResponse>> GetMyStatusAsync(int userId, CancellationToken ct = default)
            => ApiResponse<MyTermsStatusResponse>.SuccessResponse(new MyTermsStatusResponse
            {
                Participant = await StatusAsync(userId, TermsCatalog.Participant, ct),
                Organizer = await StatusAsync(userId, TermsCatalog.Organizer, ct),
            });

        public async Task<ApiResponse<AcceptTermsResponse>> AcceptAsync(int userId, string? type, AcceptTermsRequest request, CancellationToken ct = default)
        {
            request ??= new AcceptTermsRequest();
            var t = TermsCatalog.Normalize(type);
            if (t == null) return Fail("Loại quy định không hợp lệ (participant hoặc organizer).");
            var current = TermsCatalog.CurrentVersion(t);
            if (request?.Version?.Trim() != current)
                return Fail("Quy định đã được cập nhật. Hãy tải lại và đọc bản mới trước khi đồng ý.", "TERMS_VERSION_OUTDATED");

            int? competitionId = null;
            if (t == TermsCatalog.Participant)
            {
                if (request.CompetitionId is not int cid) return Fail("Hãy cho biết bạn đồng ý quy định cho giải nào.");
                if (!await _db.Competitions.AnyAsync(c => c.CompetitionId == cid, ct)) return Fail("Không tìm thấy giải đấu.");
                competitionId = cid;
            }

            var existing = await _db.TermsAcceptances.AsNoTracking()
                .Where(a => a.UserId == userId && a.TermsType == t && a.Version == current && a.CompetitionId == competitionId)
                .OrderBy(a => a.AcceptedAt).FirstOrDefaultAsync(ct);
            if (existing == null)
            {
                existing = new TermsAcceptance { UserId = userId, TermsType = t, Version = current, CompetitionId = competitionId, AcceptedAt = DateTime.UtcNow };
                _db.TermsAcceptances.Add(existing);
                await _db.SaveChangesAsync(ct);
            }

            return ApiResponse<AcceptTermsResponse>.SuccessResponse(new AcceptTermsResponse
            {
                Type = t, Version = current, CompetitionId = competitionId, AcceptedAt = existing.AcceptedAt,
            }, "Đã ghi nhận bạn đồng ý quy định.");
        }

        public Task<bool> HasAcceptedOrganizerTermsAsync(int userId, CancellationToken ct = default)
        {
            var current = TermsCatalog.CurrentVersion(TermsCatalog.Organizer);
            return _db.TermsAcceptances.AnyAsync(a => a.UserId == userId && a.TermsType == TermsCatalog.Organizer && a.Version == current, ct);
        }

        public Task<bool> HasAcceptedParticipantTermsAsync(int userId, int competitionId, CancellationToken ct = default)
        {
            var current = TermsCatalog.CurrentVersion(TermsCatalog.Participant);
            return _db.TermsAcceptances.AnyAsync(a => a.UserId == userId && a.TermsType == TermsCatalog.Participant
                && a.Version == current && a.CompetitionId == competitionId, ct);
        }

        private async Task<TermsAcceptanceStatus> StatusAsync(int userId, string type, CancellationToken ct)
        {
            var current = TermsCatalog.CurrentVersion(type);
            var last = await _db.TermsAcceptances.AsNoTracking()
                .Where(a => a.UserId == userId && a.TermsType == type)
                .OrderByDescending(a => a.AcceptedAt).FirstOrDefaultAsync(ct);
            return new TermsAcceptanceStatus
            {
                Type = type,
                CurrentVersion = current,
                AcceptedVersion = last?.Version,
                AcceptedAt = last?.AcceptedAt,
                NeedsAcceptance = last?.Version != current,
            };
        }

        private static ApiResponse<AcceptTermsResponse> Fail(string message, string? code = null)
            => code == null ? ApiResponse<AcceptTermsResponse>.FailureResponse(message) : ApiResponse<AcceptTermsResponse>.FailureWithCode(message, code);
    }
}
