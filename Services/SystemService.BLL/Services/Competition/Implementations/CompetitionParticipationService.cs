using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Participation;
using SystemService.BLL.DTOs.Competition.Tournament;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.BLL.Services.Competition.Implementations
{
    /// <summary>"My competitions" for a learner: the competitions they entered, now and in the past, with their matches.</summary>
    public sealed class CompetitionParticipationService : ICompetitionParticipationService
    {
        private static readonly string[] ActiveEntryStatuses = { "Pending", "Approved", "Active", "Forming" };
        private static readonly string[] PlayedMatchStatuses = { "Completed", "Bye" };
        private static readonly string[] UpcomingMatchStatuses = { "Scheduled", "Ready", "Ongoing", "Evaluating" };

        private readonly SystemDbContext _db;

        public CompetitionParticipationService(SystemDbContext db) => _db = db;

        public async Task<ApiResponse<List<MyCompetitionDto>>> GetMyCompetitionsAsync(int userId, MyCompetitionsQuery? query, CancellationToken ct = default)
        {
            var scope = (query?.Scope ?? "all").Trim().ToLowerInvariant();
            if (scope is not ("all" or "active" or "history"))
                return ApiResponse<List<MyCompetitionDto>>.FailureResponse("scope must be 'active', 'history' or 'all'.", CompetitionErrorCodes.BadRequest);

            var entries = new List<Entry>();

            var registrations = await _db.CompetitionRegistrations.AsNoTracking()
                .Include(r => r.Competition)
                .Where(r => r.UserId == userId && r.Competition.CompetitionType == "INDIVIDUAL")
                .ToListAsync(ct);
            entries.AddRange(registrations.Select(r => new Entry(r.Competition, r.Status, r.RegisteredAt, null)));

            var teams = await _db.CompetitionTeams.AsNoTracking()
                .Include(t => t.Competition)
                .Include(t => t.TeamMembers)
                .Where(t => t.CaptainUserId == userId || t.TeamMembers.Any(m => m.UserId == userId))
                .ToListAsync(ct);
            // One entry per competition: the team still in it, otherwise the latest one
            entries.AddRange(teams
                .GroupBy(t => t.CompetitionId)
                .Select(g => g.OrderByDescending(t => ActiveEntryStatuses.Contains(t.Status)).ThenByDescending(t => t.CreatedAt).First())
                .Select(t => new Entry(t.Competition, t.Status,
                    t.TeamMembers.FirstOrDefault(m => m.UserId == userId)?.JoinedAt ?? t.CreatedAt, t)));

            var competitionIds = entries.Select(e => e.Competition.CompetitionId).Distinct().ToList();
            var individualIds = entries.Where(e => e.Team == null).Select(e => e.Competition.CompetitionId).ToList();
            var teamIds = entries.Where(e => e.Team != null).Select(e => e.Team!.TeamId).ToList();

            var myParticipations = await _db.MatchParticipants.AsNoTrackingWithIdentityResolution() // participant -> match -> participants
                .Include(p => p.Match).ThenInclude(m => m.Round)
                .Include(p => p.Match).ThenInclude(m => m.Participants).ThenInclude(o => o.User)
                .Include(p => p.Match).ThenInclude(m => m.Participants).ThenInclude(o => o.Team)
                .Where(p => (p.UserId == userId && individualIds.Contains(p.Match.CompetitionId))
                    || (p.TeamId.HasValue && teamIds.Contains(p.TeamId.Value)))
                .ToListAsync(ct);

            var roundCounts = await _db.CompetitionRounds.AsNoTracking()
                .Where(r => competitionIds.Contains(r.CompetitionId))
                .GroupBy(r => r.CompetitionId)
                .Select(g => new { CompetitionId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.CompetitionId, x => x.Count, ct);

            var tournament = new CompetitionTournamentService(_db);
            var readyMatchIds = myParticipations.Where(p => p.Match.Status == "Ready" && p.Match.Participants.Count == 2)
                .Select(p => (p.Match.CompetitionId, p.Match.CompetitionMatchId)).Distinct().ToList();
            var checkIns = new Dictionary<int, MatchCheckInResponse?>();
            foreach (var (competitionId, matchId) in readyMatchIds)
                checkIns[matchId] = await tournament.GetCheckInAsync(competitionId, matchId, ct);
            var matchIds = readyMatchIds.Select(x => x.CompetitionMatchId).ToList();
            var mine = (await _db.CompetitionMatchCheckIns.AsNoTracking()
                .Where(c => c.UserId == userId && matchIds.Contains(c.CompetitionMatchId))
                .Select(c => c.CompetitionMatchId).ToListAsync(ct)).ToHashSet();
            var now = DateTime.UtcNow;

            var result = entries.Select(entry =>
            {
                var competition = entry.Competition;
                var matches = myParticipations
                    .Where(p => p.Match.CompetitionId == competition.CompetitionId
                        && (entry.Team == null ? p.UserId == userId : p.TeamId == entry.Team.TeamId))
                    .OrderBy(p => p.Match.Round.RoundNumber)
                    .Select(p => MapMatch(p, userId, entry.Team?.TeamId))
                    .ToList();
                foreach (var (row, _) in matches)
                {
                    if (!checkIns.TryGetValue(row.MatchId, out var checkIn) || checkIn == null) continue;
                    row.CheckIn = checkIn;
                    row.MyCheckedIn = mine.Contains(row.MatchId);
                    row.CanCheckIn = !row.MyCheckedIn && competition.Status == "Ongoing"
                        && (checkIn.OpensAt == null || now >= checkIn.OpensAt) && (checkIn.Deadline == null || now <= checkIn.Deadline);
                }

                var dto = new MyCompetitionDto
                {
                    CompetitionId = competition.CompetitionId,
                    Title = competition.Title,
                    ImageUrl = CompetitionImages.UrlOf(competition.CompetitionId, competition.ImageKey, competition.ImageUpdatedAt),
                    CompetitionType = competition.CompetitionType,
                    CompetitionStatus = competition.Status,
                    RegistrationEnd = competition.RegistrationEnd,
                    StartDate = competition.StartDate,
                    EndDate = competition.EndDate,
                    StartedAt = competition.StartedAt,
                    CompletedAt = competition.CompletedAt,
                    EntryStatus = entry.Status,
                    JoinedAt = entry.JoinedAt,
                    TeamId = entry.Team?.TeamId,
                    TeamName = entry.Team?.TeamName,
                    IsCaptain = entry.Team?.CaptainUserId == userId,
                    Matches = matches.Select(m => m.Dto).ToList(),
                    MatchesPlayed = matches.Count(m => m.Dto.Outcome is "Won" or "Lost"),
                    Wins = matches.Count(m => m.Dto.Outcome == "Won"),
                    Losses = matches.Count(m => m.Dto.Outcome == "Lost"),
                    ReachedRound = matches.Count == 0 ? 0 : matches.Max(m => m.Dto.RoundNumber),
                    TotalRounds = roundCounts.TryGetValue(competition.CompetitionId, out var rounds) ? rounds : 0,
                    CurrentMatch = matches.Select(m => m.Dto).FirstOrDefault(m => UpcomingMatchStatuses.Contains(m.Status)),
                    ImageUpdatedAt = competition.ImageUpdatedAt,
                };
                bool champion = matches.Any(m => m.IsFinal && m.Dto.Outcome is "Won" or "Bye" && PlayedMatchStatuses.Contains(m.Dto.Status));
                dto.Result = ResultOf(entry.Status, competition.Status, dto.Losses, champion);
                // Knocked out of a competition still under way: it stays with the active ones (follow the bracket) until it ends
                dto.IsHistory = dto.Result is not ("Active" or "Pending" or "Forming")
                    && !(dto.Result == "Eliminated" && competition.Status is not ("Completed" or "Cancelled"));
                return dto;
            })
            .Where(d => scope == "all" || (scope == "history") == d.IsHistory)
            .OrderBy(d => d.IsHistory)
            .ThenByDescending(d => d.IsHistory ? (d.CompletedAt ?? d.EndDate ?? d.StartDate) : DateTime.MinValue)
            .ThenBy(d => d.StartDate)
            .ToList();

            return ApiResponse<List<MyCompetitionDto>>.SuccessResponse(result);
        }

        private static string ResultOf(string entryStatus, string competitionStatus, int losses, bool champion)
        {
            if (!ActiveEntryStatuses.Contains(entryStatus)) return entryStatus; // Rejected, Cancelled, Withdrawn...
            if (competitionStatus == "Cancelled") return "Cancelled";
            if (losses > 0) return "Eliminated";
            if (champion) return "Champion";
            if (competitionStatus == "Completed") return "Completed";
            return entryStatus is "Pending" or "Forming" ? entryStatus : "Active";
        }

        private static (MyCompetitionMatchDto Dto, bool IsFinal) MapMatch(MatchParticipant mine, int userId, int? teamId)
        {
            var match = mine.Match;
            var opponent = match.Participants.FirstOrDefault(p => p.MatchParticipantId != mine.MatchParticipantId);
            bool won = teamId.HasValue ? match.WinnerTeamId == teamId : match.WinnerUserId == userId;
            string outcome = !PlayedMatchStatuses.Contains(match.Status)
                ? "Pending"
                : match.Status == "Bye" ? "Bye" : won ? "Won" : "Lost";
            return (new MyCompetitionMatchDto
            {
                MatchId = match.CompetitionMatchId,
                RoundNumber = match.Round.RoundNumber,
                RoundName = match.Round.RoundName,
                Side = mine.Side,
                OpponentName = opponent?.Team?.TeamName ?? opponent?.User?.FullName,
                Status = match.Status,
                Outcome = outcome,
                MyScore = mine.FinalScore,
                OpponentScore = opponent?.FinalScore,
                DebateSessionId = match.DebateSessionId,
                ScheduledAt = match.ScheduledAt,
                DecisionType = match.DecisionType,
                CompletedAt = match.CompletedAt,
                HasResult = match.Status == "Completed",
            }, match.NextMatchId == null);
        }

        private sealed record Entry(CompetitionEntity Competition, string Status, DateTime JoinedAt, CompetitionTeam? Team);
    }
}
