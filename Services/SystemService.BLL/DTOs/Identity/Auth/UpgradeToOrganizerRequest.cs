using System.ComponentModel.DataAnnotations;

namespace SystemService.BLL.DTOs.Identity.Auth
{
    public class UpgradeToOrganizerRequest
    {
        [Required(ErrorMessage = "Phone number is required.")]
        [MaxLength(30, ErrorMessage = "Phone number cannot exceed 30 characters.")]
        public string PhoneNumber { get; set; } = null!;

        [Required(ErrorMessage = "Organization type is required.")]
        [MaxLength(50, ErrorMessage = "Organization type cannot exceed 50 characters.")]
        public string OrganizationType { get; set; } = null!;

        [MaxLength(200, ErrorMessage = "Organization name cannot exceed 200 characters.")]
        public string? OrganizationName { get; set; }
    }
}
