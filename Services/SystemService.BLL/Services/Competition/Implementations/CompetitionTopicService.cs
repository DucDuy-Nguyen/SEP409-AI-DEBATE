using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Topics;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.BLL.Services.Competition.Implementations
{
    public sealed class CompetitionTopicService : ICompetitionTopicService
    {
        public const int MaxTopics = 50;
        public const string PolicyText =
            "Tôi xác nhận đề thi do ban tổ chức soạn và tự chịu trách nhiệm về nội dung: không vi phạm pháp luật, " +
            "không xúc phạm, phân biệt đối xử hay chứa thông tin sai sự thật. Quản trị viên có thể khóa đề vi phạm.";

        private const int MaxTitle = 300;
        private const int MaxGuide = 1000;
        private const int MaxDescription = 4000;
        private const int MaxReason = 500;
        private static readonly string[] Difficulties = { "Easy", "Medium", "Hard" };
        private static readonly string[] ClosedStatuses = { "Completed", "Cancelled" };

        private readonly SystemDbContext _db;
        private readonly INotificationService? _notifications;

        public CompetitionTopicService(SystemDbContext db, INotificationService? notifications = null)
        {
            _db = db;
            _notifications = notifications;
        }

        public async Task<ApiResponse<CompetitionTopicListResponse>> ListAsync(int userId, bool isAdmin, int competitionId, CancellationToken ct = default)
        {
            var c = await _db.Competitions.AsNoTracking().FirstOrDefaultAsync(x => x.CompetitionId == competitionId, ct);
            if (c == null) return NotFound<CompetitionTopicListResponse>("Không tìm thấy giải đấu.");
            // The topics stay secret until a match starts on one: owner, judges and admins only
            if (!isAdmin && c.CreatedBy != userId
                && !await _db.CompetitionJudges.AnyAsync(j => j.CompetitionId == competitionId && j.UserId == userId, ct))
                return Forbidden<CompetitionTopicListResponse>("Chỉ ban tổ chức, giám khảo và quản trị viên được xem bộ đề.");

            var topics = await TopicsQuery(competitionId).ToListAsync(ct);
            var reason = ManageBlockedReason(c);
            return ApiResponse<CompetitionTopicListResponse>.SuccessResponse(new CompetitionTopicListResponse
            {
                CompetitionId = competitionId,
                CanManage = c.CreatedBy == userId && reason == null,
                ManageBlockedReason = c.CreatedBy == userId ? reason : "Chỉ ban tổ chức của giải được soạn đề.",
                MaxTopics = MaxTopics,
                PolicyText = PolicyText,
                Topics = topics,
            });
        }

        public async Task<ApiResponse<CompetitionTopicDto>> CreateAsync(int userId, int competitionId, SaveCompetitionTopicRequest request, CancellationToken ct = default)
        {
            var c = await _db.Competitions.FirstOrDefaultAsync(x => x.CompetitionId == competitionId, ct);
            if (c == null) return NotFound<CompetitionTopicDto>("Không tìm thấy giải đấu.");
            if (c.CreatedBy != userId) return Forbidden<CompetitionTopicDto>("Chỉ ban tổ chức của giải được soạn đề.");
            if (ManageBlockedReason(c) is string blocked) return Conflict<CompetitionTopicDto>(blocked);

            var (fields, error) = Validate(request);
            if (error != null) return Bad<CompetitionTopicDto>(error);
            if (await _db.Topics.CountAsync(t => t.CompetitionId == competitionId, ct) >= MaxTopics)
                return Conflict<CompetitionTopicDto>($"Mỗi giải tối đa {MaxTopics} đề.");
            if (await _db.Topics.AnyAsync(t => t.CompetitionId == competitionId && t.Title.ToLower() == fields!.Title.ToLower(), ct))
                return Conflict<CompetitionTopicDto>("Giải đã có đề trùng tên này.");

            var now = DateTime.UtcNow;
            var topic = new Topic
            {
                CompetitionId = competitionId,
                CreatedBy = userId,
                IsActive = true,
                CreatedAt = now,
            };
            Apply(topic, fields!, userId, now);
            _db.Topics.Add(topic);
            await _db.SaveChangesAsync(ct);
            return ApiResponse<CompetitionTopicDto>.SuccessResponse(Map(topic, 0), "Đã thêm đề.");
        }

        public async Task<ApiResponse<CompetitionTopicDto>> UpdateAsync(int userId, int competitionId, int topicId, SaveCompetitionTopicRequest request, CancellationToken ct = default)
        {
            var (topic, c, used, failure) = await LoadForOrganizerAsync<CompetitionTopicDto>(userId, competitionId, topicId, ct);
            if (failure != null) return failure;
            if (used > 0) return Conflict<CompetitionTopicDto>("Đề đã được dùng cho trận đấu nên không sửa được.");
            if (topic!.IsBlockedByAdmin) return Conflict<CompetitionTopicDto>("Đề đã bị quản trị viên khóa nên không sửa được.");

            var (fields, error) = Validate(request);
            if (error != null) return Bad<CompetitionTopicDto>(error);
            if (await _db.Topics.AnyAsync(t => t.CompetitionId == competitionId && t.TopicId != topicId && t.Title.ToLower() == fields!.Title.ToLower(), ct))
                return Conflict<CompetitionTopicDto>("Giải đã có đề trùng tên này.");

            Apply(topic, fields!, userId, DateTime.UtcNow);
            topic.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return ApiResponse<CompetitionTopicDto>.SuccessResponse(Map(topic, 0), "Đã lưu đề.");
        }

        public async Task<ApiResponse<object>> DeleteAsync(int userId, int competitionId, int topicId, CancellationToken ct = default)
        {
            var (topic, _, used, failure) = await LoadForOrganizerAsync<object>(userId, competitionId, topicId, ct);
            if (failure != null) return failure;
            if (used > 0) return Conflict<object>("Đề đã được dùng cho trận đấu nên không xóa được.");

            _db.Topics.Remove(topic!);
            await _db.SaveChangesAsync(ct);
            return ApiResponse<object>.SuccessResponse(new { topicId }, "Đã xóa đề.");
        }

        public async Task<ApiResponse<CompetitionTopicDto>> BlockAsync(int adminId, int competitionId, int topicId, string? reason, CancellationToken ct = default)
        {
            reason = reason?.Trim();
            if (string.IsNullOrEmpty(reason)) return Bad<CompetitionTopicDto>("Hãy nhập lý do khóa đề để ban tổ chức biết.");
            if (reason.Length > MaxReason) return Bad<CompetitionTopicDto>($"Lý do tối đa {MaxReason} ký tự.");

            var topic = await _db.Topics.Include(t => t.Competition)
                .FirstOrDefaultAsync(t => t.TopicId == topicId && t.CompetitionId == competitionId, ct);
            if (topic == null) return NotFound<CompetitionTopicDto>("Không tìm thấy đề.");
            if (topic.IsBlockedByAdmin) return Conflict<CompetitionTopicDto>("Đề đã bị khóa.");

            topic.IsBlockedByAdmin = true;
            topic.AdminBlockReason = reason;
            topic.AdminBlockedAt = DateTime.UtcNow;
            topic.AdminBlockedBy = adminId;
            topic.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            if (_notifications != null && topic.Competition != null)
                await _notifications.NotifyAsync(topic.Competition.CreatedBy,
                    Notices.CompetitionTopicBlocked(competitionId, topic.Competition.Title, topic.Title, reason), ct);
            return ApiResponse<CompetitionTopicDto>.SuccessResponse(Map(topic, await UsedAsync(topicId, ct)), "Đã khóa đề.");
        }

        public async Task<ApiResponse<CompetitionTopicDto>> UnblockAsync(int adminId, int competitionId, int topicId, CancellationToken ct = default)
        {
            var topic = await _db.Topics.FirstOrDefaultAsync(t => t.TopicId == topicId && t.CompetitionId == competitionId, ct);
            if (topic == null) return NotFound<CompetitionTopicDto>("Không tìm thấy đề.");
            if (!topic.IsBlockedByAdmin) return Conflict<CompetitionTopicDto>("Đề không bị khóa.");

            topic.IsBlockedByAdmin = false;
            topic.AdminBlockReason = null;
            topic.AdminBlockedAt = null;
            topic.AdminBlockedBy = null;
            topic.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            return ApiResponse<CompetitionTopicDto>.SuccessResponse(Map(topic, await UsedAsync(topicId, ct)), "Đã mở khóa đề.");
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Topics are written after the admins approved the competition, and not once it is over or blocked.</summary>
        private static string? ManageBlockedReason(CompetitionEntity c)
        {
            if (ClosedStatuses.Contains(c.Status)) return "Giải đã kết thúc hoặc đã hủy.";
            if (c.IsBlocked) return CompetitionStaff.BlockedMessage;
            if (c.ApprovalStatus != CompetitionApprovalStatuses.Approved) return "Giải cần được quản trị viên duyệt trước khi soạn đề.";
            return null;
        }

        private async Task<(Topic? Topic, CompetitionEntity? Competition, int Used, ApiResponse<T>? Failure)> LoadForOrganizerAsync<T>(
            int userId, int competitionId, int topicId, CancellationToken ct)
        {
            var topic = await _db.Topics.Include(t => t.Competition)
                .FirstOrDefaultAsync(t => t.TopicId == topicId && t.CompetitionId == competitionId, ct);
            if (topic?.Competition == null) return (null, null, 0, NotFound<T>("Không tìm thấy đề."));
            if (topic.Competition.CreatedBy != userId) return (null, null, 0, Forbidden<T>("Chỉ ban tổ chức của giải được soạn đề."));
            if (ManageBlockedReason(topic.Competition) is string blocked) return (null, null, 0, Conflict<T>(blocked));
            return (topic, topic.Competition, await UsedAsync(topicId, ct), null);
        }

        private Task<int> UsedAsync(int topicId, CancellationToken ct) => _db.DebateSessions.CountAsync(s => s.TopicId == topicId, ct);

        private IQueryable<CompetitionTopicDto> TopicsQuery(int competitionId)
            => _db.Topics.AsNoTracking()
                .Where(t => t.CompetitionId == competitionId)
                .OrderBy(t => t.RoundNumber == null).ThenBy(t => t.RoundNumber).ThenBy(t => t.CreatedAt)
                .Select(t => new CompetitionTopicDto
                {
                    TopicId = t.TopicId,
                    Title = t.Title,
                    Description = t.Description,
                    ProGuide = t.ProGuide,
                    ConGuide = t.ConGuide,
                    Difficulty = t.Difficulty,
                    Category = t.Category,
                    RoundNumber = t.RoundNumber,
                    UsedInMatches = t.DebateSessions.Count,
                    IsLocked = t.DebateSessions.Any(),
                    IsBlockedByAdmin = t.IsBlockedByAdmin,
                    AdminBlockReason = t.AdminBlockReason,
                    IsUsable = !t.IsBlockedByAdmin && t.IsActive,
                    CreatedAt = t.CreatedAt,
                    UpdatedAt = t.UpdatedAt,
                    PolicyAcceptedAt = t.PolicyAcceptedAt,
                });

        private sealed record Fields(string Title, string? Description, string? ProGuide, string? ConGuide, string Difficulty, string? Category, int? RoundNumber);

        private static (Fields? Fields, string? Error) Validate(SaveCompetitionTopicRequest? r)
        {
            if (r == null) return (null, "Thiếu nội dung đề.");
            if (!r.AcceptPolicy) return (null, "Hãy xác nhận bạn chịu trách nhiệm về nội dung đề (policy).");
            var title = r.Title?.Trim();
            if (string.IsNullOrEmpty(title)) return (null, "Tên đề không được để trống.");
            if (title.Length > MaxTitle) return (null, $"Tên đề tối đa {MaxTitle} ký tự.");
            var description = Clean(r.Description);
            if (description?.Length > MaxDescription) return (null, $"Mô tả tối đa {MaxDescription} ký tự.");
            var pro = Clean(r.ProGuide);
            var con = Clean(r.ConGuide);
            if (pro?.Length > MaxGuide || con?.Length > MaxGuide) return (null, $"Hướng dẫn mỗi phe tối đa {MaxGuide} ký tự.");
            var difficulty = string.IsNullOrWhiteSpace(r.Difficulty) ? "Medium"
                : Difficulties.FirstOrDefault(d => d.Equals(r.Difficulty.Trim(), StringComparison.OrdinalIgnoreCase));
            if (difficulty == null) return (null, "Độ khó phải là Easy, Medium hoặc Hard.");
            string? category = null;
            if (!string.IsNullOrWhiteSpace(r.Category))
            {
                category = TopicCategories.Normalize(r.Category);
                if (category == null) return (null, TopicCategories.InvalidMessage);
            }
            if (r.RoundNumber is < 1 or > 20) return (null, "Vòng phải từ 1 đến 20.");
            return (new Fields(title, description, pro, con, difficulty, category, r.RoundNumber), null);
        }

        private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

        private static void Apply(Topic t, Fields f, int userId, DateTime now)
        {
            t.Title = f.Title;
            t.Description = f.Description;
            t.ProGuide = f.ProGuide;
            t.ConGuide = f.ConGuide;
            t.Difficulty = f.Difficulty;
            t.Category = f.Category;
            t.RoundNumber = f.RoundNumber;
            t.PolicyAcceptedAt = now;
            t.PolicyAcceptedBy = userId;
        }

        private static CompetitionTopicDto Map(Topic t, int used) => new()
        {
            TopicId = t.TopicId,
            Title = t.Title,
            Description = t.Description,
            ProGuide = t.ProGuide,
            ConGuide = t.ConGuide,
            Difficulty = t.Difficulty,
            Category = t.Category,
            RoundNumber = t.RoundNumber,
            UsedInMatches = used,
            IsLocked = used > 0,
            IsBlockedByAdmin = t.IsBlockedByAdmin,
            AdminBlockReason = t.AdminBlockReason,
            IsUsable = !t.IsBlockedByAdmin && t.IsActive,
            CreatedAt = t.CreatedAt,
            UpdatedAt = t.UpdatedAt,
            PolicyAcceptedAt = t.PolicyAcceptedAt,
        };

        private static ApiResponse<T> NotFound<T>(string m) => ApiResponse<T>.FailureResponse(m, CompetitionErrorCodes.NotFound);
        private static ApiResponse<T> Forbidden<T>(string m) => ApiResponse<T>.FailureResponse(m, CompetitionErrorCodes.Forbidden);
        private static ApiResponse<T> Conflict<T>(string m) => ApiResponse<T>.FailureResponse(m, CompetitionErrorCodes.Conflict);
        private static ApiResponse<T> Bad<T>(string m) => ApiResponse<T>.FailureResponse(m, CompetitionErrorCodes.BadRequest);
    }
}
