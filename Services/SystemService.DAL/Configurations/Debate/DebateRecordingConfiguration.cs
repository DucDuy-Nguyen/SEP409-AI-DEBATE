using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Debate;

namespace SystemService.DAL.Configurations.Debate
{
    public class DebateRecordingConfiguration : IEntityTypeConfiguration<DebateRecording>
    {
        public void Configure(EntityTypeBuilder<DebateRecording> builder)
        {
            builder.ToTable("DebateRecordings");
            builder.HasKey(e => e.RecordingId);
            builder.Property(e => e.Kind).HasMaxLength(10).IsRequired();
            builder.Property(e => e.ContentType).HasMaxLength(100).IsRequired();
            builder.Property(e => e.StorageKey).HasMaxLength(300).IsRequired();
            builder.HasIndex(e => new { e.ArgumentId, e.Kind }).IsUnique();
            builder.HasIndex(e => e.DebateSessionId);

            builder.HasOne(e => e.DebateSession).WithMany().HasForeignKey(e => e.DebateSessionId).OnDelete(DeleteBehavior.Restrict);
            builder.HasOne(e => e.Argument).WithMany().HasForeignKey(e => e.ArgumentId).OnDelete(DeleteBehavior.Cascade);
            builder.HasOne(e => e.User).WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
        }
    }
}
