using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.BLL.Services.Competition.Implementations
{
    public sealed class CompetitionCriteriaWeightService : ICompetitionCriteriaWeightService
    {
        private readonly SystemDbContext _db;

        public CompetitionCriteriaWeightService(SystemDbContext db) => _db = db;

        public async Task<ApiResponse<CompetitionCriteriaWeightsResponse>> GetAsync(int competitionId, int? actorId,
            bool isAdmin, CancellationToken ct = default)
        {
            var competition = await _db.Competitions.AsNoTracking().FirstOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            bool isOwner = competition != null && actorId == competition.CreatedBy;
            if (competition == null
                || (competition.Status == "Draft" && !isOwner && !isAdmin)
                || (competition.IsBlocked && !isOwner && !isAdmin))
                return NotFound();
            return ApiResponse<CompetitionCriteriaWeightsResponse>.SuccessResponse(await BuildAsync(competition, isOwner, ct));
        }

        public async Task<ApiResponse<CompetitionCriteriaWeightsResponse>> UpdateAsync(int actorId, int competitionId,
            UpdateCompetitionCriteriaWeightsRequest request, CancellationToken ct = default)
        {
            var (competition, failure) = await EditableAsync(actorId, competitionId, ct);
            if (failure != null) return failure;

            var active = await _db.DebateCriteria.AsNoTracking().Where(c => c.IsActive).Select(c => c.CriteriaId).ToListAsync(ct);
            var items = request?.Criteria ?? new List<CriterionWeightInput>();
            if (items.Any(i => i == null))
                return Bad("Danh sách tiêu chí không hợp lệ.");
            if (items.Count != active.Count
                || items.Select(i => i.CriteriaId).Distinct().Count() != items.Count
                || items.Any(i => !active.Contains(i.CriteriaId)))
                return Bad("Phải đặt tỉ lệ cho đủ mọi tiêu chí chấm đang dùng, mỗi tiêu chí một lần.");
            if (items.Any(i => i.WeightPercent < 0 || i.WeightPercent > 100 || i.WeightPercent != decimal.Round(i.WeightPercent, 2)))
                return Bad("Tỉ lệ mỗi tiêu chí phải từ 0 đến 100%, tối đa 2 chữ số thập phân.");
            if (items.Sum(i => i.WeightPercent) != 100m)
                return Bad($"Tổng tỉ lệ các tiêu chí phải bằng 100% (hiện là {items.Sum(i => i.WeightPercent)}%).");

            var now = DateTime.UtcNow;
            var existing = await _db.CompetitionCriteriaWeights.Where(w => w.CompetitionId == competitionId).ToListAsync(ct);
            _db.CompetitionCriteriaWeights.RemoveRange(existing.Where(w => items.All(i => i.CriteriaId != w.CriteriaId)));
            foreach (var item in items)
            {
                var row = existing.FirstOrDefault(w => w.CriteriaId == item.CriteriaId);
                if (row == null)
                    _db.CompetitionCriteriaWeights.Add(new CompetitionCriteriaWeight
                    {
                        CompetitionId = competitionId, CriteriaId = item.CriteriaId, WeightPercent = item.WeightPercent, UpdatedAt = now
                    });
                else
                {
                    row.WeightPercent = item.WeightPercent;
                    row.UpdatedAt = now;
                }
            }
            competition!.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
            return ApiResponse<CompetitionCriteriaWeightsResponse>.SuccessResponse(
                await BuildAsync(competition, true, ct), "Đã cập nhật tỉ lệ tiêu chí chấm điểm.");
        }

        public async Task<ApiResponse<CompetitionCriteriaWeightsResponse>> ResetAsync(int actorId, int competitionId, CancellationToken ct = default)
        {
            var (competition, failure) = await EditableAsync(actorId, competitionId, ct);
            if (failure != null) return failure;
            var rows = await _db.CompetitionCriteriaWeights.Where(w => w.CompetitionId == competitionId).ToListAsync(ct);
            if (rows.Count > 0)
            {
                _db.CompetitionCriteriaWeights.RemoveRange(rows);
                competition!.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
            return ApiResponse<CompetitionCriteriaWeightsResponse>.SuccessResponse(
                await BuildAsync(competition!, true, ct), "Đã trả tỉ lệ tiêu chí về mặc định của hệ thống.");
        }

        private async Task<(CompetitionEntity? competition, ApiResponse<CompetitionCriteriaWeightsResponse>? failure)> EditableAsync(
            int actorId, int competitionId, CancellationToken ct)
        {
            var competition = await _db.Competitions.FirstOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
            if (competition == null) return (null, NotFound());
            if (competition.CreatedBy != actorId)
                return (null, ApiResponse<CompetitionCriteriaWeightsResponse>.FailureResponse(
                    "Chỉ ban tổ chức của giải mới được đổi tỉ lệ tiêu chí chấm điểm.", CompetitionErrorCodes.Forbidden));
            if (competition.IsBlocked)
                return (null, Conflict("Giải đấu đang bị quản trị viên khóa nên không thể đổi tỉ lệ tiêu chí."));
            if (CompetitionScoringWeights.LockedStatuses.Contains(competition.Status))
                return (null, Conflict("Giải đấu đã bắt đầu hoặc đã kết thúc nên không thể đổi tỉ lệ tiêu chí chấm điểm."));
            return (competition, null);
        }

        private async Task<CompetitionCriteriaWeightsResponse> BuildAsync(CompetitionEntity competition, bool isOwner, CancellationToken ct)
        {
            var criteria = await _db.DebateCriteria.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.CriteriaId).ToListAsync(ct);
            var custom = await _db.CompetitionCriteriaWeights.AsNoTracking()
                .Where(w => w.CompetitionId == competition.CompetitionId)
                .ToDictionaryAsync(w => w.CriteriaId, w => w.WeightPercent, ct);
            var percents = custom.Count > 0
                ? criteria.ToDictionary(c => c.CriteriaId, c => custom.GetValueOrDefault(c.CriteriaId))
                : DefaultPercents(criteria);
            return new CompetitionCriteriaWeightsResponse
            {
                CompetitionId = competition.CompetitionId,
                IsCustom = custom.Count > 0,
                CanEdit = isOwner && !competition.IsBlocked && !CompetitionScoringWeights.LockedStatuses.Contains(competition.Status),
                Criteria = criteria.Select(c => new CompetitionCriterionWeightDto
                {
                    CriteriaId = c.CriteriaId,
                    CriterionCode = c.CriterionCode,
                    CriteriaName = c.CriteriaName,
                    Description = c.Description,
                    MaxScore = c.MaxScore,
                    WeightPercent = percents[c.CriteriaId],
                }).ToList(),
            };
        }

        /// <summary>The system weights as percents (2 decimals), the rounding remainder on the first largest so they add up to 100.</summary>
        private static Dictionary<int, decimal> DefaultPercents(IReadOnlyList<DebateCriteria> criteria)
        {
            decimal total = criteria.Sum(c => c.Weight);
            if (criteria.Count == 0 || total <= 0)
                return criteria.ToDictionary(c => c.CriteriaId, _ => 0m);
            var percents = criteria.ToDictionary(c => c.CriteriaId, c => decimal.Round(c.Weight / total * 100m, 2));
            var largest = criteria.OrderByDescending(c => c.Weight).ThenBy(c => c.CriteriaId).First().CriteriaId;
            percents[largest] += 100m - percents.Values.Sum();
            return percents;
        }

        private static ApiResponse<CompetitionCriteriaWeightsResponse> NotFound()
            => ApiResponse<CompetitionCriteriaWeightsResponse>.FailureResponse("Không tìm thấy giải đấu.", CompetitionErrorCodes.NotFound);
        private static ApiResponse<CompetitionCriteriaWeightsResponse> Conflict(string message)
            => ApiResponse<CompetitionCriteriaWeightsResponse>.FailureResponse(message, CompetitionErrorCodes.Conflict);
        private static ApiResponse<CompetitionCriteriaWeightsResponse> Bad(string message)
            => ApiResponse<CompetitionCriteriaWeightsResponse>.FailureResponse(message, CompetitionErrorCodes.BadRequest);
    }
}
