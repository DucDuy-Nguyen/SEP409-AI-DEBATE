using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Payment;

namespace SystemService.DAL.Configurations.Payment
{
    public class AiHintUsageConfiguration : IEntityTypeConfiguration<AiHintUsage>
    {
        public void Configure(EntityTypeBuilder<AiHintUsage> builder)
        {
            builder.ToTable("AiHintUsages");
            builder.HasKey(e => e.AiHintUsageId);
            builder.Property(e => e.RequestId).HasMaxLength(100).IsRequired();
            builder.Property(e => e.Status).HasMaxLength(20).IsRequired();
            builder.HasIndex(e => new { e.DebateSessionId, e.UserId }).IsUnique();
        }
    }
}
