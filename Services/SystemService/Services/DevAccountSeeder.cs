using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Identity;

namespace SystemService.Services
{
    /// <summary>
    /// Development only (Program.cs checks the environment): makes sure the test admin used for the competition review
    /// exists. Same account as Scripts/SQL/SeedAdmin2.sql. An existing account keeps its password; it only gets the
    /// Admin role if it lacks it.
    /// </summary>
    public static class DevAccountSeeder
    {
        private const string Email = "admin2@test.com";
        /// <summary>BCrypt of "Test@12345".</summary>
        private const string PasswordHash = "$2a$11$Cxp5EAoO0yq/h/AicFxs1OTTWvldzKEEGE2Y.d.Cpdnlz6ROFbosK";

        public static async Task EnsureAsync(SystemDbContext db, ILogger logger, CancellationToken ct = default)
        {
            var adminRole = await db.Roles.FirstOrDefaultAsync(r => r.RoleName == "Admin", ct);
            if (adminRole == null)
            {
                logger.LogWarning("Dev seed: no Admin role, {Email} not created.", Email);
                return;
            }

            var user = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Email == Email, ct);
            if (user == null)
            {
                user = new User
                {
                    Email = Email,
                    FullName = "Test Admin 2",
                    PasswordHash = PasswordHash,
                    IsEmailVerified = true,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow,
                };
                db.Users.Add(user);
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Dev seed: created {Email}.", Email);
            }

            if (!user.UserRoles.Any(ur => ur.RoleId == adminRole.RoleId))
            {
                db.UserRoles.Add(new UserRole { UserId = user.UserId, RoleId = adminRole.RoleId, AssignedAt = DateTime.UtcNow });
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Dev seed: gave {Email} the Admin role.", Email);
            }
        }
    }
}
