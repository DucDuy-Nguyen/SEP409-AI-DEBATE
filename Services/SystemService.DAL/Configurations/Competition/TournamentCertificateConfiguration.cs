using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Competition;

namespace SystemService.DAL.Configurations.Competition
{
    public class TournamentCertificateConfiguration : IEntityTypeConfiguration<TournamentCertificate>
    {
        public void Configure(EntityTypeBuilder<TournamentCertificate> builder)
        {
            builder.ToTable("TournamentCertificates");
            builder.HasKey(c => c.Id);

            builder.Property(c => c.CertificateCode).IsRequired().HasMaxLength(40);
            builder.Property(c => c.RecipientName).IsRequired().HasMaxLength(200);
            builder.Property(c => c.TournamentName).IsRequired().HasMaxLength(250);
            builder.Property(c => c.OrganizerName).IsRequired().HasMaxLength(250);
            builder.Property(c => c.RepresentativeName).IsRequired().HasMaxLength(200);
            builder.Property(c => c.RepresentativeTitle).IsRequired().HasMaxLength(150);
            builder.Property(c => c.Achievement).IsRequired().HasMaxLength(50);
            builder.Property(c => c.AchievementLabel).IsRequired().HasMaxLength(150);
            builder.Property(c => c.Citation).IsRequired().HasMaxLength(600);
            builder.Property(c => c.OrganizerLogoUrl).HasMaxLength(500);
            builder.Property(c => c.SignatureUrl).HasMaxLength(500);
            builder.Property(c => c.Status).IsRequired().HasMaxLength(20).HasDefaultValue(CertificateStatuses.Valid);
            builder.Property(c => c.RevocationReason).HasMaxLength(1000);

            builder.HasIndex(c => c.CertificateCode)
                .IsUnique()
                .HasDatabaseName("UQ_TournamentCertificates_CertificateCode");

            builder.HasIndex(c => new { c.UserId, c.TournamentId, c.Achievement })
                .IsUnique()
                .HasFilter("[Status] = N'Valid'")
                .HasDatabaseName("UQ_TournamentCertificates_Active_User_Tournament_Achievement");

            builder.HasIndex(c => c.TournamentId)
                .HasDatabaseName("IX_TournamentCertificates_TournamentId");

            builder.HasIndex(c => c.UserId)
                .HasDatabaseName("IX_TournamentCertificates_UserId");

            builder.HasIndex(c => new { c.Status, c.IssuedAt })
                .HasDatabaseName("IX_TournamentCertificates_Status_IssuedAt");

            builder.HasOne(c => c.Recipient)
                .WithMany()
                .HasForeignKey(c => c.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(c => c.Tournament)
                .WithMany()
                .HasForeignKey(c => c.TournamentId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(c => c.Organizer)
                .WithMany()
                .HasForeignKey(c => c.OrganizerId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(c => c.Issuer)
                .WithMany()
                .HasForeignKey(c => c.IssuedBy)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(c => c.Revoker)
                .WithMany()
                .HasForeignKey(c => c.RevokedBy)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}

