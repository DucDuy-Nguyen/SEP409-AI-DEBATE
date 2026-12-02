using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Admin;

namespace SystemService.DAL.Configurations.Admin
{
    public class MonitoringEventConfiguration : IEntityTypeConfiguration<MonitoringEvent>
    {
        public void Configure(EntityTypeBuilder<MonitoringEvent> builder)
        {
            builder.ToTable("MonitoringEvents");
            builder.HasKey(m => m.MonitoringEventId);

            builder.Property(m => m.Source).HasMaxLength(50).IsRequired();
            builder.Property(m => m.EventType).HasMaxLength(80).IsRequired();
            builder.Property(m => m.ErrorCode).HasMaxLength(80).IsRequired();
            builder.Property(m => m.CorrelationId).HasMaxLength(100);
            builder.Property(m => m.Message).HasMaxLength(300).IsRequired();
            builder.Property(m => m.CreatedAt).IsRequired();

            builder.HasIndex(m => m.CreatedAt).HasDatabaseName("IX_MonitoringEvents_CreatedAt");
            builder.HasIndex(m => new { m.Source, m.CreatedAt }).HasDatabaseName("IX_MonitoringEvents_Source_CreatedAt");
        }
    }
}
