using System.Threading;
using System.Threading.Tasks;

namespace SystemService.DAL.Repositories.Competition.Interfaces
{
    public interface IDebateFormatRepository
    {
        Task<bool> ExistsAsync(int formatId, CancellationToken cancellationToken = default);

        /// <summary>
        /// The debate format a competition of this type plays: "2 vs 2" for TEAM, "1 vs 1" otherwise.
        /// Created on first use, because its id differs from one database to another.
        /// </summary>
        Task<int> GetOrCreateForCompetitionTypeAsync(string competitionType, CancellationToken cancellationToken = default);
    }
}
