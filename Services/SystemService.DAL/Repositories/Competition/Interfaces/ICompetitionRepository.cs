using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemService.DAL.Entities.Competition;

namespace SystemService.DAL.Repositories.Competition.Interfaces
{
    public interface ICompetitionRepository
    {
        Task<Entities.Competition.Competition?> GetByIdAsync(int id, CancellationToken cancellationToken = default);
        Task<Entities.Competition.Competition?> GetDetailByIdAsync(int id, CancellationToken cancellationToken = default);
        Task<List<Entities.Competition.Competition>> GetListAsync(string? status, string? type, bool? isPublic, string? keyword, CancellationToken cancellationToken = default);
        Task AddAsync(Entities.Competition.Competition competition, CancellationToken cancellationToken = default);
        Task CreateWithJudgeAsync(Entities.Competition.Competition competition, CompetitionJudge judge, CancellationToken cancellationToken = default);
        Task UpdateAsync(Entities.Competition.Competition competition, CancellationToken cancellationToken = default);
        Task<bool> ExistsAsync(int id, CancellationToken cancellationToken = default);
        /// <summary>Approved players, members of active teams and panel judges (who to tell when it starts).</summary>
        Task<List<int>> GetMemberUserIdsAsync(int competitionId, CancellationToken cancellationToken = default);
        /// <summary>Creator or panel judge: such a user cannot take part in the competition.</summary>
        Task<bool> IsStaffAsync(int competitionId, int userId, CancellationToken cancellationToken = default);
        Task<List<CompetitionRound>> GetRoundsWithMatchesAsync(int competitionId, CancellationToken cancellationToken = default);
        Task<bool> StartWithReadyMatchesAsync(int competitionId, CancellationToken cancellationToken = default, DateTime? startedAt = null);
    }
}
