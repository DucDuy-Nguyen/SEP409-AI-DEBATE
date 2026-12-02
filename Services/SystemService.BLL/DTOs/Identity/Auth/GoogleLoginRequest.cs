using System.ComponentModel.DataAnnotations;

namespace SystemService.BLL.DTOs.Identity.Auth
{
    public class GoogleLoginRequest
    {
        [Required(ErrorMessage = "Google ID Token is required.")]
        public string IdToken { get; set; } = null!;

        /// <summary>Supported public registration types for first-time Google sign-up: "Debater" (default) or "Organizer".</summary>
        public string? AccountType { get; set; }

        [MaxLength(30)]
        public string? PhoneNumber { get; set; }

        [MaxLength(200)]
        public string? OrganizationName { get; set; }

        [MaxLength(50)]
        public string? OrganizationType { get; set; }
    }
}
