using System.ComponentModel.DataAnnotations;

namespace SystemService.BLL.DTOs.Identity.Auth
{
    public class RegisterRequest
    {
        [Required(ErrorMessage = "Full Name is required.")]
        public string FullName { get; set; } = null!;

        [Required(ErrorMessage = "Email is required.")]
        [EmailAddress(ErrorMessage = "Invalid Email format.")]
        public string Email { get; set; } = null!;

        [Required(ErrorMessage = "Password is required.")]
        [MinLength(8, ErrorMessage = "Password must be at least 8 characters.")]
        public string Password { get; set; } = null!;

        /// <summary>Supported public registration types: "Debater" (default) or "Organizer".</summary>
        public string? AccountType { get; set; }

        [MaxLength(30, ErrorMessage = "Phone number cannot exceed 30 characters.")]
        public string? PhoneNumber { get; set; }

        [MaxLength(200, ErrorMessage = "Organization name cannot exceed 200 characters.")]
        public string? OrganizationName { get; set; }

        [MaxLength(50, ErrorMessage = "Organization type cannot exceed 50 characters.")]
        public string? OrganizationType { get; set; }
    }
}
