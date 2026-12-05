using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Debate;

namespace SystemService.DAL.Configurations.Debate
{
    public class DebateIntegrityEventConfiguration : IEntityTypeConfiguration<DebateIntegrityEvent>
    {
        public void Configure(EntityTypeBuilder<DebateIntegrityEvent> builder)
        {
            builder.ToTable("DebateIntegrityEvents");

            builder.HasKey(e => e.EventId);
            builder.Property(e => e.EventId).ValueGeneratedOnAdd();

            builder.Property(e => e.ClientEventKey).IsRequired().HasMaxLength(100);
            builder.Property(e => e.EventType).IsRequired().HasMaxLength(40);
            builder.Property(e => e.ReviewStatus).IsRequired().HasMaxLength(20).HasDefaultValue("PENDING");
            builder.Property(e => e.ReviewNote).HasMaxLength(500);

            builder.HasIndex(e => new { e.DebateSessionId, e.ParticipantId, e.ClientEventKey })
                .IsUnique()
                .HasDatabaseName("UX_DebateIntegrityEvents_Session_Participant_ClientKey");

            builder.HasIndex(e => new { e.DebateSessionId, e.StartedAt })
                .HasDatabaseName("IX_DebateIntegrityEvents_Session_StartedAt");

            builder.HasOne(e => e.DebateSession)
                .WithMany()
                .HasForeignKey(e => e.DebateSessionId)
                .OnDelete(DeleteBehavior.NoAction);

            builder.HasOne(e => e.Participant)
                .WithMany()
                .HasForeignKey(e => e.ParticipantId)
                .OnDelete(DeleteBehavior.NoAction);
        }
    }
}
