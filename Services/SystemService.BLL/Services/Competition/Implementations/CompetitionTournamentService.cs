using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Tournament;
using SystemService.BLL.DTOs.Identity;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Admin;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;

namespace SystemService.BLL.Services.Competition.Implementations;

public sealed class CompetitionTournamentService : ICompetitionTournamentService
{
    private readonly SystemDbContext _db;
    private readonly ICompetitionRealtimeNotifier? _notifier;
    private readonly INotificationService? _notifications;
    private readonly IServiceProvider? _services;
    private readonly ILogger<CompetitionTournamentService>? _logger;

    /// <param name="services">Resolves ICompetitionMatchStarter (DebateService) when needed: DebateService depends on this service.</param>
    public CompetitionTournamentService(SystemDbContext db, ICompetitionRealtimeNotifier? notifier = null, INotificationService? notifications = null,
        IServiceProvider? services = null, ILogger<CompetitionTournamentService>? logger = null)
    {
        _db = db;
        _services = services;
        _logger = logger;
        _notifier = notifier;
        _notifications = notifications;
    }

    private ICompetitionMatchStarter? Starter => _services?.GetService(typeof(ICompetitionMatchStarter)) as ICompetitionMatchStarter;

    /// <summary>Every player is ready and the debate is prepared: reveal the topic (idempotent, best effort).</summary>
    private async Task TryRevealAsync(int? debateSessionId, CancellationToken ct)
    {
        if (debateSessionId is not int sessionId || Starter is not { } starter) return;
        try
        {
            await starter.TryRevealTopicAsync(sessionId, null, ct);
        }
        catch (Exception ex)
        {
            // The check-in is committed; the next one or the judge's start retries the reveal
            _logger?.LogWarning(ex, "Revealing the topic of session {SessionId} failed", sessionId);
        }
    }

    private async Task<SystemService.DAL.Entities.Competition.Competition?> LockCompetitionAsync(int id, CancellationToken ct)
    {
        if (_db.Database.IsSqlServer())
            return await _db.Competitions.FromSqlInterpolated($"SELECT * FROM Competitions WITH (UPDLOCK, HOLDLOCK) WHERE CompetitionId = {id}").SingleOrDefaultAsync(ct);
        return await _db.Competitions.SingleOrDefaultAsync(c => c.CompetitionId == id, ct);
    }

    public async Task<ApiResponse<BracketResponse>> GenerateBracketAsync(int competitionId, int actorId, CancellationToken ct = default, IReadOnlyList<BracketSeatInput?>? seats = null)
    {
        if (await CompetitionStaff.IsBlockedAsync(_db, competitionId, ct))
            return ApiResponse<BracketResponse>.FailureResponse(CompetitionStaff.BlockedMessage, CompetitionErrorCodes.Conflict);

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var competition = await LockCompetitionAsync(competitionId, ct);
        if (competition == null) return ApiResponse<BracketResponse>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound);
        if (competition.CreatedBy != actorId) return ApiResponse<BracketResponse>.FailureResponse("Only the creator may generate the bracket.", CompetitionErrorCodes.Forbidden);
        if (competition.Status != "RegistrationClosed")
            return ApiResponse<BracketResponse>.FailureResponse("Registration must be closed before generating the bracket.", CompetitionErrorCodes.Conflict);
        if (await _db.CompetitionRounds.AnyAsync(r => r.CompetitionId == competitionId, ct)
            || await _db.CompetitionMatches.AnyAsync(m => m.CompetitionId == competitionId, ct))
            return ApiResponse<BracketResponse>.FailureResponse("Bracket already exists.", CompetitionErrorCodes.Conflict);

        var entrants = new List<(int Id, bool Team)>();
        if (competition.CompetitionType == "INDIVIDUAL")
        {
            var registrations = await _db.CompetitionRegistrations.Include(r => r.User)
                .Where(r => r.CompetitionId == competitionId && r.Status == "Approved").ToListAsync(ct);
            if (registrations.Any(r => !r.User.IsActive))
                return ApiResponse<BracketResponse>.FailureResponse("An approved user is inactive.", CompetitionErrorCodes.Conflict);
            entrants.AddRange(registrations.Select(r => (r.UserId, false)));
        }
        else if (competition.CompetitionType == "TEAM")
        {
            var teams = await _db.CompetitionTeams.Include(t => t.Captain)
                .Include(t => t.TeamMembers).ThenInclude(tm => tm.User)
                .Where(t => t.CompetitionId == competitionId && t.Status == "Active").ToListAsync(ct);
            var users = new HashSet<int>();
            foreach (var t in teams)
            {
                if (!t.Captain.IsActive || t.TeamMembers.Count != 1 || !t.TeamMembers.Single().User.IsActive
                    || !users.Add(t.CaptainUserId) || !users.Add(t.TeamMembers.Single().UserId))
                    return ApiResponse<BracketResponse>.FailureResponse("Every active team needs two distinct active users; users may join only one active team.", CompetitionErrorCodes.Conflict);
            }
            entrants.AddRange(teams.Select(t => (t.TeamId, true)));
        }
        else return ApiResponse<BracketResponse>.FailureResponse("Unsupported competition type.");

        if (entrants.Count < 2 || entrants.Select(e => e.Id).Distinct().Count() != entrants.Count
            || (competition.MaxParticipants.HasValue && entrants.Count * (competition.CompetitionType == "TEAM" ? 2 : 1) > competition.MaxParticipants.Value))
            return ApiResponse<BracketResponse>.FailureResponse("Eligible entrants are insufficient, duplicated or above capacity.", CompetitionErrorCodes.Conflict);

        var size = 2;
        while (size < entrants.Count) size *= 2;

        // seatEntrants[slot] = who sits in that round-1 seat (null = BYE); seed = 1..N for display
        var seatEntrants = new (int Id, bool Team, int Seed)?[size];
        if (seats == null)
        {
            // Draw once; persisted SeedNumber makes the bracket reproducible after commit.
            for (var i = entrants.Count - 1; i > 0; i--)
            {
                var j = RandomNumberGenerator.GetInt32(i + 1);
                (entrants[i], entrants[j]) = (entrants[j], entrants[i]);
            }
            var seeds = SeedSlots(size);
            for (var slot = 0; slot < size; slot++)
                if (seeds[slot] <= entrants.Count)
                    seatEntrants[slot] = (entrants[seeds[slot] - 1].Id, entrants[seeds[slot] - 1].Team, seeds[slot]);
        }
        else
        {
            var placementError = PlaceManually(seats, entrants, size, competition.CompetitionType == "TEAM", seatEntrants);
            if (placementError != null)
                return ApiResponse<BracketResponse>.FailureResponse(placementError, CompetitionErrorCodes.BadRequest);
        }
        var rounds = new List<CompetitionRound>();
        var matches = new List<List<CompetitionMatch>>();
        for (int matchCount = size / 2, number = 1; matchCount > 0; matchCount /= 2, number++)
        {
            var round = new CompetitionRound { CompetitionId = competitionId, RoundNumber = number,
                RoundName = matchCount == 1 ? "Final" : $"Round {number}", RoundType = matchCount == 1 ? "FINAL" : null };
            rounds.Add(round);
            var group = Enumerable.Range(1, matchCount).Select(position => new CompetitionMatch
            {
                CompetitionId = competitionId, Round = round, MatchNumber = position,
                BracketPosition = position, Status = "Scheduled"
            }).ToList();
            matches.Add(group);
        }
        _db.CompetitionRounds.AddRange(rounds);
        foreach (var group in matches) _db.CompetitionMatches.AddRange(group);
        await _db.SaveChangesAsync(ct);

        for (var r = 0; r < matches.Count - 1; r++)
            for (var p = 0; p < matches[r].Count; p++)
                matches[r][p].NextMatchId = matches[r + 1][p / 2].CompetitionMatchId;

        for (var slot = 0; slot < size; slot++)
        {
            if (seatEntrants[slot] is not var (id, team, seed)) continue;
            var match = matches[0][slot / 2];
            _db.MatchParticipants.Add(new MatchParticipant { CompetitionMatchId = match.CompetitionMatchId,
                Side = slot % 2 == 0 ? "PRO" : "CON", SeedNumber = seed,
                UserId = team ? null : id, TeamId = team ? id : null });
        }
        await _db.SaveChangesAsync(ct);

        // Exactly one live entrant in a first-round match is an automatic BYE.
        var promotedCounts = new Dictionary<int, int>();
        foreach (var match in matches[0])
        {
            var participants = await _db.MatchParticipants.Where(p => p.CompetitionMatchId == match.CompetitionMatchId).ToListAsync(ct);
            if (participants.Count != 1) continue;
            var winner = participants[0];
            winner.IsWinner = true;
            match.Status = "Bye";
            match.CompletedAt = DateTime.UtcNow;
            match.UpdatedAt = match.CompletedAt;
            match.WinnerUserId = winner.UserId;
            match.WinnerTeamId = winner.TeamId;
            var next = matches[1][(match.BracketPosition - 1) / 2];
            _db.MatchParticipants.Add(new MatchParticipant { CompetitionMatchId = next.CompetitionMatchId,
                Side = match.BracketPosition % 2 == 1 ? "PRO" : "CON",
                SeedNumber = winner.SeedNumber, UserId = winner.UserId, TeamId = winner.TeamId });
            promotedCounts[next.CompetitionMatchId] = promotedCounts.GetValueOrDefault(next.CompetitionMatchId) + 1;
            if (promotedCounts[next.CompetitionMatchId] == 2 && next.Status == "Scheduled")
            {
                next.Status = "Ready";
                next.UpdatedAt = match.CompletedAt;
            }
        }
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (_notifier != null)
            await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "bracket", new { action = "generated" }, ct);
        return await GetBracketAsync(competitionId, ct, actorId);
    }

    /// <summary>Validates the organiser's seats and fills seatEntrants (seed = order from the top). Null = ok.</summary>
    private static string? PlaceManually(IReadOnlyList<BracketSeatInput?> seats, List<(int Id, bool Team)> entrants, int size,
        bool isTeam, (int Id, bool Team, int Seed)?[] seatEntrants)
    {
        if (seats.Count != size)
            return $"Seats must list exactly {size} round-1 seats for {entrants.Count} entrants (empty seat = null for a BYE).";
        var eligible = entrants.Select(e => e.Id).ToHashSet();
        var placed = new HashSet<int>();
        var seed = 0;
        for (var slot = 0; slot < size; slot++)
        {
            var seat = seats[slot];
            if (seat == null || (seat.UserId == null && seat.TeamId == null)) continue;
            int? id = isTeam ? seat.TeamId : seat.UserId;
            if (id == null || (isTeam ? seat.UserId != null : seat.TeamId != null))
                return isTeam ? "TEAM competitions place teams: use TeamId only." : "INDIVIDUAL competitions place players: use UserId only.";
            if (!eligible.Contains(id.Value))
                return $"Seat {slot + 1}: {(isTeam ? "team" : "user")} {id} is not an eligible entrant.";
            if (!placed.Add(id.Value))
                return $"Seat {slot + 1}: {(isTeam ? "team" : "user")} {id} is placed twice.";
            seatEntrants[slot] = (id.Value, isTeam, ++seed);
        }
        if (placed.Count != eligible.Count)
            return $"Every eligible entrant must be placed ({placed.Count} of {eligible.Count} placed).";
        for (var match = 0; match < size / 2; match++)
            if (seatEntrants[match * 2] == null && seatEntrants[match * 2 + 1] == null)
                return $"Match {match + 1} of round 1 has two empty seats; put at least one entrant in every match.";
        return null;
    }

    /// <summary>
    /// Removes a bracket that has not been played, so the owner can place entrants again: only while registration is
    /// closed (not started) and before any match has a debate session.
    /// </summary>
    public async Task<ApiResponse<object>> DeleteBracketAsync(int competitionId, int actorId, CancellationToken ct = default)
    {
        if (await CompetitionStaff.IsBlockedAsync(_db, competitionId, ct))
            return ApiResponse<object>.FailureResponse(CompetitionStaff.BlockedMessage, CompetitionErrorCodes.Conflict);

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var competition = await LockCompetitionAsync(competitionId, ct);
        if (competition == null) return ApiResponse<object>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound);
        if (competition.CreatedBy != actorId) return ApiResponse<object>.FailureResponse("Only the creator may reset the bracket.", CompetitionErrorCodes.Forbidden);
        if (competition.Status != "RegistrationClosed")
            return ApiResponse<object>.FailureResponse("The bracket can only be reset before the competition starts.", CompetitionErrorCodes.Conflict);
        var matches = await _db.CompetitionMatches.Where(m => m.CompetitionId == competitionId).ToListAsync(ct);
        if (matches.Count == 0) return ApiResponse<object>.FailureResponse("There is no bracket to reset.", CompetitionErrorCodes.NotFound);
        var matchIds = matches.Select(m => m.CompetitionMatchId).ToList();
        if (matches.Any(m => m.DebateSessionId.HasValue) || await _db.JudgeScores.AnyAsync(s => matchIds.Contains(s.CompetitionMatchId), ct))
            return ApiResponse<object>.FailureResponse("A match already has a debate or scores; the bracket can no longer be reset.", CompetitionErrorCodes.Conflict);

        _db.MatchParticipants.RemoveRange(await _db.MatchParticipants.Where(p => matchIds.Contains(p.CompetitionMatchId)).ToListAsync(ct));
        foreach (var match in matches) match.NextMatchId = null; // self reference first
        await _db.SaveChangesAsync(ct);
        _db.CompetitionMatches.RemoveRange(matches);
        _db.CompetitionRounds.RemoveRange(await _db.CompetitionRounds.Where(r => r.CompetitionId == competitionId).ToListAsync(ct));
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (_notifier != null)
            await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "bracket", new { action = "reset" }, ct);
        return ApiResponse<object>.SuccessResponse(new { competitionId, removedMatches = matches.Count }, "Bracket reset.");
    }

    // ---------------------------------------------------------------- check-in and no-show rule

    /// <summary>Players of each side, the check-ins and the window of a match.</summary>
    private sealed record CheckInState(List<int> ProUsers, List<int> ConUsers, HashSet<int> CheckedIn, DateTime? OpensAt, DateTime? Deadline)
    {
        public bool ProReady => ProUsers.Count > 0 && ProUsers.All(CheckedIn.Contains);
        public bool ConReady => ConUsers.Count > 0 && ConUsers.All(CheckedIn.Contains);
        public List<int> ReadyUserIds => ProUsers.Concat(ConUsers).Where(CheckedIn.Contains).Distinct().OrderBy(id => id).ToList();
        public int TotalPlayers => ProUsers.Concat(ConUsers).Distinct().Count();
    }

    private async Task<CheckInState> LoadCheckInStateAsync(SystemService.DAL.Entities.Competition.Competition competition, CompetitionMatch match, CancellationToken ct)
    {
        async Task<List<int>> SideUsers(string side)
        {
            var p = match.Participants.FirstOrDefault(x => x.Side == side);
            if (p == null) return new List<int>();
            if (p.UserId.HasValue && !p.TeamId.HasValue) return new List<int> { p.UserId.Value };
            var captain = await _db.CompetitionTeams.Where(t => t.TeamId == p.TeamId).Select(t => t.CaptainUserId).ToListAsync(ct);
            var members = await _db.CompetitionTeamMembers.Where(m => m.TeamId == p.TeamId).Select(m => m.UserId).ToListAsync(ct);
            return captain.Concat(members).Distinct().ToList();
        }
        var checkedIn = (await _db.CompetitionMatchCheckIns.Where(c => c.CompetitionMatchId == match.CompetitionMatchId)
            .Select(c => c.UserId).ToListAsync(ct)).ToHashSet();
        return new CheckInState(await SideUsers("PRO"), await SideUsers("CON"), checkedIn,
            match.ScheduledAt - CompetitionStaff.CheckInOpensBefore,
            match.ScheduledAt?.AddMinutes(competition.ForfeitAfterMinutes));
    }

    /// <summary>A player of the match says "I am here". Idempotent. Open from 30 min before the scheduled time
    /// until the no-show deadline (scheduled time + ForfeitAfterMinutes); any time when the match is not scheduled.</summary>
    public async Task<ApiResponse<MatchCheckInResponse>> CheckInAsync(int competitionId, int matchId, int userId, CancellationToken ct = default)
    {
        if (await CompetitionStaff.IsBlockedAsync(_db, competitionId, ct))
            return ApiResponse<MatchCheckInResponse>.FailureResponse(CompetitionStaff.BlockedMessage, CompetitionErrorCodes.Conflict);

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var competition = await LockCompetitionAsync(competitionId, ct);
        if (competition == null) return ApiResponse<MatchCheckInResponse>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound);
        var match = await _db.CompetitionMatches.Include(m => m.Participants)
            .SingleOrDefaultAsync(m => m.CompetitionMatchId == matchId && m.CompetitionId == competitionId, ct);
        if (match == null) return ApiResponse<MatchCheckInResponse>.FailureResponse("Match not found.", CompetitionErrorCodes.NotFound);

        var state = await LoadCheckInStateAsync(competition, match, ct);
        if (!state.ProUsers.Contains(userId) && !state.ConUsers.Contains(userId))
            return ApiResponse<MatchCheckInResponse>.FailureResponse("You do not play in this match.", CompetitionErrorCodes.Forbidden);
        if (competition.Status != "Ongoing" || match.Status != "Ready" || match.Participants.Count != 2)
            return ApiResponse<MatchCheckInResponse>.FailureResponse("Check-in is only open while the match is ready to be played.", CompetitionErrorCodes.Conflict);

        var now = DateTime.UtcNow;
        bool wasBothReady = state.ProReady && state.ConReady;
        if (!state.CheckedIn.Contains(userId))
        {
            if (state.OpensAt.HasValue && now < state.OpensAt.Value)
                return ApiResponse<MatchCheckInResponse>.FailureResponse($"Check-in opens at {state.OpensAt.Value:o} (30 minutes before the match).", CompetitionErrorCodes.Conflict);
            if (state.Deadline.HasValue && now > state.Deadline.Value)
                return ApiResponse<MatchCheckInResponse>.FailureResponse("Check-in is closed: the no-show deadline has passed.", CompetitionErrorCodes.Conflict);
            _db.CompetitionMatchCheckIns.Add(new CompetitionMatchCheckIn { CompetitionMatchId = matchId, UserId = userId, CheckedInAt = now });
            await _db.SaveChangesAsync(ct);
            state.CheckedIn.Add(userId);
        }
        await tx.CommitAsync(ct);

        var response = new MatchCheckInResponse(matchId, state.ProUsers.Contains(userId) ? "PRO" : "CON",
            state.ProReady, state.ConReady, state.OpensAt, state.Deadline, state.ReadyUserIds, state.TotalPlayers);
        await NotifyAsync("CompetitionMatchCheckIn", new
        {
            competitionId, matchId, userId, side = response.Side, proReady = response.ProReady, conReady = response.ConReady,
            readyUserIds = response.ReadyUserIds, totalPlayers = response.TotalPlayers,
        }, state.ProUsers.Concat(state.ConUsers), competitionId, ct);
        if (!wasBothReady && response.ProReady && response.ConReady)
        {
            await NotifyAsync("CompetitionMatchBothReady", new
            {
                competitionId, matchId, debateSessionId = match.DebateSessionId, scheduledAt = match.ScheduledAt?.ToString("o"),
            }, state.ProUsers.Concat(state.ConUsers), competitionId, ct);
        }
        // Ready is one-way. The last player ready reveals the topic (or the preparation does, if it comes later)
        if (response.ProReady && response.ConReady)
            await TryRevealAsync(match.DebateSessionId, ct);
        return ApiResponse<MatchCheckInResponse>.SuccessResponse(response, "Checked in.");
    }

    /// <summary>
    /// A side forfeits: the other side wins (DecisionType FORFEIT) and moves on; a prepared or running debate is
    /// cancelled. actorId null = the automatic no-show rule. Manual: owner or panel judge, reason required.
    /// </summary>
    public Task<ApiResponse<object>> ForfeitMatchAsync(int competitionId, int matchId, int? actorId, string forfeitSide, string? reason, CancellationToken ct = default)
        => ForfeitCoreAsync(competitionId, matchId, actorId, forfeitSide, reason, actorId.HasValue ? null : DateTime.UtcNow, ct);

    /// <param name="noShowAt">Automatic rule only: re-checked under the lock at this time (deadline passed and the
    /// forfeiting side is the only one not checked in), so a late check-in or start wins the race.</param>
    private async Task<ApiResponse<object>> ForfeitCoreAsync(int competitionId, int matchId, int? actorId, string forfeitSide, string? reason,
        DateTime? noShowAt, CancellationToken ct, string? automaticReason = null, bool requireRunningDebate = false)
    {
        var side = (forfeitSide ?? "").Trim().ToUpperInvariant();
        if (side != "PRO" && side != "CON")
            return ApiResponse<object>.FailureResponse("ForfeitSide must be PRO or CON.", CompetitionErrorCodes.BadRequest);
        if (actorId.HasValue && string.IsNullOrWhiteSpace(reason))
            return ApiResponse<object>.FailureResponse("Reason is required.", CompetitionErrorCodes.BadRequest);

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var competition = await LockCompetitionAsync(competitionId, ct);
        if (competition == null) return ApiResponse<object>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound);
        var match = await _db.CompetitionMatches.Include(m => m.Participants)
            .SingleOrDefaultAsync(m => m.CompetitionMatchId == matchId && m.CompetitionId == competitionId, ct);
        if (match == null) return ApiResponse<object>.FailureResponse("Match not found.", CompetitionErrorCodes.NotFound);
        if (actorId.HasValue && competition.CreatedBy != actorId
            && !await _db.CompetitionJudges.AnyAsync(j => j.CompetitionId == competitionId && j.UserId == actorId, ct))
            return ApiResponse<object>.FailureResponse("Only the organizer or a judge of the competition may declare a forfeit.", CompetitionErrorCodes.Forbidden);
        if (competition.Status != "Ongoing" || match.Status is not ("Ready" or "Ongoing") || match.Participants.Count != 2)
            return ApiResponse<object>.FailureResponse("Only a match that is ready or being played can be forfeited.", CompetitionErrorCodes.Conflict);
        // A player left: only while the debate is still running (the last turn may have just ended it)
        if (requireRunningDebate && (match.Status != "Ongoing" || !match.DebateSessionId.HasValue
            || !await _db.DebateSessions.AnyAsync(s => s.DebateSessionId == match.DebateSessionId && s.Status == SessionStatus.InProgress, ct)))
            return ApiResponse<object>.FailureResponse("The debate is not being played any more.", CompetitionErrorCodes.Conflict);
        if (noShowAt.HasValue)
        {
            var state = await LoadCheckInStateAsync(competition, match, ct);
            bool forfeiterAbsent = side == "PRO" ? !state.ProReady && state.ConReady : !state.ConReady && state.ProReady;
            if (match.Status != "Ready" || state.Deadline == null || noShowAt.Value < state.Deadline.Value || !forfeiterAbsent)
                return ApiResponse<object>.FailureResponse("The no-show rule no longer applies to this match.", CompetitionErrorCodes.Conflict);
        }

        var winner = match.Participants.Single(p => p.Side != side);
        foreach (var participant in match.Participants)
        {
            participant.FinalScore = null;
            participant.IsWinner = participant.MatchParticipantId == winner.MatchParticipantId;
        }
        if (match.DebateSessionId.HasValue)
        {
            var session = await _db.DebateSessions.SingleOrDefaultAsync(s => s.DebateSessionId == match.DebateSessionId, ct);
            if (session != null && session.Status is SessionStatus.Waiting or SessionStatus.InProgress)
            {
                session.Status = SessionStatus.Cancelled;
                session.EndTime = DateTime.UtcNow;
            }
        }
        var decisionReason = actorId.HasValue
            ? reason!.Trim()
            : automaticReason ?? $"No-show: {side} did not check in within {competition.ForfeitAfterMinutes} minutes of the scheduled time.";
        var completion = await CompleteMatchAsync(competition, match, winner, "FORFEIT", decisionReason, actorId, ct);
        if (completion != null) return completion;
        await tx.CommitAsync(ct);
        await NotifyStatusAsync(competitionId, match, ct);
        await NotifyResultAsync(competition, match, forfeit: true, ct);

        await NotifyAsync("CompetitionMatchForfeited", new
        {
            competitionId, matchId, forfeitSide = side, winnerUserId = winner.UserId, winnerTeamId = winner.TeamId,
            automatic = !actorId.HasValue, reason = decisionReason,
        }, await CompetitionStaff.MatchUserIdsAsync(_db, matchId, ct), competitionId, ct);
        return ApiResponse<object>.SuccessResponse(new { match.CompetitionMatchId, forfeitSide = side, match.WinnerUserId, match.WinnerTeamId }, "Forfeit recorded.");
    }

    /// <summary>
    /// A player left the room of a debate that is running (Leave, or disconnected past the hub's grace period):
    /// their side forfeits, the other side wins and moves on, and the debate is cancelled. For a TEAM match one
    /// member leaving forfeits the team. Conflict when the debate is not running (not started yet, or already over).
    /// </summary>
    public async Task<ApiResponse<object>> ForfeitLeavingPlayerAsync(int debateSessionId, int userId, CancellationToken ct = default)
    {
        var match = await _db.CompetitionMatches.AsNoTracking()
            .Include(m => m.Participants).ThenInclude(p => p.Team).ThenInclude(t => t!.TeamMembers)
            .SingleOrDefaultAsync(m => m.DebateSessionId == debateSessionId, ct);
        if (match == null)
            return ApiResponse<object>.FailureResponse("This debate is not a competition match.", CompetitionErrorCodes.NotFound);
        if (match.Status != "Ongoing")
            return ApiResponse<object>.FailureResponse("The match is not being played.", CompetitionErrorCodes.Conflict);
        var mine = match.Participants.FirstOrDefault(p => p.TeamId.HasValue
            ? p.Team != null && (p.Team.CaptainUserId == userId || p.Team.TeamMembers.Any(m => m.UserId == userId))
            : p.UserId == userId);
        if (mine == null)
            return ApiResponse<object>.FailureResponse("You do not play in this match.", CompetitionErrorCodes.Forbidden);
        var name = await _db.Users.Where(u => u.UserId == userId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
        return await ForfeitCoreAsync(match.CompetitionId, match.CompetitionMatchId, null, mine.Side, null, null, ct,
            $"Left the debate: {name ?? $"user {userId}"} ({mine.Side}) left the room while the match was being played.",
            requireRunningDebate: true);
    }

    /// <summary>
    /// The no-show rule, run every minute: a ready, scheduled match whose deadline (scheduled time + the
    /// competition's ForfeitAfterMinutes) has passed with exactly one side checked in is won by that side.
    /// Both absent: nothing happens, a judge decides (manual forfeit). Returns how many matches were decided.
    /// </summary>
    public async Task<int> ProcessNoShowsAsync(DateTime now, CancellationToken ct = default)
    {
        var candidates = await _db.CompetitionMatches.AsNoTracking()
            .Where(m => m.Status == "Ready" && m.ScheduledAt != null && m.Competition.Status == "Ongoing")
            .Select(m => new { m.CompetitionId, m.CompetitionMatchId, m.ScheduledAt, m.Competition.ForfeitAfterMinutes })
            .ToListAsync(ct);
        var decided = 0;
        foreach (var c in candidates.Where(c => c.ScheduledAt!.Value.AddMinutes(c.ForfeitAfterMinutes) <= now))
        {
            var competition = await _db.Competitions.AsNoTracking().SingleAsync(x => x.CompetitionId == c.CompetitionId, ct);
            var match = await _db.CompetitionMatches.AsNoTracking().Include(m => m.Participants)
                .SingleAsync(m => m.CompetitionMatchId == c.CompetitionMatchId, ct);
            if (match.Participants.Count != 2) continue;
            var state = await LoadCheckInStateAsync(competition, match, ct);
            if (state.ProReady == state.ConReady) continue; // both here (judge starts it) or both absent (judge decides)
            var result = await ForfeitCoreAsync(c.CompetitionId, c.CompetitionMatchId, null, state.ProReady ? "CON" : "PRO", null, now, ct);
            _db.ChangeTracker.Clear();
            if (result.Success) decided++;
        }
        return decided;
    }

    /// <summary>Check-in view of one match, used by the bracket, the organiser queue and "my competitions".</summary>
    public async Task<MatchCheckInResponse?> GetCheckInAsync(int competitionId, int matchId, CancellationToken ct = default)
    {
        var competition = await _db.Competitions.AsNoTracking().SingleOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
        var match = await _db.CompetitionMatches.AsNoTracking().Include(m => m.Participants)
            .SingleOrDefaultAsync(m => m.CompetitionMatchId == matchId && m.CompetitionId == competitionId, ct);
        if (competition == null || match == null) return null;
        var state = await LoadCheckInStateAsync(competition, match, ct);
        return new MatchCheckInResponse(matchId, null, state.ProReady, state.ConReady, state.OpensAt, state.Deadline, state.ReadyUserIds, state.TotalPlayers);
    }

    /// <summary>"CompetitionMatchStatusChanged" for a decided match and for the next one (its new player / Ready).</summary>
    private async Task NotifyStatusAsync(int competitionId, CompetitionMatch match, CancellationToken ct)
    {
        foreach (var id in new[] { match.CompetitionMatchId, match.NextMatchId ?? 0 }.Where(x => x > 0))
        {
            var m = await _db.CompetitionMatches.AsNoTracking().SingleAsync(x => x.CompetitionMatchId == id, ct);
            await NotifyAsync("CompetitionMatchStatusChanged", new
            {
                competitionId, matchId = m.CompetitionMatchId, debateSessionId = m.DebateSessionId, status = m.Status,
                evaluationStatus = m.EvaluationStatus, winnerUserId = m.WinnerUserId, winnerTeamId = m.WinnerTeamId,
            }, await CompetitionStaff.MatchUserIdsAsync(_db, id, ct), competitionId, ct);
        }
    }

    /// <summary>The bell: each side of a decided match learns whether it won (after the commit).</summary>
    private async Task NotifyResultAsync(SystemService.DAL.Entities.Competition.Competition competition, CompetitionMatch match, bool forfeit, CancellationToken ct)
    {
        if (_notifications == null) return;
        bool isFinal = !match.NextMatchId.HasValue;
        try
        {
            foreach (var side in match.Participants)
            {
                var userIds = new List<int>();
                if (side.UserId.HasValue) userIds.Add(side.UserId.Value);
                if (side.TeamId.HasValue)
                {
                    userIds.AddRange(await _db.CompetitionTeams.Where(t => t.TeamId == side.TeamId).Select(t => t.CaptainUserId).ToListAsync(CancellationToken.None));
                    userIds.AddRange(await _db.CompetitionTeamMembers.Where(m => m.TeamId == side.TeamId).Select(m => m.UserId).ToListAsync(CancellationToken.None));
                }
                await _notifications.NotifyAsync(userIds,
                    Notices.MatchResult(competition.CompetitionId, match.CompetitionMatchId, competition.Title, side.IsWinner, forfeit, isFinal), ct);
            }

            if (isFinal && string.Equals(competition.Status, "Completed", StringComparison.OrdinalIgnoreCase) && competition.CreatedBy > 0)
            {
                await _notifications.NotifyAsync(
                    competition.CreatedBy,
                    Notices.CompetitionCertificatesReady(competition.CompetitionId, competition.Title),
                    ct);
            }
            if (isFinal && string.Equals(competition.Status, "Completed", StringComparison.OrdinalIgnoreCase) && _notifier != null)
            {
                await _notifier.NotifyCompetitionListChangedAsync(competition.CompetitionId, "completed", "Completed", ct);
                await _notifier.NotifyCompetitionUpdatedAsync(competition.CompetitionId, "status", new { status = "Completed" }, ct);
            }
        }
        catch (Exception)
        {
            // Best effort: the result is committed whatever happens to its notification
        }
    }

    private async Task NotifyAsync(string eventName, object payload, IEnumerable<int> players, int competitionId, CancellationToken ct)
    {
        if (_notifier == null) return;
        var staff = await _db.CompetitionJudges.Where(j => j.CompetitionId == competitionId).Select(j => j.UserId).ToListAsync(ct);
        var owner = await _db.Competitions.Where(c => c.CompetitionId == competitionId).Select(c => c.CreatedBy).ToListAsync(ct);
        await _notifier.NotifyMatchEventAsync(eventName, payload, players.Concat(staff).Concat(owner).Distinct().ToList(), ct);
    }

    public static List<int> SeedSlots(int size)
    {
        var slots = new List<int> { 1, 2 };
        while (slots.Count < size)
        {
            var nextSize = slots.Count * 2 + 1;
            slots = slots.SelectMany(seed => new[] { seed, nextSize - seed }).ToList();
        }
        return slots;
    }

    /// <param name="preview">No bracket yet: true returns the preview tree (IsPreview), false the empty bracket (no rounds).</param>
    public async Task<ApiResponse<BracketResponse>> GetBracketAsync(int competitionId, CancellationToken ct = default, int? actorId = null, bool preview = false)
    {
        var competition = await _db.Competitions.AsNoTracking().SingleOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
        if (competition == null)
            return ApiResponse<BracketResponse>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound);
        if (!await CanViewCompetitionAsync(competition, actorId, ct))
            return ApiResponse<BracketResponse>.FailureResponse("You do not have permission to view this competition.", CompetitionErrorCodes.Forbidden);
        var rounds = await _db.CompetitionRounds.AsNoTracking().Where(r => r.CompetitionId == competitionId)
            .Include(r => r.Matches).ThenInclude(m => m.Participants)
            .Include(r => r.Matches).ThenInclude(m => m.DebateSession)
            .OrderBy(r => r.RoundNumber).ToListAsync(ct);
        if (rounds.Count == 0)
            return ApiResponse<BracketResponse>.SuccessResponse(preview && competition.Status is "Draft" or "OpenRegistration" or "RegistrationClosed"
                ? await BuildPreviewAsync(competition, ct)
                : new BracketResponse(competitionId, Array.Empty<RoundResponse>(), null, null,
                    CompetitionType: competition.CompetitionType, CompetitionStatus: competition.Status));

        var participants = rounds.SelectMany(r => r.Matches).SelectMany(m => m.Participants).ToList();
        var entrants = await LoadEntrantsAsync(
            participants.Where(p => p.UserId.HasValue && !p.TeamId.HasValue).Select(p => p.UserId!.Value).Distinct().ToList(),
            participants.Where(p => p.TeamId.HasValue).Select(p => p.TeamId!.Value).Distinct().ToList(), ct);

        BracketEntrantResponse? EntrantOf(int? userId, int? teamId, int? seed)
        {
            var key = teamId.HasValue ? $"T{teamId}" : userId.HasValue ? $"U{userId}" : null;
            return key != null && entrants.TryGetValue(key, out var entrant) ? entrant with { Seed = seed ?? entrant.Seed } : null;
        }

        BracketSlotResponse Slot(CompetitionMatch match, int roundNumber, string side)
        {
            var participant = match.Participants.FirstOrDefault(p => p.Side == side);
            if (participant != null)
                return new BracketSlotResponse("Entrant", participant.SeedNumber,
                    EntrantOf(participant.UserId, participant.TeamId, participant.SeedNumber), participant.FinalScore, participant.IsWinner);
            return new BracketSlotResponse(roundNumber == 1 && match.Status == "Bye" ? "Bye" : "TBD", null, null, null, false);
        }

        var final = rounds.LastOrDefault()?.Matches.SingleOrDefault();
        var champion = final?.Status == "Completed" ? EntrantOf(final.WinnerUserId, final.WinnerTeamId, null) : null;
        var checkIns = new Dictionary<int, MatchCheckInResponse>();
        foreach (var m in rounds.SelectMany(r => r.Matches).Where(m => m.Status == "Ready" && m.Participants.Count == 2))
            checkIns[m.CompetitionMatchId] = (await GetCheckInAsync(competitionId, m.CompetitionMatchId, ct))!;
        var firstRound = rounds[0].Matches.SelectMany(m => m.Participants).OrderBy(p => p.SeedNumber ?? int.MaxValue).ToList();

        return ApiResponse<BracketResponse>.SuccessResponse(new BracketResponse(competitionId,
            rounds.Select(r => new RoundResponse(r.RoundNumber, r.Status,
                r.Matches.OrderBy(m => m.BracketPosition).Select(m => new MatchResponse(m.CompetitionMatchId,
                    m.BracketPosition, m.NextMatchId, m.Status,
                    m.Participants.FirstOrDefault(p => p.Side == "PRO")?.UserId,
                    m.Participants.FirstOrDefault(p => p.Side == "PRO")?.TeamId,
                    m.Participants.FirstOrDefault(p => p.Side == "CON")?.UserId,
                    m.Participants.FirstOrDefault(p => p.Side == "CON")?.TeamId,
                    m.WinnerUserId, m.WinnerTeamId, m.DebateSessionId, m.DebateSession?.Status.ToString(), m.AssignedJudgeUserId,
                    Slot(m, r.RoundNumber, "PRO"), Slot(m, r.RoundNumber, "CON"), m.ScheduledAt,
                    checkIns.TryGetValue(m.CompetitionMatchId, out var ci) ? ci : null, m.DecisionType)).ToList(),
                r.RoundName)).ToList(),
            final?.Status == "Completed" ? final.WinnerUserId : null,
            final?.Status == "Completed" ? final.WinnerTeamId : null,
            IsPreview: false,
            CompetitionType: competition.CompetitionType,
            CompetitionStatus: competition.Status,
            BracketSize: rounds[0].Matches.Count * 2,
            EntrantCount: firstRound.Count,
            Champion: champion,
            Entrants: firstRound.Select(p => EntrantOf(p.UserId, p.TeamId, p.SeedNumber)).Where(e => e != null).Select(e => e!).ToList()));
    }

    /// <summary>
    /// Before the draw: the tree the current approved entrants would get (same size, rounds and BYE seats as
    /// GenerateBracketAsync). Who sits where is only decided by the draw, so round-1 seats are "Draw" or "Bye".
    /// </summary>
    private async Task<BracketResponse> BuildPreviewAsync(SystemService.DAL.Entities.Competition.Competition competition, CancellationToken ct)
    {
        List<BracketEntrantResponse> entrants;
        if (competition.CompetitionType == "TEAM")
        {
            var teamIds = await _db.CompetitionTeams.AsNoTracking()
                .Where(t => t.CompetitionId == competition.CompetitionId && t.Status == "Active")
                .OrderBy(t => t.CreatedAt).Select(t => t.TeamId).ToListAsync(ct);
            var lookup = await LoadEntrantsAsync(new List<int>(), teamIds, ct);
            entrants = teamIds.Where(id => lookup.ContainsKey($"T{id}")).Select(id => lookup[$"T{id}"]).ToList();
        }
        else
        {
            var userIds = await _db.CompetitionRegistrations.AsNoTracking()
                .Where(r => r.CompetitionId == competition.CompetitionId && r.Status == "Approved" && r.User.IsActive)
                .OrderBy(r => r.RegisteredAt).Select(r => r.UserId).ToListAsync(ct);
            var lookup = await LoadEntrantsAsync(userIds, new List<int>(), ct);
            entrants = userIds.Where(id => lookup.ContainsKey($"U{id}")).Select(id => lookup[$"U{id}"]).ToList();
        }

        var size = 2;
        while (size < entrants.Count) size *= 2;
        var seeds = SeedSlots(size);
        var rounds = new List<RoundResponse>();
        for (int matchCount = size / 2, number = 1; matchCount > 0; matchCount /= 2, number++)
        {
            var round = number;
            var matches = Enumerable.Range(1, matchCount).Select(position =>
            {
                BracketSlotResponse Seat(int slotIndex)
                {
                    if (round != 1) return new BracketSlotResponse("TBD", null, null, null, false);
                    var seed = seeds[slotIndex];
                    return seed > entrants.Count
                        ? new BracketSlotResponse("Bye", null, null, null, false)
                        : new BracketSlotResponse("Draw", seed, null, null, false);
                }
                return new MatchResponse(0, position, null, "Preview", null, null, null, null, null, null,
                    Pro: Seat((position - 1) * 2), Con: Seat((position - 1) * 2 + 1));
            }).ToList();
            rounds.Add(new RoundResponse(number, "Pending", matches, matchCount == 1 ? "Final" : $"Round {number}"));
        }

        return new BracketResponse(competition.CompetitionId, rounds, null, null,
            IsPreview: true,
            CompetitionType: competition.CompetitionType,
            CompetitionStatus: competition.Status,
            BracketSize: size,
            EntrantCount: entrants.Count,
            Entrants: entrants);
    }

    /// <summary>Display data keyed "U{userId}" (player) or "T{teamId}" (team: captain first, then the members).</summary>
    private async Task<Dictionary<string, BracketEntrantResponse>> LoadEntrantsAsync(List<int> userIds, List<int> teamIds, CancellationToken ct)
    {
        var result = new Dictionary<string, BracketEntrantResponse>();
        if (userIds.Count > 0)
        {
            var users = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.UserId))
                .Select(u => new { u.UserId, u.FullName, u.AvatarUrl }).ToListAsync(ct);
            foreach (var u in users)
                result[$"U{u.UserId}"] = new BracketEntrantResponse(u.UserId, null, u.FullName, u.AvatarUrl, null,
                    new[] { new MatchMemberResponse(u.UserId, u.FullName) });
        }
        if (teamIds.Count > 0)
        {
            var teams = await _db.CompetitionTeams.AsNoTracking().Where(t => teamIds.Contains(t.TeamId))
                .Include(t => t.Captain).Include(t => t.TeamMembers).ThenInclude(m => m.User)
                .ToListAsync(ct);
            foreach (var t in teams)
            {
                var members = new[] { t.Captain }.Concat(t.TeamMembers.Select(m => m.User))
                    .Where(u => u != null).GroupBy(u => u!.UserId).Select(g => g.First()!)
                    .OrderBy(u => u.UserId == t.CaptainUserId ? 0 : 1).ThenBy(u => u.UserId)
                    .Select(u => new MatchMemberResponse(u.UserId, u.FullName)).ToList();
                result[$"T{t.TeamId}"] = new BracketEntrantResponse(null, t.TeamId, t.TeamName, null, null, members);
            }
        }
        return result;
    }

    public async Task<ApiResponse<MatchDetailResponse>> GetMatchDetailAsync(int competitionId, int matchId, int? actorId, CancellationToken ct = default)
    {
        var match = await _db.CompetitionMatches.AsNoTracking()
            .Include(m => m.Competition)
            .Include(m => m.Round)
            .Include(m => m.DebateSession).ThenInclude(s => s!.Topic)
            .Include(m => m.Participants).ThenInclude(p => p.User)
            .Include(m => m.Participants).ThenInclude(p => p.Team).ThenInclude(t => t!.Captain)
            .Include(m => m.Participants).ThenInclude(p => p.Team).ThenInclude(t => t!.TeamMembers).ThenInclude(tm => tm.User)
            .SingleOrDefaultAsync(m => m.CompetitionMatchId == matchId && m.CompetitionId == competitionId, ct);
        if (match == null)
            return ApiResponse<MatchDetailResponse>.FailureResponse("Match not found.", CompetitionErrorCodes.NotFound);
        if (!await CanViewCompetitionAsync(match.Competition, actorId, ct))
            return ApiResponse<MatchDetailResponse>.FailureResponse("You do not have permission to view this competition.", CompetitionErrorCodes.Forbidden);

        // Before the reveal (debate prepared, not started) only the organizer, the judges and the admins see the topic
        bool topicHidden = match.DebateSession?.Status == SessionStatus.Waiting && !await IsStaffOrAdminAsync(match.Competition, actorId, ct);

        return ApiResponse<MatchDetailResponse>.SuccessResponse(new MatchDetailResponse(
            match.CompetitionMatchId,
            match.CompetitionRoundId,
            match.Round.RoundNumber,
            match.BracketPosition,
            match.NextMatchId,
            match.Status,
            match.DebateSession?.Topic == null || topicHidden ? null : new MatchTopicResponse(match.DebateSession.Topic.TopicId, match.DebateSession.Topic.Title),
            match.DebateSession == null ? null : new MatchDebateSessionResponse(match.DebateSessionId!.Value, match.DebateSession.Status.ToString()),
            MapMatchSide(match.Participants.SingleOrDefault(p => p.Side == "PRO")),
            MapMatchSide(match.Participants.SingleOrDefault(p => p.Side == "CON")),
            match.WinnerUserId,
            match.WinnerTeamId,
            match.ScheduledAt,
            topicHidden,
            TimingOf(match.Competition, match)));
    }

    private static bool IsTimingLocked(CompetitionMatch match, DebateSession? session)
        => match.Status != "Scheduled" && match.Status != "Ready"
           || session != null && session.Status != SessionStatus.Waiting && session.Status != SessionStatus.Cancelled;

    private static MatchTimingResponse TimingOf(SystemService.DAL.Entities.Competition.Competition competition, CompetitionMatch match)
        => new(match.CompetitionMatchId, match.PrepSeconds, match.TurnSeconds,
            match.PrepSeconds ?? competition.MatchPrepSeconds, match.TurnSeconds ?? competition.MatchTurnSeconds,
            IsTimingLocked(match, match.DebateSession),
            match.TurnPrepSeconds, match.TurnPrepSeconds ?? competition.MatchTurnPrepSeconds);

    private async Task<bool> IsStaffOrAdminAsync(SystemService.DAL.Entities.Competition.Competition competition, int? actorId, CancellationToken ct)
    {
        if (!actorId.HasValue) return false;
        if (competition.CreatedBy == actorId.Value) return true;
        if (await _db.CompetitionJudges.AnyAsync(j => j.CompetitionId == competition.CompetitionId && j.UserId == actorId.Value, ct)) return true;
        return await _db.UserRoles.AnyAsync(ur => ur.UserId == actorId.Value && ur.Role.RoleName == "Admin", ct);
    }

    public async Task<ApiResponse<MatchTimingResponse>> SetMatchTimingAsync(int competitionId, int matchId, int actorId, int? prepSeconds, int? turnSeconds,
        int? turnPrepSeconds = null, CancellationToken ct = default)
    {
        if (await CompetitionStaff.IsBlockedAsync(_db, competitionId, ct))
            return ApiResponse<MatchTimingResponse>.FailureResponse(CompetitionStaff.BlockedMessage, CompetitionErrorCodes.Conflict);
        if (CompetitionStaff.ValidateTiming(prepSeconds, turnSeconds, turnPrepSeconds) is { } invalid)
            return ApiResponse<MatchTimingResponse>.FailureResponse(invalid, CompetitionErrorCodes.BadRequest);

        var competition = await _db.Competitions.SingleOrDefaultAsync(c => c.CompetitionId == competitionId, ct);
        if (competition == null) return ApiResponse<MatchTimingResponse>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound);
        if (competition.CreatedBy != actorId
            && !await _db.CompetitionJudges.AnyAsync(j => j.CompetitionId == competitionId && j.UserId == actorId, ct))
            return ApiResponse<MatchTimingResponse>.FailureResponse("Only the organizer or a judge of the competition may set the match timing.", CompetitionErrorCodes.Forbidden);
        var match = await _db.CompetitionMatches.Include(m => m.DebateSession)
            .SingleOrDefaultAsync(m => m.CompetitionMatchId == matchId && m.CompetitionId == competitionId, ct);
        if (match == null) return ApiResponse<MatchTimingResponse>.FailureResponse("Match not found.", CompetitionErrorCodes.NotFound);
        if (IsTimingLocked(match, match.DebateSession))
            return ApiResponse<MatchTimingResponse>.FailureResponse("The timing is locked: the topic of this match has been revealed or the match is over.", CompetitionErrorCodes.Conflict);

        match.PrepSeconds = prepSeconds;
        match.TurnSeconds = turnSeconds;
        match.TurnPrepSeconds = turnPrepSeconds;
        match.UpdatedAt = DateTime.UtcNow;
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApiResponse<MatchTimingResponse>.FailureResponse("The match changed meanwhile (its topic may have been revealed). Reload and try again.", CompetitionErrorCodes.Conflict);
        }
        var timing = TimingOf(competition, match);
        await NotifyAsync("CompetitionMatchTimingChanged", new
        {
            competitionId, matchId, prepSeconds = timing.EffectivePrepSeconds, turnSeconds = timing.EffectiveTurnSeconds,
            turnPrepSeconds = timing.EffectiveTurnPrepSeconds,
        }, await CompetitionStaff.MatchUserIdsAsync(_db, matchId, ct), competitionId, ct);
        return ApiResponse<MatchTimingResponse>.SuccessResponse(timing, "Match timing updated.");
    }

    private static MatchSideResponse? MapMatchSide(MatchParticipant? participant)
    {
        if (participant == null) return null;
        if (participant.Team != null)
        {
            var teamMembers = new[] { participant.Team.Captain }
                .Concat(participant.Team.TeamMembers.Select(member => member.User))
                .Where(user => user != null)
                .GroupBy(user => user!.UserId)
                .Select(group => group.First()!)
                .OrderBy(user => user.UserId)
                .Select(user => new MatchMemberResponse(user.UserId, user.FullName))
                .ToList();
            return new MatchSideResponse(participant.Side, null, null, participant.TeamId, participant.Team.TeamName, teamMembers);
        }
        var user = participant.User;
        var individualMembers = user == null ? Array.Empty<MatchMemberResponse>() : new[] { new MatchMemberResponse(user.UserId, user.FullName) };
        return new MatchSideResponse(participant.Side, participant.UserId, user?.FullName, null, null, individualMembers);
    }

    private async Task<bool> CanViewCompetitionAsync(SystemService.DAL.Entities.Competition.Competition competition, int? actorId, CancellationToken ct)
    {
        if (competition.IsPublic) return true;
        if (!actorId.HasValue) return false;
        if (competition.CreatedBy == actorId.Value) return true;
        if (await _db.CompetitionRegistrations.AnyAsync(r => r.CompetitionId == competition.CompetitionId && r.UserId == actorId.Value && r.Status == "Approved", ct))
            return true;
        return await _db.CompetitionTeams.AnyAsync(t => t.CompetitionId == competition.CompetitionId && t.Status == "Active"
            && (t.CaptainUserId == actorId.Value || t.TeamMembers.Any(member => member.UserId == actorId.Value)), ct);
    }

    public async Task<ApiResponse<object>> AssignJudgeAsync(int competitionId, int matchId, int actorId, int judgeUserId, CancellationToken ct = default)
    {
        if (await CompetitionStaff.IsBlockedAsync(_db, competitionId, ct))
            return ApiResponse<object>.FailureResponse(CompetitionStaff.BlockedMessage, CompetitionErrorCodes.Conflict);

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var competition = await LockCompetitionAsync(competitionId, ct);
        if (competition == null) return ApiResponse<object>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound);
        if (competition.CreatedBy != actorId) return ApiResponse<object>.FailureResponse("Only the creator may assign a judge.", CompetitionErrorCodes.Forbidden);
        if (competition.Status is not ("RegistrationClosed" or "Ongoing"))
            return ApiResponse<object>.FailureResponse("Judge assignment is unavailable in this competition state.", CompetitionErrorCodes.Conflict);
        var match = await _db.CompetitionMatches.Include(m => m.Participants)
            .SingleOrDefaultAsync(m => m.CompetitionMatchId == matchId && m.CompetitionId == competitionId, ct);
        if (match == null) return ApiResponse<object>.FailureResponse("Match not found.", CompetitionErrorCodes.NotFound);
        // A judge can be changed until the result is official (also while the debate runs or awaits review)
        if (CompetitionStaff.ClosedMatchStatuses.Contains(match.Status)
            || await _db.JudgeScores.AnyAsync(s => s.CompetitionMatchId == matchId && s.ScoreSource == "JUDGE", ct))
            return ApiResponse<object>.FailureResponse("Judge assignment is closed for this match.", CompetitionErrorCodes.Conflict);
        if (match.Participants.Count != 2)
            return ApiResponse<object>.FailureResponse("Both opponents must be known before judge assignment.", CompetitionErrorCodes.Conflict);
        if (judgeUserId == competition.CreatedBy)
        {
            if (await IsMatchParticipantAsync(competition, match, judgeUserId, ct))
                return ApiResponse<object>.FailureResponse("Judge cannot score their own match.", CompetitionErrorCodes.Conflict);
            // Hand the match back to the creator
            match.AssignedJudgeUserId = null;
            match.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (_notifier != null)
                await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "judges", new { matchId, judgeUserId }, ct);
            return ApiResponse<object>.SuccessResponse(new { match.CompetitionMatchId, match.AssignedJudgeUserId });
        }
        if (!await CompetitionStaff.IsOrganizerAsync(_db, judgeUserId, ct))
            return ApiResponse<object>.FailureResponse("Judge must be an active organizer (Organizer or Lecturer role, or someone who has created a competition).", CompetitionErrorCodes.Conflict);
        var judgeUser = await _db.Users.AsNoTracking()
            .Where(u => u.UserId == judgeUserId)
            .Select(u => new { u.OrganizerVerificationStatus, u.CanJudgeMatches })
            .FirstOrDefaultAsync(ct);
        if (judgeUser != null && OrganizerVerificationStatuses.IsBlockedFromJudgingOverride(judgeUser.OrganizerVerificationStatus, judgeUser.CanJudgeMatches))
            return ApiResponse<object>.FailureResponse("Giám khảo được phân công cần có xác minh Bậc 2 (Thẩm quyền chấm điểm).", CompetitionErrorCodes.Conflict);
        if (await IsMatchParticipantAsync(competition, match, judgeUserId, ct)
            || await CompetitionStaff.IsCompetitorAsync(_db, competitionId, judgeUserId, ct))
            return ApiResponse<object>.FailureResponse("Judge cannot score their own match.", CompetitionErrorCodes.Conflict);
        if (!await _db.CompetitionJudges.AnyAsync(j => j.CompetitionId == competitionId && j.UserId == judgeUserId, ct))
            _db.CompetitionJudges.Add(new CompetitionJudge { CompetitionId = competitionId, UserId = judgeUserId });
        match.AssignedJudgeUserId = judgeUserId;
        match.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (_notifier != null)
            await _notifier.NotifyCompetitionUpdatedAsync(competitionId, "judges", new { matchId, judgeUserId }, ct);

        if (_notifications != null)
        {
            await _notifications.NotifyAsync(judgeUserId,
                Notices.CompetitionMatchJudgeAssigned(competitionId, matchId, competition.Title), ct);
        }

        return ApiResponse<object>.SuccessResponse(new { match.CompetitionMatchId, match.AssignedJudgeUserId });
    }

    private async Task<bool> IsMatchParticipantAsync(SystemService.DAL.Entities.Competition.Competition competition, CompetitionMatch match, int userId, CancellationToken ct)
    {
        if (competition.CompetitionType == "INDIVIDUAL") return match.Participants.Any(p => p.UserId == userId);
        var teamIds = match.Participants.Where(p => p.TeamId.HasValue).Select(p => p.TeamId!.Value).ToList();
        return await _db.CompetitionTeams.AnyAsync(t => teamIds.Contains(t.TeamId) && t.CaptainUserId == userId, ct)
            || await _db.CompetitionTeamMembers.AnyAsync(tm => teamIds.Contains(tm.TeamId) && tm.UserId == userId, ct);
    }

    public async Task<ApiResponse<MatchReviewResponse>> GetReviewAsync(int competitionId, int matchId, int actorId, CancellationToken ct = default)
    {
        var match = await _db.CompetitionMatches.AsNoTracking()
            .Include(m => m.Participants)
                .ThenInclude(p => p.User)
            .Include(m => m.Participants)
                .ThenInclude(p => p.Team)
            .SingleOrDefaultAsync(m => m.CompetitionMatchId == matchId && m.CompetitionId == competitionId, ct);
        if (match == null) return ApiResponse<MatchReviewResponse>.FailureResponse("Match not found.", CompetitionErrorCodes.NotFound);
        var competition = await _db.Competitions.AsNoTracking().SingleAsync(c => c.CompetitionId == competitionId, ct);
        if (!CompetitionStaff.CanJudgeMatch(competition, match, actorId))
            return ApiResponse<MatchReviewResponse>.FailureResponse("Only the competition creator or the judge assigned to this match may review it.", CompetitionErrorCodes.Forbidden);
        var ai = match.DebateSessionId.HasValue
            ? await _db.AIJudgements.AsNoTracking().Where(j => j.DebateSessionId == match.DebateSessionId)
                .OrderByDescending(j => j.CreatedAt).FirstOrDefaultAsync(ct) : null;
        // This competition's weights (the organizer's percents), so the review shows what ACCEPT would decide with
        var criteria = await CompetitionScoringWeights.CriteriaForAsync(_db, competitionId, activeOnly: true, ct);

        var aiScores = await _db.JudgeScores.AsNoTracking()
            .Include(s => s.DebateRound)
            .Include(s => s.Criteria)
            .Include(s => s.Participant)
            .Where(s => s.CompetitionMatchId == matchId && s.ScoreSource == "AI")
            .OrderBy(s => s.DebateRound != null ? s.DebateRound.RoundNumber : 0)
            .ThenBy(s => s.Participant.Side)
            .ThenBy(s => s.CriteriaId)
            .ToListAsync(ct);

        var roundRubrics = aiScores.Select(s => new RoundRubricReviewDto(
            s.DebateRoundId ?? 0,
            s.DebateRound?.RoundNumber ?? 0,
            s.DebateRound?.RoundType.ToString().ToLowerInvariant() ?? "rebuttal",
            s.MatchParticipantId,
            s.Participant.Side,
            s.CriteriaId,
            s.Criteria?.CriterionCode ?? "",
            s.Criteria?.CriteriaName ?? "",
            s.Score,
            s.Feedback
        )).ToList();

        var response = new MatchReviewResponse(
            MatchId: matchId,
            Status: match.Status,
            AssignedJudgeUserId: match.AssignedJudgeUserId,
            DebateSessionId: match.DebateSessionId,
            AiSuggestedWinnerSide: ai?.SuggestedWinnerSide,
            AiScorePro: ai?.OverallScorePro,
            AiScoreCon: ai?.OverallScoreCon,
            Participants: match.Participants.OrderBy(p => p.Side).Select(p => new MatchParticipantReview(
                p.MatchParticipantId, p.Side, p.UserId, p.TeamId, p.FinalScore,
                p.User?.FullName, p.Team?.TeamName, p.IsWinner)).ToList(),
            Criteria: criteria.Select(c => new CriterionReview(c.CriteriaId, c.CriteriaName, c.MaxScore, c.Weight, c.CriterionCode)).ToList(),
            EvaluationStatus: match.EvaluationStatus ?? "Pending",
            EvaluationError: match.EvaluationError,
            AiSummary: ai?.Summary,
            AiOverallFeedback: ai?.OverallFeedback,
            AiConfidenceScore: ai?.ConfidenceScore,
            RoundRubrics: roundRubrics,
            DecisionType: match.DecisionType,
            DecisionReason: match.DecisionReason,
            FinalizedByUserId: match.FinalizedByUserId
        );
        var accept = AcceptTotalsOf(aiScores, criteria, ai, match.Participants);
        if (accept is var (acceptPro, acceptCon))
            response = response with
            {
                AcceptScorePro = acceptPro,
                AcceptScoreCon = acceptCon,
                AcceptTooClose = Math.Abs(acceptPro - acceptCon) <= CompetitionStaff.CloseScoreMargin,
            };

        return ApiResponse<MatchReviewResponse>.SuccessResponse(response);
    }

    /// <summary>
    /// The totals an ACCEPT would decide with, same formula as FinalizeMatchAsync: the AI rubric scores
    /// (Σ score × weight, rounded to 2 places), else the AI overall scores. Null without an AI result or both sides.
    /// </summary>
    private static (decimal Pro, decimal Con)? AcceptTotalsOf(IReadOnlyCollection<JudgeScore> aiScores,
        IReadOnlyList<DebateCriteria> criteria, AIJudgement? judgement, ICollection<MatchParticipant> participants)
    {
        var pro = participants.FirstOrDefault(p => p.Side == "PRO");
        var con = participants.FirstOrDefault(p => p.Side == "CON");
        if (pro == null || con == null) return null;
        if (aiScores.Count == 0)
            return judgement == null ? null : (judgement.OverallScorePro ?? 0m, judgement.OverallScoreCon ?? 0m);
        decimal Total(long participantId) => Math.Round(aiScores
            .Where(s => s.MatchParticipantId == participantId)
            .Sum(s => s.Score * (criteria.FirstOrDefault(c => c.CriteriaId == s.CriteriaId)?.Weight ?? 0m)), 2);
        return (Total(pro.MatchParticipantId), Total(con.MatchParticipantId));
    }

    /// <summary>The official result once the match is decided: scores by side, criterion and round, and the AI analysis.</summary>
    public async Task<ApiResponse<MatchResultResponse>> GetMatchResultAsync(int competitionId, int matchId, int? actorId, CancellationToken ct = default)
    {
        var match = await _db.CompetitionMatches.AsNoTracking()
            .Include(m => m.Competition)
            .Include(m => m.Round)
            .Include(m => m.DebateSession).ThenInclude(s => s!.Topic)
            .Include(m => m.Participants).ThenInclude(p => p.User)
            .Include(m => m.Participants).ThenInclude(p => p.Team).ThenInclude(t => t!.Captain)
            .Include(m => m.Participants).ThenInclude(p => p.Team).ThenInclude(t => t!.TeamMembers).ThenInclude(tm => tm.User)
            .SingleOrDefaultAsync(m => m.CompetitionMatchId == matchId && m.CompetitionId == competitionId, ct);
        if (match == null)
            return ApiResponse<MatchResultResponse>.FailureResponse("Match not found.", CompetitionErrorCodes.NotFound);
        bool isPlayer = actorId.HasValue && await IsMatchParticipantAsync(match.Competition, match, actorId.Value, ct);
        if (!isPlayer && !await CanViewCompetitionAsync(match.Competition, actorId, ct)
            && !(actorId.HasValue && (CompetitionStaff.CanJudgeMatch(match.Competition, match, actorId.Value)
                || await _db.CompetitionJudges.AnyAsync(j => j.CompetitionId == competitionId && j.UserId == actorId.Value, ct))))
            return ApiResponse<MatchResultResponse>.FailureResponse("You do not have permission to view this competition.", CompetitionErrorCodes.Forbidden);
        // Only an official result is published (until then the judge may still override the AI)
        if (match.Status != "Completed")
            return ApiResponse<MatchResultResponse>.FailureResponse("The result of this match has not been published yet.", CompetitionErrorCodes.Conflict);

        var criteria = await CompetitionScoringWeights.CriteriaForAsync(_db, competitionId, activeOnly: false, ct);
        var weightOf = criteria.ToDictionary(c => c.CriteriaId, c => c.Weight);
        var scoreRows = await _db.JudgeScores.AsNoTracking()
            .Include(s => s.Criteria)
            .Where(s => s.CompetitionMatchId == matchId)
            .ToListAsync(ct);
        // The official rubric: the judge's own scores when they gave any, otherwise the AI rubric they accepted
        string scoreSource = match.DecisionType == "FORFEIT" ? "NONE"
            : scoreRows.Any(s => s.ScoreSource == "JUDGE") ? "JUDGE"
            : scoreRows.Any(s => s.ScoreSource == "AI") ? "AI" : "NONE";
        var official = scoreSource == "NONE" ? new List<JudgeScore>() : scoreRows.Where(s => s.ScoreSource == scoreSource).ToList();

        var judgement = match.DebateSessionId.HasValue && match.DecisionType != "FORFEIT"
            ? await _db.AIJudgements.AsNoTracking().Where(j => j.DebateSessionId == match.DebateSessionId)
                .OrderByDescending(j => j.CreatedAt).FirstOrDefaultAsync(ct)
            : null;
        var analysis = ParseAiAnalysis(judgement?.RawResponseJson);
        var debateRounds = match.DebateSessionId.HasValue && official.Count > 0
            ? await _db.DebateRounds.AsNoTracking().Where(r => r.DebateSessionId == match.DebateSessionId)
                .OrderBy(r => r.RoundNumber).ToListAsync(ct)
            : new List<DebateRound>();

        var myTeamIds = isPlayer && match.Competition.CompetitionType != "INDIVIDUAL"
            ? match.Participants.Where(p => p.Team != null
                    && (p.Team.CaptainUserId == actorId || p.Team.TeamMembers.Any(m => m.UserId == actorId)))
                .Select(p => p.TeamId!.Value).ToHashSet()
            : new HashSet<int>();

        MatchResultSideResponse? Side(string side)
        {
            var participant = match.Participants.SingleOrDefault(p => p.Side == side);
            if (participant == null) return null;
            var info = MapMatchSide(participant)!;
            var mine = official.Where(s => s.MatchParticipantId == participant.MatchParticipantId).ToList();
            analysis.TryGetValue(side, out var ai);

            var totals = criteria.Where(c => mine.Any(s => s.CriteriaId == c.CriteriaId)).Select(c =>
            {
                var rows = mine.Where(s => s.CriteriaId == c.CriteriaId).ToList();
                decimal sum = rows.Sum(s => s.Score);
                return new CriterionTotalResponse(c.CriteriaId, c.CriterionCode, c.CriteriaName, sum,
                    c.MaxScore * rows.Count, c.Weight, Math.Round(sum * c.Weight, 2));
            }).ToList();

            var rounds = debateRounds.Where(r => mine.Any(s => s.DebateRoundId == r.RoundId)).Select(r =>
            {
                var stage = StageOf(r.RoundType);
                var aiRound = ai?.Rounds?.FirstOrDefault(x => string.Equals(x.Stage, stage, StringComparison.OrdinalIgnoreCase));
                var rows = mine.Where(s => s.DebateRoundId == r.RoundId).OrderBy(s => s.CriteriaId).ToList();
                return new RoundResultResponse(r.RoundId, r.RoundNumber, stage,
                    Math.Round(rows.Sum(s => s.Score * weightOf.GetValueOrDefault(s.CriteriaId, 1m)), 2),
                    rows.Select(s => new RoundCriterionScoreResponse(s.CriteriaId, s.Criteria?.CriterionCode,
                        s.Criteria?.CriteriaName ?? "", s.Score, s.Criteria?.MaxScore ?? 5m, s.Feedback)).ToList(),
                    aiRound?.RoundScore, aiRound?.ConsistencyNote,
                    aiRound?.Strengths ?? new List<string>(), aiRound?.Weaknesses ?? new List<string>(),
                    aiRound?.Suggestions ?? new List<string>());
            }).ToList();

            var session = ai?.Session;
            return new MatchResultSideResponse(side, participant.MatchParticipantId, participant.UserId, participant.TeamId,
                info.TeamName ?? info.DisplayName, info.Members, participant.FinalScore, participant.IsWinner,
                isPlayer && (participant.TeamId.HasValue ? myTeamIds.Contains(participant.TeamId.Value) : participant.UserId == actorId),
                totals, rounds,
                session == null ? null : new SideAnalysisResponse(session.OverallScore,
                    session.StageBreakdown ?? new Dictionary<string, decimal>(), session.SkippedStages ?? new List<string>(),
                    session.ProgressTrend, session.OverallStrengths ?? new List<string>(),
                    session.OverallWeaknesses ?? new List<string>(), session.OverallSuggestions ?? new List<string>()));
        }

        var winner = match.Participants.FirstOrDefault(p => p.IsWinner)
            ?? match.Participants.FirstOrDefault(p => match.WinnerTeamId.HasValue
                ? p.TeamId == match.WinnerTeamId
                : match.WinnerUserId.HasValue && p.UserId == match.WinnerUserId);
        var usedCriteria = criteria.Where(c => official.Any(s => s.CriteriaId == c.CriteriaId)).ToList();
        return ApiResponse<MatchResultResponse>.SuccessResponse(new MatchResultResponse(
            match.CompetitionMatchId,
            competitionId,
            match.Round.RoundNumber,
            match.Round.RoundName,
            match.Status,
            match.DecisionType,
            match.DecisionReason,
            match.CompletedAt,
            winner?.Side,
            scoreSource,
            match.DebateSessionId,
            match.DebateSession?.Topic == null ? null : new MatchTopicResponse(match.DebateSession.Topic.TopicId, match.DebateSession.Topic.Title),
            usedCriteria.Select(c => new CriterionReview(c.CriteriaId, c.CriteriaName, c.MaxScore, c.Weight, c.CriterionCode)).ToList(),
            Side("PRO"),
            Side("CON"),
            scoreSource == "AI" ? judgement?.Summary : null, // "Phe X thắng..." would contradict a judge who overrode the AI
            judgement?.OverallFeedback));
    }

    /// <summary>The stage the AI evaluator scored a round as (an ARGUMENT round counts as a rebuttal).</summary>
    private static string StageOf(RoundType type) => type switch
    {
        RoundType.OPENING => "opening",
        RoundType.CLOSING => "closing",
        _ => "rebuttal",
    };

    private sealed record SideAnalysis(SystemService.BLL.DTOs.AI.EvaluateSessionResponse? Session, List<SystemService.BLL.DTOs.AI.EvaluateRoundResponse>? Rounds);

    /// <summary>
    /// The AI's notes per side from AIJudgement.RawResponseJson ({ ProSession, ConSession, ProRounds, ConRounds }).
    /// Unreadable JSON gives no analysis instead of failing the result.
    /// </summary>
    private static Dictionary<string, SideAnalysis> ParseAiAnalysis(string? rawJson)
    {
        var result = new Dictionary<string, SideAnalysis>();
        if (string.IsNullOrWhiteSpace(rawJson)) return result;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return result;
            foreach (var (side, prefix) in new[] { ("PRO", "Pro"), ("CON", "Con") })
            {
                var session = root.TryGetProperty(prefix + "Session", out var s) && s.ValueKind == System.Text.Json.JsonValueKind.Object
                    ? System.Text.Json.JsonSerializer.Deserialize<SystemService.BLL.DTOs.AI.EvaluateSessionResponse>(s.GetRawText()) : null;
                var rounds = root.TryGetProperty(prefix + "Rounds", out var r) && r.ValueKind == System.Text.Json.JsonValueKind.Array
                    ? System.Text.Json.JsonSerializer.Deserialize<List<SystemService.BLL.DTOs.AI.EvaluateRoundResponse>>(r.GetRawText()) : null;
                if (session != null || rounds != null) result[side] = new SideAnalysis(session, rounds?.Where(x => x != null).ToList());
            }
        }
        catch (System.Text.Json.JsonException)
        {
            return new Dictionary<string, SideAnalysis>();
        }
        return result;
    }

    public async Task<ApiResponse<object>> FinalizeMatchAsync(int competitionId, int matchId, int actorId, FinalizeMatchRequest request, CancellationToken ct = default)
    {
        if (await CompetitionStaff.IsBlockedAsync(_db, competitionId, ct))
            return ApiResponse<object>.FailureResponse(CompetitionStaff.BlockedMessage, CompetitionErrorCodes.Conflict);

        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var competition = await LockCompetitionAsync(competitionId, ct);
        if (competition == null) return ApiResponse<object>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound);
        var match = await _db.CompetitionMatches.Include(m => m.Participants)
            .SingleOrDefaultAsync(m => m.CompetitionMatchId == matchId && m.CompetitionId == competitionId, ct);
        if (match == null) return ApiResponse<object>.FailureResponse("Match not found.", CompetitionErrorCodes.NotFound);
        if (!CompetitionStaff.CanJudgeMatch(competition, match, actorId))
            return ApiResponse<object>.FailureResponse("Only the competition creator or the judge assigned to this match may confirm the result.", CompetitionErrorCodes.Forbidden);
        if (competition.Status != "Ongoing" || match.Status != "Evaluating" || match.Participants.Count != 2 || !match.DebateSessionId.HasValue)
            return ApiResponse<object>.FailureResponse("Match is not ready for official review.", CompetitionErrorCodes.Conflict);
        if (await IsMatchParticipantAsync(competition, match, actorId, ct))
            return ApiResponse<object>.FailureResponse("Judge cannot score their own match.", CompetitionErrorCodes.Forbidden);
        if (!await _db.DebateSessions.AnyAsync(s => s.DebateSessionId == match.DebateSessionId && s.Status == SessionStatus.Completed, ct))
            return ApiResponse<object>.FailureResponse("Debate is not completed.", CompetitionErrorCodes.Conflict);

        var decisionType = (request?.DecisionType ?? "ACCEPT").Trim().ToUpperInvariant();
        if (decisionType != "ACCEPT" && decisionType != "OVERRIDE" && decisionType != "MANUAL_FINALIZE")
        {
            return ApiResponse<object>.FailureResponse("Invalid DecisionType. Must be ACCEPT, OVERRIDE, or MANUAL_FINALIZE.");
        }

        if (decisionType == "OVERRIDE" || decisionType == "MANUAL_FINALIZE")
        {
            var actorUser = await _db.Users.AsNoTracking()
                .Where(u => u.UserId == actorId)
                .Select(u => new { u.OrganizerVerificationStatus, u.CanJudgeMatches })
                .FirstOrDefaultAsync(ct);

            if (actorUser != null && OrganizerVerificationStatuses.IsBlockedFromJudgingOverride(actorUser.OrganizerVerificationStatus, actorUser.CanJudgeMatches))
            {
                return ApiResponse<object>.FailureWithCode(
                    "Tài khoản cần được Admin xác minh thẩm quyền chuyên môn Giám khảo (Bậc 2) mới có thể chấm điểm thủ công hoặc ghi đè điểm AI.",
                    "ORGANIZER_JUDGING_AUTHORITY_REQUIRED");
            }
        }

        // Prevent duplicate official judge scores
        if (await _db.JudgeScores.AnyAsync(s => s.CompetitionMatchId == matchId && s.ScoreSource == "JUDGE", ct))
            return ApiResponse<object>.FailureResponse("This match already has official scores.", CompetitionErrorCodes.Conflict);

        // Detached, with this competition's weights: totals use the organizer's percents (CompetitionScoringWeights)
        var criteria = await CompetitionScoringWeights.CriteriaForAsync(_db, competitionId, activeOnly: true, ct);
        if (criteria.Count == 0)
            return ApiResponse<object>.FailureResponse("No active criteria configured for evaluation.");

        var proParticipant = match.Participants.Single(p => p.Side == "PRO");
        var conParticipant = match.Participants.Single(p => p.Side == "CON");
        Dictionary<long, decimal> totals;

        if (decisionType == "ACCEPT")
        {
            if (match.EvaluationStatus != "Completed")
            {
                return ApiResponse<object>.FailureResponse($"Cannot ACCEPT AI evaluation because evaluation status is '{match.EvaluationStatus}'.", CompetitionErrorCodes.Conflict);
            }

            if ((request?.Scores != null && request.Scores.Count > 0) || (request?.LegacyScores != null && request.LegacyScores.Count > 0))
            {
                return ApiResponse<object>.FailureResponse("Scores must not be provided when DecisionType is ACCEPT.");
            }

            var aiScores = await _db.JudgeScores
                .Where(s => s.CompetitionMatchId == matchId && s.ScoreSource == "AI")
                .ToListAsync(ct);

            if (aiScores.Count == 0)
            {
                // Fallback to AIJudgement overall scores if per-round AI scores were not populated
                var judgement = await _db.AIJudgements
                    .Where(j => j.DebateSessionId == match.DebateSessionId)
                    .OrderByDescending(j => j.CreatedAt)
                    .FirstOrDefaultAsync(ct);

                if (judgement == null)
                {
                    return ApiResponse<object>.FailureResponse("AI evaluation is not yet available.", CompetitionErrorCodes.Conflict);
                }

                totals = new Dictionary<long, decimal>
                {
                    [proParticipant.MatchParticipantId] = judgement.OverallScorePro ?? 0m,
                    [conParticipant.MatchParticipantId] = judgement.OverallScoreCon ?? 0m
                };
            }
            else
            {
                if (aiScores.Any(s => s.Score < 1 || s.Score > 5
                    || !criteria.Any(c => c.CriteriaId == s.CriteriaId && s.Score <= c.MaxScore)))
                {
                    return ApiResponse<object>.FailureResponse("AI rubric scores must be within allowed range [1, 5].");
                }

                totals = match.Participants.ToDictionary(
                    p => p.MatchParticipantId,
                    p => Math.Round(aiScores
                        .Where(s => s.MatchParticipantId == p.MatchParticipantId)
                        .Sum(s => s.Score * criteria.Single(c => c.CriteriaId == s.CriteriaId).Weight), 2)
                );
            }
        }
        else if (decisionType == "OVERRIDE")
        {
            if (match.EvaluationStatus != "Completed")
            {
                return ApiResponse<object>.FailureResponse($"Cannot OVERRIDE AI evaluation because evaluation status is '{match.EvaluationStatus}'.", CompetitionErrorCodes.Conflict);
            }

            if (string.IsNullOrWhiteSpace(request?.DecisionReason))
            {
                return ApiResponse<object>.FailureResponse("DecisionReason is required for OVERRIDE.");
            }

            var validated = await ValidateAndInsertJudgeScoresAsync(matchId, actorId, match, criteria, request!, ct);
            if (validated.failure != null) return validated.failure;
            totals = validated.scores;
        }
        else // MANUAL_FINALIZE
        {
            if (match.EvaluationStatus != "Failed" && match.EvaluationStatus != "TimedOut")
            {
                return ApiResponse<object>.FailureResponse("MANUAL_FINALIZE is only allowed when AI evaluation has Failed or TimedOut.", CompetitionErrorCodes.Conflict);
            }

            if (string.IsNullOrWhiteSpace(request?.DecisionReason))
            {
                return ApiResponse<object>.FailureResponse("DecisionReason is required for MANUAL_FINALIZE.");
            }

            var validated = await ValidateAndInsertJudgeScoresAsync(matchId, actorId, match, criteria, request!, ct);
            if (validated.failure != null) return validated.failure;
            totals = validated.scores;
        }

        if (totals.Values.Any(v => v > 999.99m))
            return ApiResponse<object>.FailureResponse("Final score exceeds database precision.");

        var proScore = totals[proParticipant.MatchParticipantId];
        var conScore = totals[conParticipant.MatchParticipantId];

        // Too close to call (a tie within the margin): nothing is saved, the judge must score the match again
        if (Math.Abs(proScore - conScore) <= CompetitionStaff.CloseScoreMargin)
        {
            var rescoreWith = decisionType == "MANUAL_FINALIZE" ? "MANUAL_FINALIZE" : "OVERRIDE";
            return ApiResponse<object>.FailureResponse(
                $"Scores are too close to decide the match (a tie): PRO {proScore} vs CON {conScore}, difference at most "
                + $"{CompetitionStaff.CloseScoreMargin}. The judge must re-score the match via {rescoreWith} with a difference "
                + $"greater than {CompetitionStaff.CloseScoreMargin}.",
                CompetitionErrorCodes.ScoresTooClose);
        }

        var winner = proScore > conScore ? proParticipant : conParticipant;

        foreach (var participant in match.Participants)
        {
            participant.FinalScore = totals[participant.MatchParticipantId];
            participant.IsWinner = participant.MatchParticipantId == winner.MatchParticipantId;
        }

        var completion = await CompleteMatchAsync(competition, match, winner, decisionType, request?.DecisionReason?.Trim(), actorId, ct);
        if (completion != null) return completion;

        if (decisionType == "OVERRIDE")
        {
            var aiScoresForAudit = await _db.JudgeScores
                .AsNoTracking()
                .Where(s => s.CompetitionMatchId == matchId && s.ScoreSource == "AI")
                .ToListAsync(ct);

            decimal? aiProScore = null;
            decimal? aiConScore = null;
            if (aiScoresForAudit.Count > 0)
            {
                aiProScore = Math.Round(aiScoresForAudit
                    .Where(s => s.MatchParticipantId == proParticipant.MatchParticipantId)
                    .Sum(s => s.Score * criteria.Single(c => c.CriteriaId == s.CriteriaId).Weight), 2);
                aiConScore = Math.Round(aiScoresForAudit
                    .Where(s => s.MatchParticipantId == conParticipant.MatchParticipantId)
                    .Sum(s => s.Score * criteria.Single(c => c.CriteriaId == s.CriteriaId).Weight), 2);
            }
            else if (match.DebateSessionId.HasValue)
            {
                var judgement = await _db.AIJudgements
                    .AsNoTracking()
                    .Where(j => j.DebateSessionId == match.DebateSessionId.Value)
                    .OrderByDescending(j => j.CreatedAt)
                    .FirstOrDefaultAsync(ct);
                if (judgement != null)
                {
                    aiProScore = judgement.OverallScorePro;
                    aiConScore = judgement.OverallScoreCon;
                }
            }

            string? aiSuggestedWinnerSide = aiProScore.HasValue && aiConScore.HasValue
                ? (aiProScore.Value > aiConScore.Value ? "PRO" : aiConScore.Value > aiProScore.Value ? "CON" : "TIE")
                : null;

            var actorEmail = await _db.Users
                .AsNoTracking()
                .Where(u => u.UserId == actorId)
                .Select(u => u.Email)
                .FirstOrDefaultAsync(ct);

            var cleanReason = request?.DecisionReason?.Trim();
            _db.AuditLogs.Add(new AuditLog
            {
                ActorUserId = actorId,
                ActorEmail = actorEmail,
                ActorRole = competition.CreatedBy == actorId ? "Organizer" : "Judge",
                Action = "MATCH_RESULT_OVERRIDDEN",
                EntityType = "CompetitionMatch",
                EntityId = matchId.ToString(),
                Summary = $"Overrode match #{matchId} (Comp #{competitionId}): AI={aiSuggestedWinnerSide ?? "N/A"} -> Official={winner.Side} ({proScore} vs {conScore}). Reason: {cleanReason}",
                DetailsJson = JsonSerializer.Serialize(new
                {
                    competitionId,
                    matchId,
                    aiSuggestedWinnerSide,
                    aiProScore,
                    aiConScore,
                    officialWinnerSide = winner.Side,
                    officialProScore = proScore,
                    officialConScore = conScore,
                    decisionType,
                    reason = cleanReason
                }),
                CreatedAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        await NotifyStatusAsync(competitionId, match, ct);
        await NotifyResultAsync(competition, match, forfeit: false, ct);
        return ApiResponse<object>.SuccessResponse(new { match.CompetitionMatchId, match.WinnerUserId, match.WinnerTeamId });
    }

    /// <summary>
    /// The winner is known: records the decision, moves the winner into the next match (or completes the competition
    /// after the final) and closes rounds. Saves; the caller commits. Returns a failure, or null when done.
    /// </summary>
    private async Task<ApiResponse<object>?> CompleteMatchAsync(SystemService.DAL.Entities.Competition.Competition competition,
        CompetitionMatch match, MatchParticipant winner, string decisionType, string? reason, int? finalizedByUserId, CancellationToken ct)
    {
        match.WinnerUserId = winner.UserId;
        match.WinnerTeamId = winner.TeamId;
        match.DecisionType = decisionType;
        match.DecisionReason = reason;
        match.FinalizedByUserId = finalizedByUserId;
        match.Status = "Completed";
        match.CompletedAt = DateTime.UtcNow;
        match.UpdatedAt = match.CompletedAt;

        if (match.NextMatchId.HasValue)
        {
            var next = await _db.CompetitionMatches.Include(m => m.Participants)
                .SingleOrDefaultAsync(m => m.CompetitionMatchId == match.NextMatchId && m.CompetitionId == competition.CompetitionId, ct);
            var sourceRound = await _db.CompetitionRounds.SingleAsync(r => r.CompetitionRoundId == match.CompetitionRoundId, ct);
            var targetRound = next == null ? null : await _db.CompetitionRounds.SingleAsync(r => r.CompetitionRoundId == next.CompetitionRoundId, ct);
            if (next == null || targetRound?.RoundNumber != sourceRound.RoundNumber + 1
                || next.BracketPosition != (match.BracketPosition + 1) / 2
                || next.Status != "Scheduled"
                || next.Participants.Any(p => p.Side == (match.BracketPosition % 2 == 1 ? "PRO" : "CON")))
                return ApiResponse<object>.FailureResponse("Next match slot is invalid or occupied.", CompetitionErrorCodes.Conflict);
            next.Participants.Add(new MatchParticipant { Side = match.BracketPosition % 2 == 1 ? "PRO" : "CON",
                UserId = winner.UserId, TeamId = winner.TeamId, SeedNumber = winner.SeedNumber });
            if (next.Participants.Count == 2 && next.Status == "Scheduled") next.Status = "Ready";
            next.UpdatedAt = DateTime.UtcNow;
        }
        else
        {
            var finalRound = await _db.CompetitionRounds.MaxAsync(r => r.CompetitionId == competition.CompetitionId ? r.RoundNumber : 0, ct);
            var round = await _db.CompetitionRounds.SingleAsync(r => r.CompetitionRoundId == match.CompetitionRoundId, ct);
            if (round.RoundNumber != finalRound)
                return ApiResponse<object>.FailureResponse("Only the final match may determine the champion.", CompetitionErrorCodes.Conflict);
            if (await _db.CompetitionMatches.AnyAsync(m => m.CompetitionId == competition.CompetitionId
                && m.CompetitionMatchId != match.CompetitionMatchId && m.Status != "Completed" && m.Status != "Bye", ct)
                || await _db.CompetitionMatches.CountAsync(m => m.CompetitionRoundId == round.CompetitionRoundId, ct) != 1)
                return ApiResponse<object>.FailureResponse("All earlier matches must have official results before completion.", CompetitionErrorCodes.Conflict);
            competition.Status = "Completed";
            competition.CompletedAt = DateTime.UtcNow;
            competition.UpdatedAt = competition.CompletedAt;
        }
        await _db.SaveChangesAsync(ct);
        var matchRound = await _db.CompetitionRounds.SingleAsync(r => r.CompetitionRoundId == match.CompetitionRoundId, ct);
        if (!await _db.CompetitionMatches.AnyAsync(m => m.CompetitionRoundId == match.CompetitionRoundId
            && m.Status != "Completed" && m.Status != "Bye", ct))
            matchRound.Status = "Completed";
        if (match.NextMatchId.HasValue)
        {
            var nextRoundId = await _db.CompetitionMatches.Where(m => m.CompetitionMatchId == match.NextMatchId)
                .Select(m => m.CompetitionRoundId).SingleAsync(ct);
            var nextRound = await _db.CompetitionRounds.SingleAsync(r => r.CompetitionRoundId == nextRoundId, ct);
            if (nextRound.Status == "Pending" && await _db.CompetitionMatches.AnyAsync(m => m.CompetitionRoundId == nextRoundId && m.Status == "Ready", ct))
                nextRound.Status = "Ongoing";
        }
        await _db.SaveChangesAsync(ct);
        return null;
    }

    private async Task<(Dictionary<long, decimal> scores, ApiResponse<object>? failure)> ValidateAndInsertJudgeScoresAsync(
        int matchId,
        int actorId,
        CompetitionMatch match,
        List<DebateCriteria> criteria,
        FinalizeMatchRequest request,
        CancellationToken ct)
    {
        // Support both Phase 3 RoundScoreInput and legacy ScoreInput
        if (request.Scores != null && request.Scores.Count > 0)
        {
            var scores = request.Scores;
            var roundIds = match.DebateSessionId.HasValue
                ? await _db.DebateRounds.AsNoTracking()
                    .Where(r => r.DebateSessionId == match.DebateSessionId.Value)
                    .Select(r => r.RoundId)
                    .ToListAsync(ct)
                : new List<int>();
            var validRoundIds = roundIds.ToHashSet();
            var validParticipantIds = match.Participants.Select(p => p.MatchParticipantId).ToHashSet();
            var criteriaById = criteria.ToDictionary(c => c.CriteriaId);
            if (roundIds.Count == 0 || scores.Any(s => !s.RoundId.HasValue || !validRoundIds.Contains(s.RoundId.Value)))
            {
                return (new Dictionary<long, decimal>(), ApiResponse<object>.FailureResponse(
                    "Each score must reference a round belonging to this match's debate session.", CompetitionErrorCodes.BadRequest));
            }

            if (scores.Any(s => !validParticipantIds.Contains(s.MatchParticipantId)
                || !criteriaById.TryGetValue(s.CriteriaId, out var criterion)
                || s.Score != decimal.Round(s.Score, 2)
                || s.Score < 1 || s.Score > Math.Min(5.0m, criterion.MaxScore)))
            {
                return (new Dictionary<long, decimal>(), ApiResponse<object>.FailureResponse(
                    "Each score must reference a match participant and active criterion, and be within its allowed range [1, 5].", CompetitionErrorCodes.BadRequest));
            }

            var suppliedKeys = scores
                .Select(s => (RoundId: s.RoundId!.Value, s.MatchParticipantId, s.CriteriaId))
                .ToList();
            if (suppliedKeys.Count != suppliedKeys.Distinct().Count())
            {
                return (new Dictionary<long, decimal>(), ApiResponse<object>.FailureResponse(
                    "Duplicate rubric score combination found; provide exactly one score per round, participant, and active criterion.", CompetitionErrorCodes.BadRequest));
            }

            var expectedKeys = (from roundId in roundIds
                                from participantId in validParticipantIds
                                from criterionId in criteriaById.Keys
                                select (RoundId: roundId, MatchParticipantId: participantId, CriteriaId: criterionId))
                .ToHashSet();
            if (!expectedKeys.SetEquals(suppliedKeys))
            {
                return (new Dictionary<long, decimal>(), ApiResponse<object>.FailureResponse(
                    $"Rubric is incomplete: provide exactly one score for every round, participant, and active criterion ({expectedKeys.Count} combinations required).", CompetitionErrorCodes.BadRequest));
            }

            foreach (var input in scores)
            {
                _db.JudgeScores.Add(new JudgeScore
                {
                    CompetitionMatchId = matchId,
                    JudgeUserId = actorId,
                    MatchParticipantId = input.MatchParticipantId,
                    CriteriaId = input.CriteriaId,
                    DebateRoundId = input.RoundId,
                    ScoreSource = "JUDGE",
                    Score = input.Score,
                    Feedback = input.Feedback
                });
            }

            return (match.Participants.ToDictionary(
                p => p.MatchParticipantId,
                p => Math.Round(scores.Where(s => s.MatchParticipantId == p.MatchParticipantId)
                    .Sum(s => s.Score * criteriaById[s.CriteriaId].Weight), 2)), null);
        }

        if (request.LegacyScores != null && request.LegacyScores.Count > 0)
        {
            var scores = request.LegacyScores;
            if (scores.Count != criteria.Count * 2
                || scores.GroupBy(s => (s.MatchParticipantId, s.CriteriaId)).Any(g => g.Count() != 1)
                || scores.Any(s => !match.Participants.Any(p => p.MatchParticipantId == s.MatchParticipantId)
                    || s.Score != decimal.Round(s.Score, 2)
                    || !criteria.Any(c => c.CriteriaId == s.CriteriaId && s.Score >= 0 && s.Score <= c.MaxScore)))
            {
                return (new Dictionary<long, decimal>(), ApiResponse<object>.FailureResponse("Scores must cover each active criterion for both sides within its allowed range.", CompetitionErrorCodes.BadRequest));
            }

            foreach (var input in scores)
            {
                _db.JudgeScores.Add(new JudgeScore
                {
                    CompetitionMatchId = matchId,
                    JudgeUserId = actorId,
                    MatchParticipantId = input.MatchParticipantId,
                    CriteriaId = input.CriteriaId,
                    DebateRoundId = null,
                    ScoreSource = "JUDGE",
                    Score = input.Score,
                    Feedback = input.Feedback
                });
            }

            return (match.Participants.ToDictionary(
                p => p.MatchParticipantId,
                p => Math.Round(scores.Where(s => s.MatchParticipantId == p.MatchParticipantId)
                    .Sum(s => s.Score * criteria.Single(c => c.CriteriaId == s.CriteriaId).Weight), 2)), null);
        }

        return (new Dictionary<long, decimal>(), ApiResponse<object>.FailureResponse("Scores are required when DecisionType is OVERRIDE or MANUAL_FINALIZE.", CompetitionErrorCodes.BadRequest));
    }
}
