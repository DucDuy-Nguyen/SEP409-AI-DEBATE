using System;
using System.Collections.Generic;

namespace SystemService.DAL.Entities.Identity
{
    public class User
    {
        public int UserId { get; set; }
        public string FullName { get; set; } = null!;
        /// <summary>Public id (see UserCodes). Assigned automatically when the user is first saved.</summary>
        public string? UserCode { get; set; }
        public string Email { get; set; } = null!;
        public string? PasswordHash { get; set; }
        public string? AvatarUrl { get; set; }
        public DateTime? DateOfBirth { get; set; }
        public string? Gender { get; set; }
        public string? PhoneNumber { get; set; }
        public string? OrganizationName { get; set; }
        public string? OrganizationType { get; set; }
        public bool IsEmailVerified { get; set; } = false;
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }

        public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();
        public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();
    }
}
