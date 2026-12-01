using System.Collections.Generic;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.Hubs;

namespace SystemService.Services
{
    /// <summary>Reads the room connections DebateHub keeps (one server instance).</summary>
    public sealed class DebateRoomPresence : IDebateRoomPresence
    {
        public IReadOnlyCollection<int> OnlineUserIds(int debateSessionId) => DebateHub.OnlineUserIds(debateSessionId);
    }
}
