using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Management;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    /// <summary>How much each scoring criterion counts in a competition's matches, in percent, set by its organizer.</summary>
    public interface ICompetitionCriteriaWeightService
    {
        /// <summary>Anyone who may see the competition: a draft or a blocked competition only its organizer (and an admin).</summary>
        Task<ApiResponse<CompetitionCriteriaWeightsResponse>> GetAsync(int competitionId, int? actorId, bool isAdmin, CancellationToken ct = default);

        /// <summary>The organizer only, before the competition starts. Every active criterion once, 0–100, adding up to 100.</summary>
        Task<ApiResponse<CompetitionCriteriaWeightsResponse>> UpdateAsync(int actorId, int competitionId,
            UpdateCompetitionCriteriaWeightsRequest request, CancellationToken ct = default);

        /// <summary>Back to the system defaults; same rules as UpdateAsync.</summary>
        Task<ApiResponse<CompetitionCriteriaWeightsResponse>> ResetAsync(int actorId, int competitionId, CancellationToken ct = default);
    }
}
