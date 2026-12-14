using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Debate;

namespace SystemService.DAL.Configurations.Debate
{
    public class DebateSessionConfiguration : IEntityTypeConfiguration<DebateSession>
    {
        public void Configure(EntityTypeBuilder<DebateSession> builder)
        {
            builder.ToTable("DebateSessions");
            builder.HasKey(e => e.DebateSessionId);

            builder.Property(e => e.Status)
                   .HasConversion<string>()
                   .HasMaxLength(30)
                   .IsRequired();

            builder.Property(e => e.RoomCode).HasMaxLength(16);
            builder.HasIndex(e => e.RoomCode)
                   .IsUnique()
                   .HasFilter("[RoomCode] IS NOT NULL");

            builder.Property(e => e.Difficulty).HasMaxLength(50);
            builder.Property(e => e.ScoringPreset).HasMaxLength(20);
            builder.Property(e => e.EnableRag).HasDefaultValue(true);

            builder.Property(e => e.IsPaused).HasDefaultValue(false);
            builder.Property(e => e.AbandonmentType)
                   .HasConversion<string>()
                   .HasMaxLength(40)
                   .HasDefaultValue(SystemService.DAL.Entities.Debate.Enums.AbandonmentConditionType.None);
            builder.Property(e => e.AbandonmentTargetSide)
                   .HasConversion<string>()
                   .HasMaxLength(10);
            builder.Property(e => e.CompletionReason)
                   .HasConversion<string>()
                   .HasMaxLength(40)
                   .HasDefaultValue(SystemService.DAL.Entities.Debate.Enums.MatchCompletionReason.None);
            builder.Property(e => e.WinnerSide)
                   .HasConversion<string>()
                   .HasMaxLength(10);
            builder.Property(e => e.EndReason).HasMaxLength(500);

            builder.Ignore(e => e.TurnTimeLimitSeconds);

            builder.HasOne(e => e.Topic)
                   .WithMany(t => t.DebateSessions)
                   .HasForeignKey(e => e.TopicId)
                   .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(e => e.Format)
                   .WithMany(f => f.DebateSessions)
                   .HasForeignKey(e => e.FormatId)
                   .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(e => e.CreatedByUser)
                   .WithMany()
                   .HasForeignKey(e => e.CreatedBy)
                   .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
