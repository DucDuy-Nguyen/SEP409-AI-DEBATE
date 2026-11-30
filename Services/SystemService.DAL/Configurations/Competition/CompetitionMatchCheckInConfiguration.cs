using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Competition;

namespace SystemService.DAL.Configurations.Competition
{
    public class CompetitionMatchCheckInConfiguration : IEntityTypeConfiguration<CompetitionMatchCheckIn>
    {
        public void Configure(EntityTypeBuilder<CompetitionMatchCheckIn> builder)
        {
            builder.ToTable("CompetitionMatchCheckIns");
            builder.HasKey(e => e.CheckInId);
            builder.HasIndex(e => new { e.CompetitionMatchId, e.UserId }).IsUnique();

            builder.HasOne(e => e.Match)
                .WithMany(m => m.CheckIns)
                .HasForeignKey(e => e.CompetitionMatchId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
