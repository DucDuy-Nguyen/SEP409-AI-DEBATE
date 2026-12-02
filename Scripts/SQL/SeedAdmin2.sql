-- Test admin account for the competition review: admin2@test.com / Test@12345 (development database only).
-- PasswordHash is BCrypt $2a$11 (verified against the password), the format AuthService checks with BCrypt.Net-Next.
-- An existing admin2@test.com is not changed, except that it gets the Admin role if it lacks it.

USE [DebatePracticePlatformDB];
GO

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Email NVARCHAR(255) = N'admin2@test.com';

BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE RoleName = N'Admin')
    THROW 51000, 'The Admin role does not exist.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE Email = @Email)
    INSERT INTO dbo.Users (Email, FullName, PasswordHash, IsEmailVerified, IsActive, CreatedAt)
    VALUES (@Email, N'Test Admin 2', N'$2a$11$Cxp5EAoO0yq/h/AicFxs1OTTWvldzKEEGE2Y.d.Cpdnlz6ROFbosK', 1, 1, SYSUTCDATETIME());

INSERT INTO dbo.UserRoles (UserId, RoleId, AssignedAt)
SELECT u.UserId, r.RoleId, SYSUTCDATETIME()
FROM dbo.Users u
JOIN dbo.Roles r ON r.RoleName = N'Admin'
WHERE u.Email = @Email
  AND NOT EXISTS (SELECT 1 FROM dbo.UserRoles ur WHERE ur.UserId = u.UserId AND ur.RoleId = r.RoleId);

COMMIT TRANSACTION;

SELECT u.UserId, u.Email, u.FullName, u.IsActive, u.IsEmailVerified, r.RoleName AS [Role]
FROM dbo.Users u
JOIN dbo.UserRoles ur ON ur.UserId = u.UserId
JOIN dbo.Roles r ON r.RoleId = ur.RoleId
WHERE u.Email = @Email;
