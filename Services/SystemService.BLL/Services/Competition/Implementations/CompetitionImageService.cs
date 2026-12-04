using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.DAL.Context;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.BLL.Services.Competition.Implementations
{
    public sealed class CompetitionImageService : ICompetitionImageService
    {
        private readonly SystemDbContext _db;
        private readonly IMediaStorage _storage;

        public CompetitionImageService(SystemDbContext db, IMediaStorage storage)
        {
            _db = db;
            _storage = storage;
        }

        public async Task<ApiResponse<CompetitionImageResponse>> UploadAsync(int userId, int competitionId,
            string? contentType, long length, Stream content, CancellationToken ct = default)
        {
            var mime = (contentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
            if (!CompetitionImages.AllowedTypes.TryGetValue(mime, out var extension))
                return Bad("Chỉ nhận ảnh PNG, JPG hoặc WebP.");
            if (length <= 0 || length > CompetitionImages.MaxBytes)
                return Bad($"Ảnh phải lớn hơn 0 và không quá {CompetitionImages.MaxBytes / (1024 * 1024)} MB.");

            var competition = await _db.Competitions.FirstOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return NotFound();
            if (competition.CreatedBy != userId) return Forbidden();
            if (competition.IsBlocked)
                return Conflict("Giải đấu đang bị quản trị viên khóa nên không thể đổi ảnh.");

            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, ct);
            if (buffer.Length != length)
                return Bad("Dung lượng ảnh không khớp với dữ liệu gửi lên.");
            if (!CompetitionImages.HasSignatureOf(mime, buffer.GetBuffer().AsSpan(0, (int)Math.Min(buffer.Length, 12))))
                return Bad("Nội dung file không đúng định dạng ảnh đã khai báo.");
            buffer.Position = 0;

            var key = $"competitions/{competitionId}/image/{Guid.NewGuid():N}{extension}";
            await _storage.SaveAsync(key, buffer, ct);

            var previousKey = competition.ImageKey;
            competition.ImageKey = key;
            competition.ImageContentType = mime;
            competition.ImageUpdatedAt = DateTime.UtcNow;
            competition.UpdatedAt = competition.ImageUpdatedAt;
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch
            {
                await _storage.DeleteAsync(key, CancellationToken.None); // no orphan file
                throw;
            }
            if (!string.IsNullOrEmpty(previousKey))
                await _storage.DeleteAsync(previousKey, CancellationToken.None);

            return ApiResponse<CompetitionImageResponse>.SuccessResponse(Map(competition), "Đã cập nhật ảnh giải đấu.");
        }

        public async Task<ApiResponse<CompetitionImageResponse>> DeleteAsync(int userId, bool isAdmin, int competitionId, CancellationToken ct = default)
        {
            var competition = await _db.Competitions.FirstOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return NotFound();
            if (competition.CreatedBy != userId && !isAdmin) return Forbidden();
            if (competition.IsBlocked && !isAdmin)
                return Conflict("Giải đấu đang bị quản trị viên khóa nên không thể đổi ảnh.");
            if (string.IsNullOrEmpty(competition.ImageKey))
                return ApiResponse<CompetitionImageResponse>.SuccessResponse(Map(competition), "Giải đấu chưa có ảnh.");

            var previousKey = competition.ImageKey;
            competition.ImageKey = null;
            competition.ImageContentType = null;
            competition.ImageUpdatedAt = DateTime.UtcNow;
            competition.UpdatedAt = competition.ImageUpdatedAt;
            await _db.SaveChangesAsync(ct);
            await _storage.DeleteAsync(previousKey, CancellationToken.None);

            return ApiResponse<CompetitionImageResponse>.SuccessResponse(Map(competition), "Đã xóa ảnh giải đấu.");
        }

        public async Task<ApiResponse<CompetitionImageContent>> OpenAsync(int competitionId, CancellationToken ct = default)
        {
            var competition = await _db.Competitions.AsNoTracking()
                .Where(c => c.CompetitionId == competitionId)
                .Select(c => new { c.ImageKey, c.ImageContentType, c.IsBlocked })
                .FirstOrDefaultAsync(ct);
            // Blocked by an admin: hide the image (it may be why it was blocked)
            if (competition == null || competition.IsBlocked || string.IsNullOrEmpty(competition.ImageKey))
                return ApiResponse<CompetitionImageContent>.FailureResponse("Giải đấu chưa có ảnh.", CompetitionErrorCodes.NotFound);

            var stream = await _storage.OpenReadAsync(competition.ImageKey, ct);
            if (stream == null)
                return ApiResponse<CompetitionImageContent>.FailureResponse("Giải đấu chưa có ảnh.", CompetitionErrorCodes.NotFound);
            return ApiResponse<CompetitionImageContent>.SuccessResponse(new CompetitionImageContent
            {
                Stream = stream,
                ContentType = competition.ImageContentType ?? "application/octet-stream",
            });
        }

        private static CompetitionImageResponse Map(CompetitionEntity c) => new()
        {
            CompetitionId = c.CompetitionId,
            ImageUrl = CompetitionImages.UrlOf(c.CompetitionId, c.ImageKey, c.ImageUpdatedAt),
            ImageUpdatedAt = c.ImageUpdatedAt,
        };

        private static ApiResponse<CompetitionImageResponse> NotFound()
            => ApiResponse<CompetitionImageResponse>.FailureResponse("Không tìm thấy giải đấu.", CompetitionErrorCodes.NotFound);
        private static ApiResponse<CompetitionImageResponse> Forbidden()
            => ApiResponse<CompetitionImageResponse>.FailureResponse("Chỉ ban tổ chức của giải mới được đổi ảnh.", CompetitionErrorCodes.Forbidden);
        private static ApiResponse<CompetitionImageResponse> Conflict(string message)
            => ApiResponse<CompetitionImageResponse>.FailureResponse(message, CompetitionErrorCodes.Conflict);
        private static ApiResponse<CompetitionImageResponse> Bad(string message)
            => ApiResponse<CompetitionImageResponse>.FailureResponse(message, CompetitionErrorCodes.BadRequest);
    }
}
