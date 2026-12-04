using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Competition;

namespace SystemService.DAL.Configurations.Competition
{
    public class CompetitionConfiguration : IEntityTypeConfiguration<Entities.Competition.Competition>
    {
        public void Configure(EntityTypeBuilder<Entities.Competition.Competition> builder)
        {
            builder.ToTable("Competitions");
            builder.HasKey(e => e.CompetitionId);

            builder.Property(e => e.Title).HasMaxLength(200).IsRequired();
            builder.Property(e => e.Description);
            builder.Property(e => e.CompetitionType).HasMaxLength(30).IsRequired();
            builder.Property(e => e.Status).HasMaxLength(30).HasDefaultValue("Draft").IsRequired();
            builder.Property(e => e.IsPublic).HasDefaultValue(true);
            builder.Property(e => e.ForfeitAfterMinutes).HasDefaultValue(10);
            builder.Property(e => e.AllowSpectators).HasDefaultValue(true);
            builder.Property(e => e.CreatedAt).HasDefaultValueSql("GETDATE()");
            builder.Property(e => e.ApprovalStatus).HasMaxLength(20).IsRequired();
            builder.Property(e => e.ReviewRequestNote).HasMaxLength(1000);
            builder.Property(e => e.ReviewNote).HasMaxLength(1000);
            builder.HasIndex(e => new { e.ApprovalStatus, e.ExpectedReviewBy });
            builder.Property(e => e.HiddenReason).HasMaxLength(500);
            builder.Property(e => e.BlockReason).HasMaxLength(1000);
            builder.Property(e => e.ImageStorageKey).HasMaxLength(300);
            builder.Property(e => e.ImageContentType).HasMaxLength(100);

            builder.HasOne(e => e.Creator)
                .WithMany()
                .HasForeignKey(e => e.CreatedBy)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(e => e.Format)
                .WithMany()
                .HasForeignKey(e => e.FormatId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
