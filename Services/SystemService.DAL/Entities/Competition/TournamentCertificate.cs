using System;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Entities.Competition
{
    public static class CertificateStatuses
    {
        public const string Valid = "Valid";
        public const string Revoked = "Revoked";
    }

    public static class CertificateAchievements
    {
        public const string Champion = "Champion";
        public const string RunnerUp = "Runner-up";
        public const string ThirdPlace = "Third Place";
        public const string BestSpeaker = "Best Speaker";
        public const string Participant = "Participant";
    }

    /// <summary>
    /// Official immutable tournament certificate snapshot. Never edited or deleted after issuance;
    /// corrections require revoking with a reason and issuing a new certificate.
    /// </summary>
    public class TournamentCertificate
    {
        public long Id { get; set; }
        public string CertificateCode { get; set; } = null!;
        public int UserId { get; set; }
        public int TournamentId { get; set; }
        public int OrganizerId { get; set; }
        public int? TeamId { get; set; }

        // Immutable snapshots captured at issuance time
        public string RecipientName { get; set; } = null!;
        public string TournamentName { get; set; } = null!;
        public string OrganizerName { get; set; } = null!;
        public string RepresentativeName { get; set; } = null!;
        public string RepresentativeTitle { get; set; } = "TRƯỞNG BAN TỔ CHỨC";
        public string Achievement { get; set; } = null!;
        public string AchievementLabel { get; set; } = null!;
        public string Citation { get; set; } = null!;
        public string? OrganizerLogoUrl { get; set; }
        public string? SignatureUrl { get; set; }

        public DateTime TournamentStartDate { get; set; }
        public DateTime TournamentEndDate { get; set; }
        public DateTime IssuedAt { get; set; } = DateTime.UtcNow;
        public int IssuedBy { get; set; }

        public string Status { get; set; } = CertificateStatuses.Valid;
        public DateTime? RevokedAt { get; set; }
        public int? RevokedBy { get; set; }
        public string? RevocationReason { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // Navigation properties
        public User Recipient { get; set; } = null!;
        public Competition Tournament { get; set; } = null!;
        public User Organizer { get; set; } = null!;
        public User Issuer { get; set; } = null!;
        public User? Revoker { get; set; }
    }
}

