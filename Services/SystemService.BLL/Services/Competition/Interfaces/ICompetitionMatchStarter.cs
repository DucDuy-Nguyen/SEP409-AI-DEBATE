using System.Threading;
using System.Threading.Tasks;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    /// <summary>
    /// Starts a competition match by revealing its topic: once the debate is prepared and every player is ready
    /// (checked in), the room goes InProgress, the preparation time starts and round 1 opens when it ends.
    /// Implemented by DebateService; the check-in and the preparation call it (resolved lazily: DebateService depends on
    /// the tournament service).
    /// </summary>
    public interface ICompetitionMatchStarter
    {
        /// <summary>
        /// Reveals the topic when everything is ready; false (nothing changes) when it is not yet, or already revealed.
        /// <paramref name="judgeUserId"/> becomes the match's judge when it has none.
        /// </summary>
        Task<bool> TryRevealTopicAsync(int debateSessionId, int? judgeUserId = null, CancellationToken cancellationToken = default);
    }
}
