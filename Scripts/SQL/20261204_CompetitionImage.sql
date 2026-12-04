/*
    Cover image of a competition, uploaded by its organizer (PUT api/competitions/{id}/image).
    The file lives in the media storage (MediaStorage:RootPath); the row keeps its key, type and upload time.
    Safe to run more than once; SchemaBootstrap runs the same statements at startup.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF COL_LENGTH('dbo.Competitions', 'ImageKey') IS NULL
    ALTER TABLE dbo.Competitions ADD ImageKey NVARCHAR(300) NULL;

IF COL_LENGTH('dbo.Competitions', 'ImageContentType') IS NULL
    ALTER TABLE dbo.Competitions ADD ImageContentType NVARCHAR(100) NULL;

IF COL_LENGTH('dbo.Competitions', 'ImageUpdatedAt') IS NULL
    ALTER TABLE dbo.Competitions ADD ImageUpdatedAt DATETIME2 NULL;

IF COL_LENGTH('dbo.Competitions', 'ImageStorageKey') IS NOT NULL
    UPDATE dbo.Competitions
    SET ImageKey = ImageStorageKey
    WHERE ImageKey IS NULL AND ImageStorageKey IS NOT NULL;
