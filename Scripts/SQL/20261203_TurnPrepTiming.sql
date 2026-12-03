/*
    Preparation before each speaker turn of a competition match (between rounds and between the two turns of a round):
    a competition default (60 s), a per-match override, and the value a debate room started with.
    Safe to run more than once; SchemaBootstrap runs the same statements at startup.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF COL_LENGTH('dbo.Competitions', 'MatchTurnPrepSeconds') IS NULL
    ALTER TABLE dbo.Competitions ADD MatchTurnPrepSeconds INT NOT NULL CONSTRAINT DF_Competitions_MatchTurnPrepSeconds DEFAULT (60);

IF COL_LENGTH('dbo.CompetitionMatches', 'TurnPrepSeconds') IS NULL
    ALTER TABLE dbo.CompetitionMatches ADD TurnPrepSeconds INT NULL;

IF COL_LENGTH('dbo.DebateSessions', 'TurnPrepSeconds') IS NULL
    ALTER TABLE dbo.DebateSessions ADD TurnPrepSeconds INT NULL;
