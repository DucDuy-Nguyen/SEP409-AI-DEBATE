using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SystemService.DAL.Entities.Payment;

namespace SystemService.DAL.Configurations.Payment
{
    public class ServicePackageConfiguration : IEntityTypeConfiguration<ServicePackage>
    {
        public void Configure(EntityTypeBuilder<ServicePackage> builder)
        {
            builder.ToTable("ServicePackages");
            builder.HasKey(sp => sp.PackageId);

            builder.Property(sp => sp.PackageCode)
                   .HasMaxLength(50)
                   .IsRequired();

            builder.Property(sp => sp.PackageName)
                   .HasMaxLength(150)
                   .IsRequired();

            builder.Property(sp => sp.PackageType)
                   .HasMaxLength(30)
                   .IsRequired();

            builder.Property(sp => sp.PriceVnd)
                   .HasColumnType("decimal(18,2)")
                   .IsRequired();

            builder.Property(sp => sp.GrantedUses)
                   .IsRequired();

            builder.Property(sp => sp.CompetitionScale)
                   .HasMaxLength(20);

            builder.Property(sp => sp.IsActive)
                   .HasDefaultValue(true)
                   .IsRequired();

            builder.Property(sp => sp.CreatedAt)
                   .HasDefaultValueSql("GETDATE()")
                   .IsRequired();

            builder.HasIndex(sp => sp.PackageCode)
                   .IsUnique()
                   .HasDatabaseName("UQ_ServicePackages_PackageCode");

            builder.HasIndex(sp => new { sp.PackageType, sp.IsActive })
                   .HasDatabaseName("IX_ServicePackages_Type_IsActive");
        }
    }
}
