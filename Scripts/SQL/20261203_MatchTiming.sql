/*
    Match timing: preparation time (topic reveal -> round 1) and speaker-turn time, as competition defaults with a
    per-match override, and the round length of each debate room stored in the database (it was only kept in memory).
    Safe to run more than once; SchemaBootstrap runs the same statements at startup.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF COL_LENGTH('dbo.Competitions', 'MatchPrepSeconds') IS NULL
    ALTER TABLE dbo.Competitions ADD
        MatchPrepSeconds INT NOT NULL CONSTRAINT DF_Competitions_MatchPrepSeconds DEFAULT (300),
        MatchTurnSeconds INT NOT NULL CONSTRAINT DF_Competitions_MatchTurnSeconds DEFAULT (180);

IF COL_LENGTH('dbo.CompetitionMatches', 'PrepSeconds') IS NULL
    ALTER TABLE dbo.CompetitionMatches ADD PrepSeconds INT NULL, TurnSeconds INT NULL;

IF COL_LENGTH('dbo.DebateSessions', 'RoundDurationSeconds') IS NULL
    ALTER TABLE dbo.DebateSessions ADD RoundDurationSeconds INT NULL;
