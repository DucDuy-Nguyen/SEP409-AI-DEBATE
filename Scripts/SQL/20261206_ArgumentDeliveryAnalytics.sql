-- Persist voice & facial delivery analytics per argument so data survives container sleep/redeploy
-- Idempotent for SQL Server

IF COL_LENGTH('dbo.Arguments', 'DeliveryAnalyticsJson') IS NULL
    ALTER TABLE dbo.Arguments ADD DeliveryAnalyticsJson NVARCHAR(MAX) NULL;
GO
