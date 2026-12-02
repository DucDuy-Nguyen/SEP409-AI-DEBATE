using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Debate;

namespace SystemService.DAL.Configurations.Debate
{
    public class SavedEvidenceConfiguration : IEntityTypeConfiguration<SavedEvidence>
    {
        public void Configure(EntityTypeBuilder<SavedEvidence> builder)
        {
            builder.ToTable("SavedEvidence");
            builder.HasKey(e => e.SavedEvidenceId);
            builder.Property(e => e.Topic).HasMaxLength(30).IsRequired();
            builder.Property(e => e.Content).IsRequired();
            builder.Property(e => e.Citation).HasMaxLength(500);
            builder.Property(e => e.Publisher).HasMaxLength(200);
            builder.Property(e => e.Url).HasMaxLength(1000);
            builder.HasIndex(e => new { e.UserId, e.FactId }).IsUnique();

            builder.HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
        }
    }
}
