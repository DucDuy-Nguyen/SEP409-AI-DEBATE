using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemService.DAL.Entities.Competition;

namespace SystemService.DAL.Repositories.Competition.Interfaces
{
    public interface ICompetitionTeamRepository
    {
        Task<CompetitionTeam?> GetByIdAsync(int teamId, CancellationToken cancellationToken = default);
        Task<CompetitionTeam?> GetWithMembersAsync(int teamId, CancellationToken cancellationToken = default);
        Task<List<CompetitionTeam>> GetListByCompetitionAsync(int competitionId, CancellationToken cancellationToken = default);
        Task<bool> IsTeamNameExistsAsync(int competitionId, string teamName, CancellationToken cancellationToken = default);
        Task<bool> IsUserInTeamAsync(int teamId, int userId, CancellationToken cancellationToken = default);
        Task<CompetitionTeamMember?> GetTeamMemberAsync(int teamId, int userId, CancellationToken cancellationToken = default);
        Task AddTeamAsync(CompetitionTeam team, CancellationToken cancellationToken = default);
        Task AddMemberAsync(CompetitionTeamMember member, CancellationToken cancellationToken = default);
        Task RemoveMemberAsync(CompetitionTeamMember member, CancellationToken cancellationToken = default);
        Task UpdateTeamAsync(CompetitionTeam team, CancellationToken cancellationToken = default);
        Task<bool> IsUserCaptainOrMemberInCompetitionAsync(int competitionId, int userId, CancellationToken cancellationToken = default);
        Task<int> GetActiveTeamCountAsync(int competitionId, CancellationToken cancellationToken = default);
        Task<int> GetTeamMemberCountAsync(int teamId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Active, non-admin users matching the keyword by name (contains), exact user code or exact user id,
        /// who could join a team of this competition: not its organizer or judges, not already in an active team.
        /// An exact id match comes first.
        /// </summary>
        Task<List<SystemService.DAL.Entities.Identity.User>> SearchInvitationCandidatesAsync(int competitionId, string keyword, int take, CancellationToken cancellationToken = default);
    }
}
