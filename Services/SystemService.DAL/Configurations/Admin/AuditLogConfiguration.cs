using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Admin;

namespace SystemService.DAL.Configurations.Admin
{
    public class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
    {
        public void Configure(EntityTypeBuilder<AuditLog> builder)
        {
            builder.ToTable("AuditLogs");
            builder.HasKey(a => a.AuditLogId);

            builder.Property(a => a.ActorEmail).HasMaxLength(255);
            builder.Property(a => a.ActorRole).HasMaxLength(100);
            builder.Property(a => a.Action).HasMaxLength(80).IsRequired();
            builder.Property(a => a.EntityType).HasMaxLength(80).IsRequired();
            builder.Property(a => a.EntityId).HasMaxLength(100).IsRequired();
            builder.Property(a => a.Summary).HasMaxLength(500).IsRequired();
            builder.Property(a => a.CreatedAt).IsRequired();

            builder.HasIndex(a => a.CreatedAt).HasDatabaseName("IX_AuditLogs_CreatedAt");
            builder.HasIndex(a => new { a.Action, a.CreatedAt }).HasDatabaseName("IX_AuditLogs_Action_CreatedAt");

            builder.HasOne(a => a.ActorUser)
                   .WithMany()
                   .HasForeignKey(a => a.ActorUserId)
                   .OnDelete(DeleteBehavior.SetNull);
        }
    }
}
