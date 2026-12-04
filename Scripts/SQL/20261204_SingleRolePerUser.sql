/*
    Enforce single role per user at the database level:
    1. If any existing user has multiple rows in dbo.UserRoles, keep only the highest-priority role
       (Admin > Organizer > Debater) and remove the extras.
    2. Create UNIQUE INDEX UQ_UserRoles_UserId on dbo.UserRoles(UserId) so SQL Server rejects
       any attempt to assign more than 1 role to a user.
    Safe to run more than once; SchemaBootstrap runs the same statements at startup.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = N'UQ_UserRoles_UserId'
      AND object_id = OBJECT_ID(N'dbo.UserRoles')
)
BEGIN
    ;WITH RankedRoles AS (
        SELECT
            ur.UserId,
            ur.RoleId,
            ROW_NUMBER() OVER (
                PARTITION BY ur.UserId
                ORDER BY
                    CASE LOWER(ISNULL(r.RoleName, ''))
                        WHEN 'admin' THEN 1
                        WHEN 'administrator' THEN 1
                        WHEN 'organizer' THEN 2
                        WHEN 'debater' THEN 3
                        ELSE 4
                    END ASC,
                    ur.AssignedAt ASC,
                    ur.RoleId ASC
            ) AS rn
        FROM dbo.UserRoles ur
        LEFT JOIN dbo.Roles r ON r.RoleId = ur.RoleId
    )
    DELETE ur
    FROM dbo.UserRoles ur
    INNER JOIN RankedRoles rr
        ON rr.UserId = ur.UserId AND rr.RoleId = ur.RoleId
    WHERE rr.rn > 1;

    CREATE UNIQUE INDEX [UQ_UserRoles_UserId] ON [dbo].[UserRoles] ([UserId]);
END

