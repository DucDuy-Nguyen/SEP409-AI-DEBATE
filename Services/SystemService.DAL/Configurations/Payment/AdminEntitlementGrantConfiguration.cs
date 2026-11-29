using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Payment;

namespace SystemService.DAL.Configurations.Payment
{
    public class AdminEntitlementGrantConfiguration : IEntityTypeConfiguration<AdminEntitlementGrant>
    {
        public void Configure(EntityTypeBuilder<AdminEntitlementGrant> builder)
        {
            builder.ToTable("AdminEntitlementGrants", t =>
            {
                t.HasCheckConstraint("CK_AdminEntitlementGrants_Amount", "[Amount] > 0");
            });

            builder.HasKey(g => g.GrantId);

            builder.Property(g => g.EntitlementType)
                   .HasMaxLength(30)
                   .IsRequired();

            builder.Property(g => g.Amount)
                   .IsRequired();

            builder.Property(g => g.CompetitionScale)
                   .HasMaxLength(20);

            builder.Property(g => g.Reason)
                   .HasMaxLength(500)
                   .IsRequired();

            builder.Property(g => g.RequestId)
                   .HasMaxLength(100)
                   .IsRequired();

            builder.Property(g => g.GrantedAt)
                   .HasDefaultValueSql("GETDATE()")
                   .IsRequired();

            builder.HasIndex(g => g.RequestId)
                   .IsUnique()
                   .HasDatabaseName("UQ_AdminEntitlementGrants_RequestId");

            builder.HasIndex(g => new { g.TargetUserId, g.GrantedAt })
                   .HasDatabaseName("IX_AdminEntitlementGrants_TargetUser_GrantedAt");

            builder.HasOne(g => g.AdminUser)
                   .WithMany()
                   .HasForeignKey(g => g.AdminUserId)
                   .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(g => g.TargetUser)
                   .WithMany()
                   .HasForeignKey(g => g.TargetUserId)
                   .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(g => g.Entitlement)
                   .WithOne(e => e.AdminGrant)
                   .HasForeignKey<AdminEntitlementGrant>(g => g.EntitlementId)
                   .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
