using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Configurations.Identity
{
    public class OrganizerVerificationRequestConfiguration : IEntityTypeConfiguration<OrganizerVerificationRequest>
    {
        public void Configure(EntityTypeBuilder<OrganizerVerificationRequest> builder)
        {
            builder.ToTable("OrganizerVerificationRequests");
            builder.HasKey(x => x.RequestId);

            builder.Property(x => x.OrganizationType).HasMaxLength(30).IsRequired();
            builder.Property(x => x.OrganizationName).HasMaxLength(200);
            builder.Property(x => x.RepresentativeName).HasMaxLength(150).IsRequired();
            builder.Property(x => x.RepresentativeRole).HasMaxLength(100);
            builder.Property(x => x.ContactPhone).HasMaxLength(30).IsRequired();
            builder.Property(x => x.OrganizationTaxOrCode).HasMaxLength(100);
            builder.Property(x => x.OfficialLinkUrl).HasMaxLength(500);
            builder.Property(x => x.JudgingExperienceSummary).HasMaxLength(2000);
            builder.Property(x => x.Status).HasMaxLength(20).HasDefaultValue("Pending").IsRequired();
            builder.Property(x => x.ReviewNote).HasMaxLength(1000);

            builder.HasIndex(x => new { x.UserId, x.SubmittedAt })
                   .HasDatabaseName("IX_OrganizerVerificationRequests_UserId_SubmittedAt");
            builder.HasIndex(x => new { x.Status, x.SubmittedAt })
                   .HasDatabaseName("IX_OrganizerVerificationRequests_Status_SubmittedAt");

            builder.HasOne(x => x.User)
                   .WithMany()
                   .HasForeignKey(x => x.UserId)
                   .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(x => x.Reviewer)
                   .WithMany()
                   .HasForeignKey(x => x.ReviewedBy)
                   .IsRequired(false)
                   .OnDelete(DeleteBehavior.Restrict);
        }
    }

    public class OrganizerVerificationDocumentConfiguration : IEntityTypeConfiguration<OrganizerVerificationDocument>
    {
        public void Configure(EntityTypeBuilder<OrganizerVerificationDocument> builder)
        {
            builder.ToTable("OrganizerVerificationDocuments");
            builder.HasKey(x => x.DocumentId);

            builder.Property(x => x.DocType).HasMaxLength(40).IsRequired();
            builder.Property(x => x.FileName).HasMaxLength(255).IsRequired();
            builder.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
            builder.Property(x => x.StorageKey).HasMaxLength(500).IsRequired();

            builder.HasIndex(x => x.RequestId)
                   .HasDatabaseName("IX_OrganizerVerificationDocuments_RequestId");

            builder.HasOne(x => x.Request)
                   .WithMany(r => r.Documents)
                   .HasForeignKey(x => x.RequestId)
                   .OnDelete(DeleteBehavior.Cascade);
        }
    }
}

