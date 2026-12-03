/*
    Normalize Roles to strictly 3 canonical roles: Admin, Organizer, Debater.
    - Migrates any UserRoles assigned to Member / Student -> Debater
    - Migrates any UserRoles assigned to Lecturer / Educator -> Organizer
    - Deletes obsolete roles (Member, Student, Lecturer, Educator) from dbo.Roles
    Safe to run multiple times (idempotent).
*/
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

-- 1. Ensure canonical roles exist
IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE RoleName = N'Admin')
    INSERT INTO dbo.Roles (RoleName, Description, CreatedAt) VALUES (N'Admin', N'System Administrator', GETUTCDATE());

IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE RoleName = N'Organizer')
    INSERT INTO dbo.Roles (RoleName, Description, CreatedAt) VALUES (N'Organizer', N'Competition Organizer', GETUTCDATE());

IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE RoleName = N'Debater')
    INSERT INTO dbo.Roles (RoleName, Description, CreatedAt) VALUES (N'Debater', N'Debate learner / participant', GETUTCDATE());

DECLARE @DebaterRoleId   INT = (SELECT TOP 1 RoleId FROM dbo.Roles WHERE RoleName = N'Debater');
DECLARE @OrganizerRoleId INT = (SELECT TOP 1 RoleId FROM dbo.Roles WHERE RoleName = N'Organizer');

-- 2. Reassign Member / Student UserRoles -> Debater (avoiding duplicates)
INSERT INTO dbo.UserRoles (UserId, RoleId, AssignedAt)
SELECT DISTINCT ur.UserId, @DebaterRoleId, MIN(ur.AssignedAt)
FROM dbo.UserRoles ur
INNER JOIN dbo.Roles r ON r.RoleId = ur.RoleId
WHERE r.RoleName IN (N'Member', N'Student')
  AND NOT EXISTS (
      SELECT 1 FROM dbo.UserRoles existing
      WHERE existing.UserId = ur.UserId AND existing.RoleId = @DebaterRoleId
  )
GROUP BY ur.UserId;

DELETE ur
FROM dbo.UserRoles ur
INNER JOIN dbo.Roles r ON r.RoleId = ur.RoleId
WHERE r.RoleName IN (N'Member', N'Student');

-- 3. Reassign Lecturer / Educator UserRoles -> Organizer (avoiding duplicates)
INSERT INTO dbo.UserRoles (UserId, RoleId, AssignedAt)
SELECT DISTINCT ur.UserId, @OrganizerRoleId, MIN(ur.AssignedAt)
FROM dbo.UserRoles ur
INNER JOIN dbo.Roles r ON r.RoleId = ur.RoleId
WHERE r.RoleName IN (N'Lecturer', N'Educator')
  AND NOT EXISTS (
      SELECT 1 FROM dbo.UserRoles existing
      WHERE existing.UserId = ur.UserId AND existing.RoleId = @OrganizerRoleId
  )
GROUP BY ur.UserId;

DELETE ur
FROM dbo.UserRoles ur
INNER JOIN dbo.Roles r ON r.RoleId = ur.RoleId
WHERE r.RoleName IN (N'Lecturer', N'Educator');

-- 4. Remove obsolete roles from dbo.Roles
DELETE FROM dbo.Roles
WHERE RoleName IN (N'Member', N'Student', N'Lecturer', N'Educator');

COMMIT TRANSACTION;
GO

