using System;
using System.Collections.Generic;

namespace SystemService.BLL.DTOs.Identity.Users
{
    public class UserProfileResponse
    {
        public int UserId { get; set; }
        public string? UserCode { get; set; }
        public string FullName { get; set; } = null!;
        public string Email { get; set; } = null!;
        public string? AvatarUrl { get; set; }
        public DateTime? DateOfBirth { get; set; }
        public string? Gender { get; set; }
        public string? PhoneNumber { get; set; }
        public string? OrganizationName { get; set; }
        public string? OrganizationType { get; set; }
        public string OrganizerVerificationStatus { get; set; } = "None";
        public DateTime? OrganizerVerifiedAt { get; set; }
        public bool CanJudgeMatches { get; set; }
        public bool IsEmailVerified { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public List<string> Roles { get; set; } = new List<string>();
    }
}
