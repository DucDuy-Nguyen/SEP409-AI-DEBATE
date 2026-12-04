using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Payment.Implementations;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Payment.Implementations;
using Xunit;

namespace SystemService.Tests.Payment
{
    public class AdminServicePackageTests
    {
        private static SystemDbContext CreateDb(string name)
        {
            var options = new DbContextOptionsBuilder<SystemDbContext>()
                .UseInMemoryDatabase(name)
                .Options;
            return new SystemDbContext(options);
        }

        [Fact]
        public async Task Create_GetAll_Patch_Delete_UnusedPackage_FullLifecycle()
        {
            await using var db = CreateDb(nameof(Create_GetAll_Patch_Delete_UnusedPackage_FullLifecycle));
            var repo = new ServicePackageRepository(db);
            var svc = new ServicePackageService(repo);

            // Create DEBATER package
            var createdDebater = await svc.CreatePackageAsync(new CreateServicePackageRequest
            {
                PackageCode = "debater_pro_20",
                PackageName = "Gói 20 lượt AI Debate",
                PackageType = "DEBATER",
                PriceVnd = 45000,
                GrantedUses = 20,
                IsActive = true
            });
            Assert.True(createdDebater.Success);
            Assert.NotNull(createdDebater.Data);
            Assert.Equal("DEBATER_PRO_20", createdDebater.Data!.PackageCode);
            Assert.Null(createdDebater.Data.CompetitionScale);

            // Create ORGANIZER package
            var createdOrg = await svc.CreatePackageAsync(new CreateServicePackageRequest
            {
                PackageCode = "org_med_3",
                PackageName = "Gói Tổ chức 3 giải Vừa",
                PackageType = "ORGANIZER",
                PriceVnd = 400000,
                GrantedUses = 3,
                CompetitionScale = "medium",
                IsActive = true
            });
            Assert.True(createdOrg.Success);
            Assert.Equal("MEDIUM", createdOrg.Data!.CompetitionScale);

            // Duplicate code fails
            var dup = await svc.CreatePackageAsync(new CreateServicePackageRequest
            {
                PackageCode = "DEBATER_PRO_20",
                PackageName = "Duplicate",
                PackageType = "DEBATER",
                PriceVnd = 10000,
                GrantedUses = 5
            });
            Assert.False(dup.Success);
            Assert.Equal("PACKAGE_CODE_EXISTS", dup.Code);

            // GetAll with type filter
            var allOrg = await svc.GetAllPackagesAsync("ORGANIZER");
            Assert.True(allOrg.Success);
            Assert.Single(allOrg.Data!);

            // Patch price & status
            var patched = await svc.PatchPackageAsync(createdDebater.Data.PackageId, new PatchServicePackageRequest
            {
                PriceVnd = 39000,
                IsActive = false
            });
            Assert.True(patched.Success);
            Assert.Equal(39000, patched.Data!.PriceVnd);
            Assert.False(patched.Data.IsActive);

            // Delete unused package -> hard deleted
            var deleted = await svc.DeletePackageAsync(createdDebater.Data.PackageId);
            Assert.True(deleted.Success);
            Assert.True(deleted.Data!.Deleted);
            Assert.False(deleted.Data.DeactivatedOnly);
            Assert.Null(await repo.GetByIdAsync(createdDebater.Data.PackageId));
        }

        [Fact]
        public async Task Delete_ReferencedPackage_DeactivatesInsteadOfHardDeleting()
        {
            await using var db = CreateDb(nameof(Delete_ReferencedPackage_DeactivatesInsteadOfHardDeleting));
            var pkg = new ServicePackage
            {
                PackageCode = "DEBATER_10",
                PackageName = "Gói 10 lượt",
                PackageType = "DEBATER",
                PriceVnd = 25000,
                GrantedUses = 10,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.ServicePackages.Add(pkg);
            await db.SaveChangesAsync();

            db.UserPackageEntitlements.Add(new UserPackageEntitlement
            {
                UserId = 1,
                PackageId = pkg.PackageId,
                EntitlementType = "DEBATE_PASS",
                GrantSource = "PAYOS",
                GrantedUses = 10,
                RemainingUses = 10,
                PurchasedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();

            var repo = new ServicePackageRepository(db);
            var svc = new ServicePackageService(repo);

            var res = await svc.DeletePackageAsync(pkg.PackageId);
            Assert.True(res.Success);
            Assert.False(res.Data!.Deleted);
            Assert.True(res.Data.DeactivatedOnly);

            var reloaded = await repo.GetByIdAsync(pkg.PackageId);
            Assert.NotNull(reloaded);
            Assert.False(reloaded!.IsActive);
        }

        [Fact]
        public async Task Create_OrganizerPackage_WithoutScale_Fails()
        {
            await using var db = CreateDb(nameof(Create_OrganizerPackage_WithoutScale_Fails));
            var svc = new ServicePackageService(new ServicePackageRepository(db));

            var res = await svc.CreatePackageAsync(new CreateServicePackageRequest
            {
                PackageCode = "ORG_NO_SCALE",
                PackageName = "Missing Scale",
                PackageType = "ORGANIZER",
                PriceVnd = 100000,
                GrantedUses = 1
            });

            Assert.False(res.Success);
        }
    }
}

