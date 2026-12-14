using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.DAL.Repositories.Debate.Interfaces;

namespace SystemService.Hubs
{
    // Signed-in users only. Anyone signed in may watch a practice room; a competition match room follows the
    // competition's AllowSpectators option (IDebateRepository.CanWatchSessionAsync). Spectators and judges watch,
    // but only its debaters may speak into it (speaking status, live transcript), and a team call reaches the
    // caller's teammate only.
    [Authorize]
    public class DebateHub : Hub
    {
        public const string PublicRoomsGroup = "public_debate_rooms";

        private static readonly ConcurrentDictionary<string, (int SessionId, int? UserId, string FullName)> _connectionRooms = new();
        private static readonly ConcurrentDictionary<(int SessionId, int RoundNumber, int ArgCount), ConcurrentDictionary<int, byte>> _preparationReadyUsers = new();

        private readonly ILogger<DebateHub> _logger;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IDebateRepository _debateRepository;
        private readonly ITeamCallService _teamCallService;

        public DebateHub(
            ILogger<DebateHub> logger,
            IServiceScopeFactory scopeFactory,
            IDebateRepository debateRepository,
            ITeamCallService teamCallService)
        {
            _logger = logger;
            _scopeFactory = scopeFactory;
            _debateRepository = debateRepository;
            _teamCallService = teamCallService;
        }

        /// <summary>Users with this room open now (any tab), for the organiser's session view.</summary>
        public static IReadOnlyCollection<int> OnlineUserIds(int sessionId)
            => _connectionRooms.Values.Where(v => v.SessionId == sessionId && v.UserId.HasValue)
                .Select(v => v.UserId!.Value).Distinct().ToList();

        /// <summary>A competition room: tell the organiser, the judges and the players who is in it now.</summary>
        private async Task NotifyCompetitionPresenceAsync(int sessionId)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ICompetitionOrganizerService>().NotifyRoomPresenceAsync(sessionId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send competition presence for room {SessionId}", sessionId);
            }
        }

        public async Task JoinPublicRoomsLobby()
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, PublicRoomsGroup);
        }

        public async Task LeavePublicRoomsLobby()
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, PublicRoomsGroup);
        }

        public async Task JoinRoom(int sessionId)
        {
            var userId = GetUserId();
            // Competition rooms: players, organizer, judges, and spectators only if the competition allows them
            if (!await _debateRepository.CanWatchSessionAsync(sessionId, userId ?? 0))
                throw new HubException("Bạn không có quyền xem trận đấu này.");
            // A competition match that is over: its players only see the result (GET .../matches/{id}/result)
            if (await _debateRepository.GetEndedMatchForPlayerAsync(sessionId, userId ?? 0) != null)
                throw new HubException(SystemService.BLL.Services.Debate.Implementations.DebateService.CompetitionMatchEndedMessage);
            var fullName = GetUserFullName();

            bool isDebater = await RefreshDebaterAsync(sessionId);
            if (!isDebater)
            {
                var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId);
                if (session != null)
                {
                    int maxParticipants = session.Format?.MaxParticipants is > 2 ? session.Format.MaxParticipants : 2;
                    bool isFullOrActive =
                        session.Participants.Count >= maxParticipants ||
                        session.Status == DAL.Entities.Debate.Enums.SessionStatus.InProgress;
                    bool isPrivileged = Context.User?.IsInRole("Admin") == true || Context.User?.IsInRole("Organizer") == true;
                    bool isCompetition = await _debateRepository.IsSessionInCompetitionAsync(sessionId);

                    if (isFullOrActive && !isPrivileged && !isCompetition)
                    {
                        throw new HubException("Phòng tranh biện đã đầy. Bạn không có quyền tham gia phòng này.");
                    }
                }
            }

            var groupName = GetGroupName(sessionId);
            await Groups.AddToGroupAsync(Context.ConnectionId, groupName);

            _connectionRooms[Context.ConnectionId] = (sessionId, userId, fullName);

            _logger.LogInformation("User {UserId} ({FullName}) connected to debate room {SessionId} (debater: {IsDebater})", userId, fullName, sessionId, isDebater);

            // Broadcast to other users in this room that a debater has entered
            await Clients.OthersInGroup(groupName).SendAsync("UserJoinedRoom", new
            {
                SessionId = sessionId,
                UserId = userId,
                FullName = fullName,
                ConnectionId = Context.ConnectionId,
                JoinedAt = DateTime.UtcNow
            });
            await NotifyCompetitionPresenceAsync(sessionId);

            // If this debater was marked Disconnected or LeftMatch during an active P2P match, restore them automatically.
            if (isDebater && userId.HasValue)
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var debateService = scope.ServiceProvider.GetRequiredService<IDebateService>();
                    await debateService.HandlePlayerReconnectedAsync(sessionId, userId.Value);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to handle player reconnect for session {SessionId}, user {UserId}", sessionId, userId);
                }
            }
        }

        public async Task LeaveRoom(int sessionId)
        {
            var groupName = GetGroupName(sessionId);
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName);
            _connectionRooms.TryRemove(Context.ConnectionId, out _);
            Context.Items.Remove(DebaterKey(sessionId));
            Context.Items.Remove(DebaterCheckedKey(sessionId));

            var userId = GetUserId();
            var fullName = GetUserFullName();

            _logger.LogInformation("User {UserId} ({FullName}) left debate room {SessionId}", userId, fullName, sessionId);

            await Clients.OthersInGroup(groupName).SendAsync("UserLeftRoom", new
            {
                SessionId = sessionId,
                UserId = userId,
                FullName = fullName,
                Timestamp = DateTime.UtcNow
            });
            await NotifyCompetitionPresenceAsync(sessionId);

            // Page refresh, tab close, or SignalR reconnect must never trigger an active leave;
            // explicit leaving happens only via POST /api/debate/{sessionId}/leave.
        }

        public async Task SendSpeakingStatus(int sessionId, bool isSpeaking)
        {
            if (!await IsDebaterInAsync(sessionId))
            {
                return;
            }
            var groupName = GetGroupName(sessionId);
            var userId = GetUserId();
            var fullName = GetUserFullName();

            // Broadcast speaking indicator so opponents / judges see live waveforms or speaking badges
            await Clients.OthersInGroup(groupName).SendAsync("UserSpeakingStatusChanged", new
            {
                SessionId = sessionId,
                UserId = userId,
                FullName = fullName,
                IsSpeaking = isSpeaking
            });
        }

        /// <summary>Broadcasts live mic on/off state in 2v2 so a teammate is automatically muted while the other has mic open.</summary>
        public async Task SendMicStatus(int sessionId, bool isMicOn)
        {
            if (!await IsDebaterInAsync(sessionId))
            {
                return;
            }
            var groupName = GetGroupName(sessionId);
            var userId = GetUserId();
            var fullName = GetUserFullName();

            await Clients.OthersInGroup(groupName).SendAsync("UserMicStatusChanged", new
            {
                SessionId = sessionId,
                UserId = userId,
                FullName = fullName,
                IsMicOn = isMicOn
            });
        }

        /// <summary>
        /// 2v2 active mic handoff ("Nhường mic cho đồng đội"): locks the caller out of the current turn
        /// and makes their teammate the mandatory speaker for this turn (enforced on submit too).
        /// </summary>
        public async Task<object> PassMicToTeammate(int sessionId)
        {
            var userId = GetUserId();
            if (!userId.HasValue)
            {
                return new { ok = false, message = "Unauthorized." };
            }

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId);
            if (session == null)
            {
                return new { ok = false, message = "Không tìm thấy phòng tranh biện." };
            }

            if (session.Status != SystemService.DAL.Entities.Debate.Enums.SessionStatus.InProgress)
            {
                return new { ok = false, message = "Trận đấu chưa bắt đầu hoặc đã kết thúc." };
            }

            var me = session.Participants.FirstOrDefault(p => p.UserId == userId.Value);
            if (me == null)
            {
                return new { ok = false, message = "Bạn không phải thí sinh trong phòng này." };
            }

            var teammate = session.Participants.FirstOrDefault(p =>
                p.Side == me.Side &&
                p.ParticipantType != SystemService.DAL.Entities.Debate.Enums.ParticipantType.AI &&
                p.UserId.HasValue &&
                p.UserId.Value != userId.Value);

            if (teammate == null || !teammate.UserId.HasValue)
            {
                return new { ok = false, message = "Không tìm thấy đồng đội cùng phe để nhường mic." };
            }

            const int teamArgsPerRound = 2;
            var currentRound = session.DebateRounds
                .OrderBy(r => r.RoundNumber)
                .FirstOrDefault(r => r.Arguments.Count < teamArgsPerRound);

            if (currentRound == null)
            {
                return new { ok = false, message = "Tất cả các vòng đã hoàn thành." };
            }

            // Active mic handoff is only available in Round 1 (Opening) and is strictly one-way (no passing back and forth).
            if (currentRound.RoundNumber != 1)
            {
                return new { ok = false, message = "Chỉ được nhường mic cho đồng đội ở Vòng 1 (Mở đầu)." };
            }

            var expectedSide = SystemService.DAL.Entities.Debate.Enums.DebateSide.PRO;
            if (currentRound.Arguments.Any())
            {
                var lastSide = currentRound.Arguments.Last().Participant.Side;
                expectedSide = lastSide == SystemService.DAL.Entities.Debate.Enums.DebateSide.PRO
                    ? SystemService.DAL.Entities.Debate.Enums.DebateSide.CON
                    : SystemService.DAL.Entities.Debate.Enums.DebateSide.PRO;
            }

            if (me.Side != expectedSide)
            {
                return new { ok = false, message = "Hiện không phải lượt của phe bạn." };
            }

            // Strictly one-way: once handed off in Round 1, cannot be passed back and forth.
            if (SystemService.BLL.Services.Debate.Implementations.DebateService
                .TryGetTeamTurnHandedOffSpeaker(sessionId, currentRound.RoundNumber, expectedSide, out _))
            {
                return new { ok = false, message = "Lượt này đã nhường mic cho đồng đội rồi, không thể nhường qua lại." };
            }

            SystemService.BLL.Services.Debate.Implementations.DebateService
                .SetTeamTurnHandedOffSpeaker(sessionId, currentRound.RoundNumber, expectedSide, teammate.UserId.Value);

            var fromName = me.User?.FullName ?? GetUserFullName();
            var toName = teammate.User?.FullName ?? "Đồng đội";

            await Clients.Group(GetGroupName(sessionId)).SendAsync("TeamMicHandedOff", new
            {
                SessionId = sessionId,
                RoundNumber = currentRound.RoundNumber,
                Side = expectedSide.ToString(),
                FromUserId = userId.Value,
                FromName = fromName,
                ToUserId = teammate.UserId.Value,
                ToName = toName
            });

            return new
            {
                ok = true,
                roundNumber = currentRound.RoundNumber,
                toUserId = teammate.UserId.Value,
                toName
            };
        }

        /// <summary>
        /// 2v2 Round 3 (Closing) speaker vote during the 1-minute preparation before Round 3.
        /// Both teammates on a side discuss and vote; unanimous vote locks the speaker immediately.
        /// If preparation ends without consensus, DebateService randomly selects 1 of the 2 teammates.
        /// </summary>
        public async Task<object> VoteRound3Speaker(int sessionId, int candidateUserId)
        {
            var userId = GetUserId();
            if (!userId.HasValue)
            {
                return new { ok = false, message = "Unauthorized." };
            }

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId);
            if (session == null)
            {
                return new { ok = false, message = "Không tìm thấy phòng tranh biện." };
            }

            if (session.Status != SystemService.DAL.Entities.Debate.Enums.SessionStatus.InProgress)
            {
                return new { ok = false, message = "Trận đấu chưa bắt đầu hoặc đã kết thúc." };
            }

            var me = session.Participants.FirstOrDefault(p => p.UserId == userId.Value);
            if (me == null)
            {
                return new { ok = false, message = "Bạn không phải thí sinh trong phòng này." };
            }

            const int teamArgsPerRound = 2;
            var currentRound = session.DebateRounds
                .OrderBy(r => r.RoundNumber)
                .FirstOrDefault(r => r.Arguments.Count < teamArgsPerRound);

            if (currentRound == null || (currentRound.RoundNumber != 1 && currentRound.RoundNumber != 3) || currentRound.Arguments.Count > 0)
            {
                return new { ok = false, message = "Chỉ có thể bỏ phiếu chọn người nói trong thời gian chuẩn bị trước Vòng 1 hoặc Vòng 3." };
            }

            if (!DebatePreparation.IsPreparing(session, DateTime.UtcNow))
            {
                return new { ok = false, message = $"Đã hết thời gian chuẩn bị Vòng {currentRound.RoundNumber}, không thể đổi phiếu." };
            }

            var sideMembers = session.Participants
                .Where(p => p.Side == me.Side &&
                            p.ParticipantType != SystemService.DAL.Entities.Debate.Enums.ParticipantType.AI &&
                            p.UserId.HasValue)
                .ToList();

            var candidate = sideMembers.FirstOrDefault(p => p.UserId == candidateUserId);
            if (candidate == null)
            {
                return new { ok = false, message = "Ứng viên phải thuộc cùng phe với bạn." };
            }

            var (votes, selectedId, wasRandom) = SystemService.BLL.Services.Debate.Implementations.DebateService
                .RecordRoundSpeakerVote(sessionId, currentRound.RoundNumber, me.Side, userId.Value, candidateUserId, sideMembers.Count);

            var selectedName = selectedId.HasValue
                ? sideMembers.FirstOrDefault(p => p.UserId == selectedId.Value)?.User?.FullName
                : null;

            await Clients.Group(GetGroupName(sessionId)).SendAsync("TeamRound3VoteUpdated", new
            {
                SessionId = sessionId,
                RoundNumber = currentRound.RoundNumber,
                Side = me.Side.ToString(),
                Votes = votes,
                SelectedSpeakerUserId = selectedId,
                SelectedSpeakerName = selectedName,
                WasRandom = wasRandom
            });

            return new
            {
                ok = true,
                roundNumber = currentRound.RoundNumber,
                votes,
                selectedSpeakerUserId = selectedId,
                selectedSpeakerName = selectedName,
                wasRandom
            };
        }

        public async Task SendTypingStatus(int sessionId, bool isTyping)
        {
            if (!await IsDebaterInAsync(sessionId))
            {
                return;
            }
            var groupName = GetGroupName(sessionId);
            var userId = GetUserId();
            var fullName = GetUserFullName();

            // Broadcast typing indicator so opponents / teammates / judges know who is currently typing
            await Clients.OthersInGroup(groupName).SendAsync("UserTypingStatusChanged", new
            {
                SessionId = sessionId,
                UserId = userId,
                FullName = fullName,
                IsTyping = isTyping
            });
        }

        public async Task SendLiveTranscript(int sessionId, string text, bool isFinal, bool speechFinal = false, int sequence = 0)
        {
            if (string.IsNullOrWhiteSpace(text) && !isFinal)
            {
                return;
            }
            if (!await IsDebaterInAsync(sessionId))
            {
                return;
            }

            var groupName = GetGroupName(sessionId);
            var userId = GetUserId();
            var fullName = GetUserFullName();

            await Clients.OthersInGroup(groupName).SendAsync("LiveTranscriptUpdated", new
            {
                SessionId = sessionId,
                UserId = userId,
                FullName = fullName,
                Text = text,
                IsFinal = isFinal,
                SpeechFinal = speechFinal,
                Sequence = sequence,
                Timestamp = DateTime.UtcNow
            });
        }

        /// <summary>
        /// Room video signalling (see RoomVideo): relays one WebRTC message to one user of the same room.
        /// Returns { ok, code }; the receiver gets "RoomVideoSignal" { sessionId, fromUserId, fromName, fromIsDebater, type, payload }.
        /// </summary>
        public async Task<object> RoomVideoSignal(int sessionId, int toUserId, string type, string? payload)
        {
            int? userId = int.TryParse(Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;
            if (!userId.HasValue)
                return new { ok = false, code = DebateErrorCodes.NotParticipant };

            bool callerInRoom = _connectionRooms.TryGetValue(Context.ConnectionId, out var room) && room.SessionId == sessionId;
            var online = OnlineUserIds(sessionId);
            var debaters = await _debateRepository.GetDebaterUserIdsAsync(sessionId);
            var code = RoomVideo.Authorize(type, payload?.Length ?? 0, userId.Value, toUserId,
                callerInRoom, online.Contains(toUserId), debaters.Contains(userId.Value), debaters.Contains(toUserId));
            if (code != null)
                return new { ok = false, code };
            // No new call once the debate is over (a hangup is always relayed)
            if (type != DebateTeamCall.Hangup)
            {
                var status = await _debateRepository.GetSessionStatusAsync(sessionId);
                if (status == null)
                    return new { ok = false, code = DebateErrorCodes.SessionNotFound };
                if (status is SystemService.DAL.Entities.Debate.Enums.SessionStatus.Completed or SystemService.DAL.Entities.Debate.Enums.SessionStatus.Cancelled)
                    return new { ok = false, code = DebateErrorCodes.SessionNotInProgress };
            }

            await Clients.User(toUserId.ToString()).SendAsync("RoomVideoSignal", new
            {
                SessionId = sessionId,
                FromUserId = userId.Value,
                FromName = GetUserFullName(),
                FromIsDebater = debaters.Contains(userId.Value),
                Type = type,
                Payload = payload,
                Timestamp = DateTime.UtcNow
            });
            return new { ok = true, code = (string?)null };
        }

        /// <summary>
        /// WebRTC signalling of the team call (type: offer / answer / ice / hangup, payload: the SDP or candidate as
        /// JSON text), relayed as "TeamCallSignal" to the caller's human teammate only, during the preparation minute
        /// (a hangup at any time). Returns { ok, code } so the caller knows when it was refused.
        /// </summary>
        public async Task<object> TeamCallSignal(int sessionId, string type, string? payload)
        {
            // NameIdentifier only: it is also what Clients.Users routes by (the default IUserIdProvider), so a caller is
            // reachable by its teammate exactly when it may call
            int? userId = int.TryParse(Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;
            if (!userId.HasValue)
            {
                return new { ok = false, code = DebateErrorCodes.NotParticipant };
            }
            if ((payload?.Length ?? 0) > DebateTeamCall.MaxPayloadLength)
            {
                return new { ok = false, code = DebateErrorCodes.InvalidRequest };
            }

            var access = await _teamCallService.AuthorizeSignalAsync(userId.Value, sessionId, type);
            if (!access.Success || access.Data == null)
            {
                return new { ok = false, code = (access.Errors as ApiErrorDetail)?.Code };
            }

            // Clients.Users goes by the NameIdentifier claim (the default IUserIdProvider), as the controllers do
            var recipients = access.Data.TeammateUserIds.Select(id => id.ToString()).ToList();
            await Clients.Users(recipients).SendAsync("TeamCallSignal", new
            {
                SessionId = sessionId,
                FromUserId = userId.Value,
                FromName = GetUserFullName(),
                Type = type,
                Payload = payload,
                Timestamp = DateTime.UtcNow
            });
            return new { ok = true, code = (string?)null };
        }


        /// <summary>
        /// Marks the calling debater as ready during a P2P preparation countdown.
        /// Once every human debater in the room is ready, immediately ends preparation and starts the round.
        /// </summary>
        public async Task<object> MarkPreparationReady(int sessionId)
        {
            int? userId = GetUserId();
            if (!userId.HasValue)
            {
                return new { ok = false, code = DebateErrorCodes.NotParticipant };
            }

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId);
            if (session == null)
            {
                return new { ok = false, code = DebateErrorCodes.SessionNotFound };
            }
            if (DebateTeamCall.HumanParticipant(session, userId.Value) == null)
            {
                return new { ok = false, code = DebateErrorCodes.NotParticipant };
            }
            if (session.Status != SystemService.DAL.Entities.Debate.Enums.SessionStatus.InProgress)
            {
                return new { ok = false, code = DebateErrorCodes.SessionNotInProgress };
            }

            var now = DateTime.UtcNow;
            if (!DebatePreparation.IsPreparing(session, now))
            {
                return new { ok = true, readyCount = 0, totalCount = 0, allReady = true };
            }

            var currentRound = DebatePreparation.CurrentRound(session);
            if (currentRound == null)
            {
                return new { ok = false, code = DebateErrorCodes.InvalidRequest };
            }

            var humanParticipants = session.Participants
                .Where(p => p.ParticipantType == SystemService.DAL.Entities.Debate.Enums.ParticipantType.USER && p.UserId.HasValue)
                .ToList();

            var allArguments = session.DebateRounds
                .SelectMany(r => r.Arguments ?? Enumerable.Empty<SystemService.DAL.Entities.Debate.Argument>())
                .ToList();
            int totalArgs = allArguments.Count;

            bool isOneVsOne = session.Format?.MaxParticipants == 2 || humanParticipants.Count == 2;
            bool is2v2Round3OpeningPrep = !isOneVsOne && currentRound.RoundNumber == 3 && currentRound.Arguments.Count == 0;
            bool requiresAllPlayersReady = totalArgs == 0 || is2v2Round3OpeningPrep;

            List<int> requiredUserIds;
            if (requiresAllPlayersReady)
            {
                // Initial preparation before Round 1, or 2v2 preparation before Round 3 (Closing): all players must click Ready
                requiredUserIds = humanParticipants
                    .Select(p => p.UserId!.Value)
                    .Distinct()
                    .ToList();
            }
            else
            {
                // Subsequent turn/round preparation: only the next speaking side (and designated 2v2 speaker) needs to click Ready
                SystemService.DAL.Entities.Debate.Enums.DebateSide? nextSide = null;
                if (isOneVsOne)
                {
                    nextSide = DebateTurnOrder.GetNextTurn(totalArgs)?.Side;
                }
                else
                {
                    if (currentRound.Arguments.Any())
                    {
                        var lastArgInRound = currentRound.Arguments
                            .OrderByDescending(a => a.ArgumentId)
                            .First();
                        var lastParticipant = session.Participants.FirstOrDefault(p => p.ParticipantId == lastArgInRound.ParticipantId);
                        nextSide = lastParticipant?.Side == SystemService.DAL.Entities.Debate.Enums.DebateSide.PRO
                            ? SystemService.DAL.Entities.Debate.Enums.DebateSide.CON
                            : SystemService.DAL.Entities.Debate.Enums.DebateSide.PRO;
                    }
                    else
                    {
                        nextSide = currentRound.RoundNumber == 3
                            ? SystemService.DAL.Entities.Debate.Enums.DebateSide.CON
                            : SystemService.DAL.Entities.Debate.Enums.DebateSide.PRO;
                    }
                }
                if (!nextSide.HasValue)
                {
                    var lastArg = allArguments
                        .OrderByDescending(a => a.ArgumentId)
                        .FirstOrDefault();
                    var lastParticipant = lastArg != null
                        ? session.Participants.FirstOrDefault(p => p.ParticipantId == lastArg.ParticipantId)
                        : null;
                    nextSide = lastParticipant?.Side == SystemService.DAL.Entities.Debate.Enums.DebateSide.PRO
                        ? SystemService.DAL.Entities.Debate.Enums.DebateSide.CON
                        : SystemService.DAL.Entities.Debate.Enums.DebateSide.PRO;
                }

                if (!isOneVsOne)
                {
                    var (expectedSpeakerUserId, _, _, _) =
                        SystemService.BLL.Services.Debate.Implementations.DebateService.ResolveExpected2v2Speaker(
                            session, currentRound.RoundNumber, nextSide.Value);
                    if (expectedSpeakerUserId.HasValue)
                    {
                        requiredUserIds = new List<int> { expectedSpeakerUserId.Value };
                    }
                    else
                    {
                        requiredUserIds = humanParticipants
                            .Where(p => p.Side == nextSide.Value)
                            .Select(p => p.UserId!.Value)
                            .Distinct()
                            .ToList();
                    }
                }
                else
                {
                    requiredUserIds = humanParticipants
                        .Where(p => p.Side == nextSide.Value)
                        .Select(p => p.UserId!.Value)
                        .Distinct()
                        .ToList();
                }

                if (!requiredUserIds.Contains(userId.Value))
                {
                    return new { ok = false, code = "NOT_NEXT_SPEAKER", readyCount = 0, totalCount = requiredUserIds.Count, allReady = false };
                }
            }

            var key = (sessionId, currentRound.RoundNumber, totalArgs);
            var readySet = _preparationReadyUsers.GetOrAdd(key, _ => new ConcurrentDictionary<int, byte>());
            readySet[userId.Value] = 1;

            var readyUserIds = readySet.Keys.Where(id => requiredUserIds.Contains(id)).OrderBy(id => id).ToList();
            int totalCount = requiredUserIds.Count;
            bool allReady = requiresAllPlayersReady
                ? (totalCount > 0 && readyUserIds.Count >= totalCount)
                : (readyUserIds.Count >= 1);

            await Clients.Group(GetGroupName(sessionId)).SendAsync("PreparationReadyUpdated", new
            {
                SessionId = sessionId,
                RoundNumber = currentRound.RoundNumber,
                ReadyUserIds = readyUserIds,
                ReadyCount = readyUserIds.Count,
                TotalCount = totalCount
            });

            if (allReady)
            {
                _preparationReadyUsers.TryRemove(key, out _);

                // Before starting 2v2 Round 1 or Round 3, finalize (or randomly pick) speakers for both PRO & CON
                if (!isOneVsOne && (currentRound.RoundNumber == 1 || currentRound.RoundNumber == 3) && currentRound.Arguments.Count == 0)
                {
                    var finalized = SystemService.BLL.Services.Debate.Implementations.DebateService
                        .FinalizeRoundSpeakersForAllSides(session, currentRound.RoundNumber);
                    foreach (var item in finalized)
                    {
                        var votes = SystemService.BLL.Services.Debate.Implementations.DebateService
                            .GetRoundVotesSnapshot(sessionId, currentRound.RoundNumber, item.Side) ?? new Dictionary<int, int>();
                        await Clients.Group(GetGroupName(sessionId)).SendAsync("TeamRound3VoteUpdated", new
                        {
                            SessionId = sessionId,
                            RoundNumber = currentRound.RoundNumber,
                            Side = item.Side.ToString(),
                            Votes = votes,
                            SelectedSpeakerUserId = item.SpeakerUserId,
                            SelectedSpeakerName = item.SpeakerName,
                            WasRandom = item.WasRandom
                        });
                    }
                }

                using var scope = _scopeFactory.CreateScope();
                var debateService = scope.ServiceProvider.GetRequiredService<IDebateService>();
                await debateService.CompletePreparationEarlyAsync(sessionId);
            }

            return new { ok = true, readyCount = readyUserIds.Count, totalCount, allReady };
        }

        public override async Task OnConnectedAsync()
        {
            var userId = GetUserId();
            if (userId.HasValue)
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, $"user_{userId.Value}");
                _logger.LogInformation("User {UserId} connected to DebateHub (ConnectionId: {ConnectionId})", userId.Value, Context.ConnectionId);
            }
            await base.OnConnectedAsync();
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            var userId = GetUserId();
            if (userId.HasValue)
            {
                await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"user_{userId.Value}");
            }
            _logger.LogInformation("Connection {ConnectionId} for User {UserId} disconnected.", Context.ConnectionId, userId);

            if (_connectionRooms.TryRemove(Context.ConnectionId, out var roomInfo))
            {
                // Multi-tab / multi-connection check: only treat as disconnected when the user has NO other active connection in this room.
                bool stillConnectedInRoom = roomInfo.UserId.HasValue
                    && _connectionRooms.Values.Any(v => v.SessionId == roomInfo.SessionId && v.UserId == roomInfo.UserId);

                if (!stillConnectedInRoom)
                {
                    var groupName = GetGroupName(roomInfo.SessionId);
                    await Clients.OthersInGroup(groupName).SendAsync("UserLeftRoom", new
                    {
                        SessionId = roomInfo.SessionId,
                        UserId = roomInfo.UserId,
                        FullName = roomInfo.FullName,
                        Timestamp = DateTime.UtcNow
                    });

                    if (roomInfo.UserId.HasValue)
                    {
                        try
                        {
                            using var scope = _scopeFactory.CreateScope();
                            var debateService = scope.ServiceProvider.GetRequiredService<IDebateService>();
                            await debateService.HandlePlayerDisconnectedAsync(roomInfo.SessionId, roomInfo.UserId.Value);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Failed to handle unexpected disconnect for session {SessionId}, user {UserId}", roomInfo.SessionId, roomInfo.UserId);
                        }
                    }
                }
                await NotifyCompetitionPresenceAsync(roomInfo.SessionId);
            }

            await base.OnDisconnectedAsync(exception);
        }

        public static string GetGroupName(int sessionId) => $"debate_{sessionId}";

        /// <summary>
        /// Page refresh, tab close, or SignalR disconnect must never auto-leave or cancel a debate session
        /// (AI, Competition, or P2P 1v1/2v2). Active leaving happens only via explicit leave API.
        /// </summary>
        public static bool ShouldAutoLeaveOnDisconnect(
            DAL.Entities.Debate.DebateSession? session,
            bool isCompetitionSession)
        {
            return false;
        }

        private static string DebaterKey(int sessionId) => $"debater:{sessionId}";
        private static string DebaterCheckedKey(int sessionId) => $"debater-checked:{sessionId}";

        // A non-debater is looked up again at most every few seconds (a P2P player may open the room before joining
        // the session); a debater stays one for this connection
        private static readonly TimeSpan DebaterRecheckInterval = TimeSpan.FromSeconds(5);

        /// <summary>Is this connection's user a human debater of the session (cached on the connection).</summary>
        private async Task<bool> IsDebaterInAsync(int sessionId)
        {
            if (Context.Items.TryGetValue(DebaterKey(sessionId), out var value) && value is true)
            {
                return true;
            }
            if (Context.Items.TryGetValue(DebaterCheckedKey(sessionId), out var checkedAt) && checkedAt is DateTime at
                && DateTime.UtcNow - at < DebaterRecheckInterval)
            {
                return false;
            }
            return await RefreshDebaterAsync(sessionId);
        }

        private async Task<bool> RefreshDebaterAsync(int sessionId)
        {
            var userId = GetUserId();
            var session = userId.HasValue ? await _debateRepository.GetSessionWithDetailsAsync(sessionId) : null;
            bool isDebater = session != null && DebateTeamCall.HumanParticipant(session, userId!.Value) != null;
            Context.Items[DebaterKey(sessionId)] = isDebater;
            Context.Items[DebaterCheckedKey(sessionId)] = DateTime.UtcNow;
            return isDebater;
        }

        private int? GetUserId()
        {
            var claim = Context.User?.FindFirst(ClaimTypes.NameIdentifier)
                     ?? Context.User?.FindFirst("sub")
                     ?? Context.User?.FindFirst("userId")
                     ?? Context.User?.FindFirst("id");
            if (claim != null && int.TryParse(claim.Value, out int id))
            {
                return id;
            }
            return null;
        }

        private string GetUserFullName()
        {
            var nameClaim = Context.User?.FindFirst(ClaimTypes.Name)
                         ?? Context.User?.FindFirst("fullName")
                         ?? Context.User?.FindFirst("FullName");
            return nameClaim?.Value ?? "Thí sinh";
        }
    }
}
