using System.Collections.Generic;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    /// <summary>Who has a debate room open right now (SignalR connections that joined the room).</summary>
    public interface IDebateRoomPresence
    {
        IReadOnlyCollection<int> OnlineUserIds(int debateSessionId);
    }
}
