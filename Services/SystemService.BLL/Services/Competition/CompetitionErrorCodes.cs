namespace SystemService.BLL.Services.Competition
{
    public static class CompetitionErrorCodes
    {
        public const string Forbidden = "FORBIDDEN";
        public const string NotFound = "NOT_FOUND";
        public const string Conflict = "CONFLICT";
        public const string BadRequest = "BAD_REQUEST";
        /// <summary>Finalize: the two totals differ by at most CompetitionStaff.CloseScoreMargin; the judge must re-score (HTTP 400).</summary>
        public const string ScoresTooClose = "SCORES_TOO_CLOSE";
    }
}
