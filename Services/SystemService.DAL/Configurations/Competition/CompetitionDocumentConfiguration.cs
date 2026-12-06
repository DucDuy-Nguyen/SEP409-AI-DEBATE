using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Competition;

namespace SystemService.DAL.Configurations.Competition
{
    public class CompetitionDocumentConfiguration : IEntityTypeConfiguration<CompetitionDocument>
    {
        public void Configure(EntityTypeBuilder<CompetitionDocument> builder)
        {
            builder.ToTable("CompetitionDocuments");
            builder.HasKey(e => e.CompetitionDocumentId);

            builder.Property(e => e.DocumentType).HasMaxLength(50).IsRequired();
            builder.Property(e => e.FileName).HasMaxLength(255).IsRequired();
            builder.Property(e => e.ContentType).HasMaxLength(100).IsRequired();
            builder.Property(e => e.StorageKey).HasMaxLength(300).IsRequired();
            builder.Property(e => e.Note).HasMaxLength(500);
            builder.Property(e => e.Achievement).HasMaxLength(50);
            builder.Property(e => e.IsPublished).HasDefaultValue(false);

            builder.HasIndex(e => e.CompetitionId);

            builder.HasOne(e => e.Competition)
                .WithMany(c => c.Documents)
                .HasForeignKey(e => e.CompetitionId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(e => e.Uploader)
                .WithMany()
                .HasForeignKey(e => e.UploadedBy)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(e => e.Recipient)
                .WithMany()
                .HasForeignKey(e => e.RecipientUserId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
