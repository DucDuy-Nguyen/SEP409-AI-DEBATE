/*
    Users.UserCode: the public id shown on the profile and used to invite people to competitions.
    5 lower-case characters, at least one letter and one digit, no pattern (e.g. "k7m2p").
    Letters/digits easy to mix up (o/0, l/1/i) are left out, same alphabet as SystemService.DAL.Entities.Identity.UserCodes.
    New users get their code from the backend (SystemDbContext.SaveChanges). This script adds the column,
    gives every existing user a code and adds the unique index. Safe to run more than once.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF COL_LENGTH('dbo.Users', 'UserCode') IS NULL
    ALTER TABLE dbo.Users ADD UserCode VARCHAR(10) NULL;
GO

BEGIN TRANSACTION;

DECLARE @letters VARCHAR(30) = 'abcdefghjkmnpqrstuvwxyz';
DECLARE @digits  VARCHAR(10) = '23456789';
DECLARE @alphabet VARCHAR(40) = @letters + @digits;
DECLARE @userId INT, @code VARCHAR(10), @i INT;

DECLARE pending CURSOR LOCAL FAST_FORWARD FOR
    SELECT UserId FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE UserCode IS NULL ORDER BY UserId;
OPEN pending;
FETCH NEXT FROM pending INTO @userId;
WHILE @@FETCH_STATUS = 0
BEGIN
    WHILE 1 = 1
    BEGIN
        SET @code = '';
        SET @i = 0;
        WHILE @i < 5
        BEGIN
            SET @code = @code + SUBSTRING(@alphabet, 1 + ABS(CAST(CHECKSUM(NEWID()) AS BIGINT)) % LEN(@alphabet), 1);
            SET @i = @i + 1;
        END;
        IF @code LIKE '%[a-z]%' AND @code LIKE '%[2-9]%'
           AND NOT EXISTS (SELECT 1 FROM dbo.Users WHERE UserCode = @code)
            BREAK;
    END;
    UPDATE dbo.Users SET UserCode = @code WHERE UserId = @userId;
    FETCH NEXT FROM pending INTO @userId;
END;
CLOSE pending;
DEALLOCATE pending;

COMMIT;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Users_UserCode' AND object_id = OBJECT_ID('dbo.Users'))
    CREATE UNIQUE INDEX IX_Users_UserCode ON dbo.Users(UserCode) WHERE UserCode IS NOT NULL;
GO

SELECT COUNT(*) AS TotalUsers, SUM(CASE WHEN UserCode IS NULL THEN 1 ELSE 0 END) AS WithoutCode,
       COUNT(DISTINCT UserCode) AS DistinctCodes
FROM dbo.Users;
