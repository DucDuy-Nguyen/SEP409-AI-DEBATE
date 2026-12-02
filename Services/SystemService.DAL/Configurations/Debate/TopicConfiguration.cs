using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Debate;

namespace SystemService.DAL.Configurations.Debate
{
    public class TopicConfiguration : IEntityTypeConfiguration<Topic>
    {
        public void Configure(EntityTypeBuilder<Topic> builder)
        {
            builder.ToTable("Topics");
            builder.HasKey(e => e.TopicId);

            builder.Property(e => e.Title).HasMaxLength(300).IsRequired();
            builder.Property(e => e.Description).IsRequired(false);
            builder.Property(e => e.Category).HasMaxLength(100).IsRequired(false);
            builder.Property(e => e.ProGuide).HasMaxLength(1000).IsRequired(false);
            builder.Property(e => e.ConGuide).HasMaxLength(1000).IsRequired(false);
            builder.Property(e => e.Difficulty).HasMaxLength(20).IsRequired().HasDefaultValue("Medium");

            builder.Property(e => e.AdminBlockReason).HasMaxLength(500);
            builder.HasIndex(e => e.CompetitionId);
            builder.HasOne(e => e.Competition)
                   .WithMany()
                   .HasForeignKey(e => e.CompetitionId)
                   .OnDelete(DeleteBehavior.Restrict);
            builder.HasOne(e => e.CreatedByUser)
                   .WithMany()
                   .HasForeignKey(e => e.CreatedBy)
                   .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
