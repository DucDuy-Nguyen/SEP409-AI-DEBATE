using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Topics;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    /// <summary>
    /// A competition's own topics (motions). The organizer writes them once the competition is approved and confirms the
    /// content policy each time; judges and admins read them; players see a topic only when a match starts on it.
    /// </summary>
    public interface ICompetitionTopicService
    {
        Task<ApiResponse<CompetitionTopicListResponse>> ListAsync(int userId, bool isAdmin, int competitionId, CancellationToken ct = default);
        Task<ApiResponse<CompetitionTopicDto>> CreateAsync(int userId, int competitionId, SaveCompetitionTopicRequest request, CancellationToken ct = default);
        Task<ApiResponse<CompetitionTopicDto>> UpdateAsync(int userId, int competitionId, int topicId, SaveCompetitionTopicRequest request, CancellationToken ct = default);
        Task<ApiResponse<object>> DeleteAsync(int userId, int competitionId, int topicId, CancellationToken ct = default);

        // Admin
        Task<ApiResponse<CompetitionTopicDto>> BlockAsync(int adminId, int competitionId, int topicId, string? reason, CancellationToken ct = default);
        Task<ApiResponse<CompetitionTopicDto>> UnblockAsync(int adminId, int competitionId, int topicId, CancellationToken ct = default);
    }
}
