/*
    Scoring weights per competition (PUT api/competitions/{id}/criteria-weights): the share, in percent, of each
    criterion of DebateScoreWeight in the match total. No rows = the default weights of DebateScoreWeight.
    Safe to run more than once; SchemaBootstrap runs the same statement at startup.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.CompetitionCriteriaWeights', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[CompetitionCriteriaWeights] (
        [CompetitionId] INT          NOT NULL,
        [CriteriaId]    INT          NOT NULL,
        [WeightPercent] DECIMAL(5,2) NOT NULL,
        [UpdatedAt]     DATETIME2    NOT NULL,
        CONSTRAINT [PK_CompetitionCriteriaWeights] PRIMARY KEY ([CompetitionId], [CriteriaId]),
        CONSTRAINT [FK_CompetitionCriteriaWeights_Competitions_CompetitionId] FOREIGN KEY ([CompetitionId]) REFERENCES [dbo].[Competitions]([CompetitionId]) ON DELETE CASCADE,
        CONSTRAINT [FK_CompetitionCriteriaWeights_DebateScoreWeight_CriteriaId] FOREIGN KEY ([CriteriaId]) REFERENCES [dbo].[DebateScoreWeight]([CriteriaId]),
        CONSTRAINT [CK_CompetitionCriteriaWeights_WeightPercent] CHECK ([WeightPercent] >= 0 AND [WeightPercent] <= 100)
    );
END
