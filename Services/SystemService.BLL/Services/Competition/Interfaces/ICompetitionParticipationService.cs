using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Participation;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    public interface ICompetitionParticipationService
    {
        Task<ApiResponse<List<MyCompetitionDto>>> GetMyCompetitionsAsync(int userId, MyCompetitionsQuery? query, CancellationToken ct = default);
    }
}
