using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Payment;

namespace SystemService.DAL.Configurations.Payment
{
    public class PackageUsageTransactionConfiguration : IEntityTypeConfiguration<PackageUsageTransaction>
    {
        public void Configure(EntityTypeBuilder<PackageUsageTransaction> builder)
        {
            builder.ToTable("PackageUsageTransactions");
            builder.HasKey(u => u.UsageId);

            builder.Property(u => u.UsageType)
                   .HasMaxLength(30)
                   .IsRequired();

            builder.Property(u => u.ReferenceType)
                   .HasMaxLength(50)
                   .IsRequired();

            builder.Property(u => u.ReferenceId)
                   .IsRequired();

            builder.Property(u => u.Status)
                   .HasMaxLength(20)
                   .HasDefaultValue("CONSUMED")
                   .IsRequired();

            builder.Property(u => u.CreatedAt)
                   .HasDefaultValueSql("GETDATE()")
                   .IsRequired();

            builder.HasIndex(u => new { u.UsageType, u.ReferenceType, u.ReferenceId })
                   .IsUnique()
                   .HasFilter("[Status] = 'CONSUMED'")
                   .HasDatabaseName("UQ_PackageUsageTransactions_ActiveReference");

            builder.HasIndex(u => new { u.UserId, u.CreatedAt })
                   .HasDatabaseName("IX_PackageUsageTransactions_User_CreatedAt");

            builder.HasIndex(u => u.EntitlementId)
                   .HasDatabaseName("IX_PackageUsageTransactions_Entitlement");

            builder.HasOne(u => u.Entitlement)
                   .WithMany(e => e.UsageTransactions)
                   .HasForeignKey(u => u.EntitlementId)
                   .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(u => u.User)
                   .WithMany()
                   .HasForeignKey(u => u.UserId)
                   .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
