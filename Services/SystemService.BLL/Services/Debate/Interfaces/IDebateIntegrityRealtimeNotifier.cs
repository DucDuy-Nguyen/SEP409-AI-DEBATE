using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.DTOs.Debate;

namespace SystemService.BLL.Services.Debate.Interfaces
{
    public interface IDebateIntegrityRealtimeNotifier
    {
        /// <summary>
        /// Sends "IntegrityEventRecorded" ONLY to authorized competition judges/organizers (never broadcast globally).
        /// </summary>
        Task NotifyJudgesAsync(
            IEnumerable<int> targetUserIds,
            DebateIntegrityEventResponse integrityEvent,
            CancellationToken cancellationToken = default);
    }
}
