using System.Collections.Generic;
using System.Linq;

namespace SystemService.BLL.Common.Debate
{
    /// <summary>
    /// Room video (WebRTC through DebateHub.RoomVideoSignal): every debater publishes their camera; the other debaters,
    /// the organizer, the judges and the allowed spectators receive it. A viewer sends "request" to a debater, who
    /// answers with an "offer"; then "answer" / "ice" flow both ways; "hangup" ends that pair. Viewer-to-viewer
    /// links are refused, and both ends must have the room open (JoinRoom already checked who may watch).
    /// </summary>
    public static class RoomVideo
    {
        public const string Request = "request";
        public static readonly IReadOnlyCollection<string> SignalTypes =
            new[] { Request, DebateTeamCall.Offer, DebateTeamCall.Answer, DebateTeamCall.Ice, DebateTeamCall.Hangup };

        /// <summary>A video offer is larger than the audio-only team call offer.</summary>
        public const int MaxPayloadLength = 64 * 1024;

        /// <summary>Null when the signal may be relayed, otherwise a DebateErrorCodes value.</summary>
        public static string? Authorize(string? type, int payloadLength, int callerId, int targetId,
            bool callerInRoom, bool targetInRoom, bool callerIsDebater, bool targetIsDebater)
        {
            if (type == null || !SignalTypes.Contains(type) || payloadLength > MaxPayloadLength || callerId == targetId)
                return DebateErrorCodes.InvalidRequest;
            if (!callerInRoom || !targetInRoom)
                return DebateErrorCodes.NotParticipant;
            if (!callerIsDebater && !targetIsDebater)
                return DebateErrorCodes.NotParticipant; // viewer <-> viewer
            return null;
        }
    }
}
