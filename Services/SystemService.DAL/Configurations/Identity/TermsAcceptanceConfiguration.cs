using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Configurations.Identity
{
    public class TermsAcceptanceConfiguration : IEntityTypeConfiguration<TermsAcceptance>
    {
        public void Configure(EntityTypeBuilder<TermsAcceptance> builder)
        {
            builder.ToTable("TermsAcceptances");
            builder.HasKey(e => e.TermsAcceptanceId);
            builder.Property(e => e.TermsType).HasMaxLength(20).IsRequired();
            builder.Property(e => e.Version).HasMaxLength(20).IsRequired();
            builder.HasIndex(e => new { e.UserId, e.TermsType, e.Version, e.CompetitionId });
            builder.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        }
    }
}
