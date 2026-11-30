using System.Collections.Generic;

namespace SystemService.DAL.Repositories.Debate
{
    /// <summary>State of a competition match and the users to tell when it changes.</summary>
    public sealed record CompetitionMatchAudience(int CompetitionId, int MatchId, string Status, string EvaluationStatus,
        int? WinnerUserId, int? WinnerTeamId, IReadOnlyList<int> UserIds);
}
