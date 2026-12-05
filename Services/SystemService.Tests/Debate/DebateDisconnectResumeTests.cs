using System.Collections.Generic;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.Hubs;
using Xunit;

namespace SystemService.Tests.Debate
{
    public class DebateDisconnectResumeTests
    {
        private static DebateSession BuildSession(SessionStatus status, bool withAi) => new()
        {
            DebateSessionId = 110,
            Status = status,
            Participants = withAi
                ? new List<DebateParticipant>
                {
                    new() { UserId = 10, ParticipantType = ParticipantType.USER, Side = DebateSide.PRO },
                    new() { UserId = null, ParticipantType = ParticipantType.AI, Side = DebateSide.CON },
                }
                : new List<DebateParticipant>
                {
                    new() { UserId = 10, ParticipantType = ParticipantType.USER, Side = DebateSide.PRO },
                    new() { UserId = 11, ParticipantType = ParticipantType.USER, Side = DebateSide.CON },
                },
        };

        [Theory]
        [InlineData(SessionStatus.Waiting)]
        [InlineData(SessionStatus.InProgress)]
        public void AiDebate_DisconnectOrRefresh_NeverAutoLeavesOrCancels(SessionStatus status)
        {
            var session = BuildSession(status, withAi: true);
            Assert.False(DebateHub.ShouldAutoLeaveOnDisconnect(session, isCompetitionSession: false));
        }

        [Theory]
        [InlineData(SessionStatus.Waiting)]
        [InlineData(SessionStatus.InProgress)]
        public void Competition_DisconnectOrRefresh_NeverAutoForfeits(SessionStatus status)
        {
            var session = BuildSession(status, withAi: false);
            Assert.False(DebateHub.ShouldAutoLeaveOnDisconnect(session, isCompetitionSession: true));
        }

        [Theory]
        [InlineData(SessionStatus.Waiting)]
        [InlineData(SessionStatus.InProgress)]
        public void P2p_DisconnectOrRefresh_NeverAutoLeaves(SessionStatus status)
        {
            var session = BuildSession(status, withAi: false);
            Assert.False(DebateHub.ShouldAutoLeaveOnDisconnect(session, isCompetitionSession: false));
        }

        [Theory]
        [InlineData(SessionStatus.Completed)]
        [InlineData(SessionStatus.Cancelled)]
        public void TerminalSession_NeverAutoLeaves(SessionStatus status)
        {
            var session = BuildSession(status, withAi: false);
            Assert.False(DebateHub.ShouldAutoLeaveOnDisconnect(session, isCompetitionSession: false));
            Assert.False(DebateHub.ShouldAutoLeaveOnDisconnect(null, isCompetitionSession: false));
        }
    }
}
