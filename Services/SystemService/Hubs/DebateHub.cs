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
        private static readonly TimeSpan DisconnectGracePeriod = TimeSpan.FromSeconds(15);

        public const string PublicRoomsGroup = "public_debate_rooms";

        private static readonly ConcurrentDictionary<string, (int SessionId, int? UserId, string FullName)> _connectionRooms = new();
        private static readonly ConcurrentDictionary<(int SessionId, int UserId), CancellationTokenSource> _pendingDisconnects = new();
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

            // Cancel any pending disconnect grace-period timer if the user reconnected (e.g. page refresh)
            if (userId.HasValue && _pendingDisconnects.TryRemove((sessionId, userId.Value), out var pendingCts))
            {
                pendingCts.Cancel();
                pendingCts.Dispose();
            }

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

            // Only non-AI, non-competition P2P rooms should auto-leave when the socket leaves the group.
            // AI Debate sessions and Competition matches must NEVER be cancelled/forfeited by a SignalR
            // disconnect, component unmount, or page refresh; they only end via explicit POST /api/debate/{id}/leave.
            if (userId.HasValue)
            {
                bool stillConnected = _connectionRooms.Values.Any(
                    v => v.SessionId == sessionId && v.UserId == userId.Value);
                if (!stillConnected)
                {
                    try
                    {
                        using var scope = _scopeFactory.CreateScope();
                        var repo = scope.ServiceProvider.GetRequiredService<IDebateRepository>();
                        var existing = await repo.GetSessionWithDetailsAsync(sessionId);
                        var isCompetition = await repo.IsSessionInCompetitionAsync(sessionId);
                        if (ShouldAutoLeaveOnDisconnect(existing, isCompetition))
                        {
                            var debateService = scope.ServiceProvider.GetRequiredService<IDebateService>();
                            await debateService.LeaveSessionAsync(userId.Value, sessionId);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "LeaveSessionAsync fallback inside LeaveRoom failed for session {SessionId}, user {UserId}", sessionId, userId.Value);
                    }
                }
            }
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

            List<int> requiredUserIds;
            if (totalArgs == 0)
            {
                // Initial preparation before Round 1: both sides must click Ready
                requiredUserIds = humanParticipants
                    .Select(p => p.UserId!.Value)
                    .Distinct()
                    .ToList();
            }
            else
            {
                // Subsequent turn/round preparation: only the next speaking side needs to click Ready
                SystemService.DAL.Entities.Debate.Enums.DebateSide? nextSide = null;
                bool isOneVsOne = session.Format?.MaxParticipants == 2 || humanParticipants.Count == 2;
                if (isOneVsOne)
                {
                    nextSide = DebateTurnOrder.GetNextTurn(totalArgs)?.Side;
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

                requiredUserIds = humanParticipants
                    .Where(p => p.Side == nextSide.Value)
                    .Select(p => p.UserId!.Value)
                    .Distinct()
                    .ToList();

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
            // After initial prep, a single click from the next speaker (or either teammate on the next side) starts immediately
            bool allReady = totalArgs == 0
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
                var groupName = GetGroupName(roomInfo.SessionId);
                await Clients.OthersInGroup(groupName).SendAsync("UserLeftRoom", new
                {
                    SessionId = roomInfo.SessionId,
                    UserId = roomInfo.UserId,
                    FullName = roomInfo.FullName,
                    Timestamp = DateTime.UtcNow
                });
                await NotifyCompetitionPresenceAsync(roomInfo.SessionId);

                if (roomInfo.UserId.HasValue)
                {
                    int sessionId = roomInfo.SessionId;
                    int disconnectedUserId = roomInfo.UserId.Value;

                    // Do not cancel if the same user still has another active tab/connection in this room
                    bool stillConnected = _connectionRooms.Values.Any(
                        v => v.SessionId == sessionId && v.UserId == disconnectedUserId);

                    if (!stillConnected)
                    {
                        var key = (sessionId, disconnectedUserId);
                        var cts = new CancellationTokenSource();
                        if (_pendingDisconnects.TryRemove(key, out var previousCts))
                        {
                            previousCts.Cancel();
                            previousCts.Dispose();
                        }
                        _pendingDisconnects[key] = cts;

                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var delay = DisconnectGracePeriod;
                                using (var checkScope = _scopeFactory.CreateScope())
                                {
                                    var repo = checkScope.ServiceProvider.GetRequiredService<IDebateRepository>();
                                    var existing = await repo.GetSessionWithDetailsAsync(sessionId, cts.Token);
                                    var isCompetition = await repo.IsSessionInCompetitionAsync(sessionId, cts.Token);
                                    if (!ShouldAutoLeaveOnDisconnect(existing, isCompetition))
                                    {
                                        // AI Debate and Competition sessions must survive page refresh and temporary disconnects.
                                        return;
                                    }
                                    if (existing != null &&
                                        existing.Status == DAL.Entities.Debate.Enums.SessionStatus.Waiting &&
                                        existing.CreatedBy == disconnectedUserId)
                                    {
                                        // Host closing tab in P2P Waiting lobby: short 3s grace for F5, otherwise cancel
                                        delay = TimeSpan.FromSeconds(3);
                                    }
                                }

                                await Task.Delay(delay, cts.Token);

                                if (_connectionRooms.Values.Any(
                                    v => v.SessionId == sessionId && v.UserId == disconnectedUserId))
                                {
                                    return;
                                }

                                using var scope = _scopeFactory.CreateScope();
                                var recheckRepo = scope.ServiceProvider.GetRequiredService<IDebateRepository>();
                                var currentSession = await recheckRepo.GetSessionWithDetailsAsync(sessionId, CancellationToken.None);
                                var currentIsCompetition = await recheckRepo.IsSessionInCompetitionAsync(sessionId, CancellationToken.None);
                                if (!ShouldAutoLeaveOnDisconnect(currentSession, currentIsCompetition))
                                {
                                    return;
                                }
                                var debateService = scope.ServiceProvider.GetRequiredService<IDebateService>();
                                var result = await debateService.LeaveSessionAsync(disconnectedUserId, sessionId, CancellationToken.None);
                                _logger.LogInformation(
                                    "Auto-left P2P debate session {SessionId} after User {UserId} remained disconnected for {Seconds}s (Success={Success}).",
                                    sessionId, disconnectedUserId, delay.TotalSeconds, result.Success);
                            }
                            catch (TaskCanceledException)
                            {
                                // User reconnected within grace period
                            }
                            catch (Exception ex)
                            {
                                _logger.LogWarning(
                                    ex,
                                    "Error auto-leaving debate session {SessionId} for disconnected User {UserId}.",
                                    sessionId, disconnectedUserId);
                            }
                            finally
                            {
                                if (_pendingDisconnects.TryGetValue(key, out var current) && ReferenceEquals(current, cts))
                                {
                                    _pendingDisconnects.TryRemove(key, out _);
                                }
                                cts.Dispose();
                            }
                        });
                    }
                }
            }

            await base.OnDisconnectedAsync(exception);
        }

        public static string GetGroupName(int sessionId) => $"debate_{sessionId}";

        /// <summary>
        /// Only non-AI, non-competition P2P sessions should auto-leave on SignalR disconnect.
        /// AI Debate sessions (solo practice with AI Debate Pass) and Competition matches must
        /// never be cancelled or forfeited by a page refresh or temporary socket drop.
        /// </summary>
        public static bool ShouldAutoLeaveOnDisconnect(
            DAL.Entities.Debate.DebateSession? session,
            bool isCompetitionSession)
        {
            if (session == null) return false;
            if (isCompetitionSession) return false;
            if (session.Status is DAL.Entities.Debate.Enums.SessionStatus.Completed
                or DAL.Entities.Debate.Enums.SessionStatus.Cancelled)
            {
                return false;
            }
            if (session.Participants != null &&
                session.Participants.Any(p => p.ParticipantType == DAL.Entities.Debate.Enums.ParticipantType.AI))
            {
                return false;
            }
            return true;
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
