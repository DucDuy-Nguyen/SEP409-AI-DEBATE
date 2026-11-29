using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Payment;

namespace SystemService.DAL.Configurations.Payment
{
    public class UserPackageEntitlementConfiguration : IEntityTypeConfiguration<UserPackageEntitlement>
    {
        public void Configure(EntityTypeBuilder<UserPackageEntitlement> builder)
        {
            builder.ToTable("UserPackageEntitlements", t =>
            {
                t.HasCheckConstraint("CK_UserPackageEntitlements_RemainingUses", "[RemainingUses] >= 0 AND [RemainingUses] <= [GrantedUses]");
                t.HasCheckConstraint("CK_UserPackageEntitlements_GrantedUses", "[GrantedUses] > 0");
            });

            builder.HasKey(e => e.EntitlementId);

            builder.Property(e => e.GrantSource)
                   .HasMaxLength(30)
                   .HasDefaultValue("PAYOS")
                   .IsRequired();

            builder.Property(e => e.EntitlementType)
                   .HasMaxLength(30)
                   .IsRequired();

            builder.Property(e => e.GrantedUses)
                   .IsRequired();

            builder.Property(e => e.RemainingUses)
                   .IsRequired();

            builder.Property(e => e.CompetitionScale)
                   .HasMaxLength(20);

            builder.Property(e => e.PurchasedAt)
                   .HasDefaultValueSql("GETDATE()")
                   .IsRequired();

            builder.Property(e => e.RowVersion)
                   .IsRowVersion();

            builder.HasIndex(e => e.PaymentId)
                   .IsUnique()
                   .HasFilter("[PaymentId] IS NOT NULL")
                   .HasDatabaseName("UQ_UserPackageEntitlements_Payment");

            builder.HasIndex(e => new { e.UserId, e.EntitlementType, e.RemainingUses, e.ExpiresAt })
                   .HasDatabaseName("IX_UserPackageEntitlements_User_Type_Remaining");

            builder.HasOne(e => e.User)
                   .WithMany()
                   .HasForeignKey(e => e.UserId)
                   .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(e => e.ServicePackage)
                   .WithMany(sp => sp.UserEntitlements)
                   .HasForeignKey(e => e.PackageId)
                   .IsRequired(false)
                   .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(e => e.Payment)
                   .WithOne(pt => pt.Entitlement)
                   .HasForeignKey<UserPackageEntitlement>(e => e.PaymentId)
                   .IsRequired(false)
                   .OnDelete(DeleteBehavior.Restrict);
        }
    }
}
