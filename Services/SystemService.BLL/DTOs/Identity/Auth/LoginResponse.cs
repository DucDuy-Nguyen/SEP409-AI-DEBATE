using System;
using System.Collections.Generic;

namespace SystemService.BLL.DTOs.Identity.Auth
{
    public class LoginResponse
    {
        public string AccessToken { get; set; } = null!;
        public DateTime ExpiresAt { get; set; }
        public string RefreshToken { get; set; } = null!;
        public DateTime RefreshTokenExpiresAt { get; set; }
        public UserInfoDto User { get; set; } = null!;
    }

    public class UserInfoDto
    {
        public int UserId { get; set; }
        /// <summary>Public id shown on the profile and used for invitations (e.g. "k7m2p").</summary>
        public string? UserCode { get; set; }
        public string FullName { get; set; } = null!;
        public string Email { get; set; } = null!;
        public string? AvatarUrl { get; set; }
        public string? PhoneNumber { get; set; }
        public string? OrganizationName { get; set; }
        public string? OrganizationType { get; set; }
        public string OrganizerVerificationStatus { get; set; } = "None";
        public bool CanJudgeMatches { get; set; }
        public List<string> Roles { get; set; } = new List<string>();
    }
}
