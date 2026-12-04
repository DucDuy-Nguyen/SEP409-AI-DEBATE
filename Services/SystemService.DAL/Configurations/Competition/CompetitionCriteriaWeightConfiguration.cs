using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Competition;

namespace SystemService.DAL.Configurations.Competition
{
    public class CompetitionCriteriaWeightConfiguration : IEntityTypeConfiguration<CompetitionCriteriaWeight>
    {
        public void Configure(EntityTypeBuilder<CompetitionCriteriaWeight> builder)
        {
            builder.ToTable("CompetitionCriteriaWeights");
            builder.HasKey(e => new { e.CompetitionId, e.CriteriaId });
            builder.Property(e => e.WeightPercent).HasColumnType("decimal(5,2)");

            builder.HasOne(e => e.Competition)
                .WithMany()
                .HasForeignKey(e => e.CompetitionId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(e => e.Criteria)
                .WithMany()
                .HasForeignKey(e => e.CriteriaId)
                .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
