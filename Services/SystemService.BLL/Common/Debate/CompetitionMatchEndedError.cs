using SystemService.BLL.Common.Responses;

namespace SystemService.BLL.Common.Debate
{
    /// <summary>
    /// ApiResponse.Errors when a player opens the room of a competition match that is over: the FE shows the
    /// "Xem kết quả" button (GET api/competitions/{CompetitionId}/matches/{MatchId}/result, ready when HasResult).
    /// MatchStatus: Evaluating (waiting for the judge) or Completed.
    /// </summary>
    public sealed class CompetitionMatchEndedError : ApiErrorDetail
    {
        public int CompetitionId { get; set; }
        public int MatchId { get; set; }
        public string MatchStatus { get; set; } = string.Empty;
        public bool HasResult { get; set; }

        public CompetitionMatchEndedError(int competitionId, int matchId, string matchStatus)
            : base(DebateErrorCodes.CompetitionMatchEnded)
        {
            CompetitionId = competitionId;
            MatchId = matchId;
            MatchStatus = matchStatus;
            HasResult = matchStatus == "Completed";
        }
    }
}
