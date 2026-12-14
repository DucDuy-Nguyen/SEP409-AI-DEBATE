using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Payment.Interfaces;

namespace SystemService.DAL.Repositories.Payment.Implementations
{
    public class EntitlementRepository : IEntitlementRepository
    {
        private readonly SystemDbContext _context;

        public EntitlementRepository(SystemDbContext context)
        {
            _context = context;
        }

        public async Task<UserPackageEntitlement?> GetByPaymentIdAsync(long paymentId, CancellationToken cancellationToken = default)
        {
            return await _context.UserPackageEntitlements
                .FirstOrDefaultAsync(e => e.PaymentId == paymentId, cancellationToken);
        }

        public async Task AddEntitlementAsync(UserPackageEntitlement entitlement, CancellationToken cancellationToken = default)
        {
            await _context.UserPackageEntitlements.AddAsync(entitlement, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task UpdateEntitlementAsync(UserPackageEntitlement entitlement, CancellationToken cancellationToken = default)
        {
            _context.UserPackageEntitlements.Update(entitlement);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task<List<UserPackageEntitlement>> GetUserEntitlementsAsync(
            int userId,
            string entitlementType,
            bool onlyActiveWithRemaining = true,
            CancellationToken cancellationToken = default)
        {
            var nowUtc = DateTime.UtcNow;
            var query = _context.UserPackageEntitlements
                .AsNoTracking()
                .Include(e => e.ServicePackage)
                .Where(e => e.UserId == userId && e.EntitlementType == entitlementType);

            if (onlyActiveWithRemaining)
            {
                query = query.Where(e => e.RemainingUses > 0 && (e.ExpiresAt == null || e.ExpiresAt > nowUtc));
            }

            return await query
                .OrderBy(e => e.ExpiresAt == null ? 1 : 0)
                .ThenBy(e => e.ExpiresAt)
                .ThenBy(e => e.PurchasedAt)
                .ThenBy(e => e.EntitlementId)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<UserPackageEntitlement>> GetAvailableDebatePassEntitlementsForUpdateAsync(
            int userId,
            DateTime nowUtc,
            CancellationToken cancellationToken = default)
        {
            if (_context.Database.IsSqlServer())
            {
                return await _context.UserPackageEntitlements
                    .FromSqlInterpolated($@"
                        SELECT * FROM UserPackageEntitlements WITH (UPDLOCK, ROWLOCK)
                        WHERE UserId = {userId}
                          AND EntitlementType = 'DEBATE_PASS'
                          AND RemainingUses > 0
                          AND (ExpiresAt IS NULL OR ExpiresAt > {nowUtc})")
                    .OrderBy(e => e.ExpiresAt == null ? 1 : 0)
                    .ThenBy(e => e.ExpiresAt)
                    .ThenBy(e => e.PurchasedAt)
                    .ThenBy(e => e.EntitlementId)
                    .ToListAsync(cancellationToken);
            }

            return await _context.UserPackageEntitlements
                .Where(e => e.UserId == userId
                    && e.EntitlementType == "DEBATE_PASS"
                    && e.RemainingUses > 0
                    && (e.ExpiresAt == null || e.ExpiresAt > nowUtc))
                .OrderBy(e => e.ExpiresAt == null ? 1 : 0)
                .ThenBy(e => e.ExpiresAt)
                .ThenBy(e => e.PurchasedAt)
                .ThenBy(e => e.EntitlementId)
                .ToListAsync(cancellationToken);
        }

        public async Task<List<UserPackageEntitlement>> GetAvailableOrganizerEntitlementsForUpdateAsync(
            int userId,
            IReadOnlyCollection<string> eligibleScales,
            DateTime nowUtc,
            CancellationToken cancellationToken = default)
        {
            if (_context.Database.IsSqlServer())
            {
                var candidates = await _context.UserPackageEntitlements
                    .FromSqlInterpolated($@"
                        SELECT * FROM UserPackageEntitlements WITH (UPDLOCK, ROWLOCK)
                        WHERE UserId = {userId}
                          AND EntitlementType = 'ORGANIZER_RIGHT'
                          AND RemainingUses > 0
                          AND (ExpiresAt IS NULL OR ExpiresAt > {nowUtc})")
                    .ToListAsync(cancellationToken);

                return candidates
                    .Where(e => e.CompetitionScale != null && eligibleScales.Contains(e.CompetitionScale))
                    .ToList();
            }

            return await _context.UserPackageEntitlements
                .Where(e => e.UserId == userId
                    && e.EntitlementType == "ORGANIZER_RIGHT"
                    && e.RemainingUses > 0
                    && (e.ExpiresAt == null || e.ExpiresAt > nowUtc)
                    && e.CompetitionScale != null
                    && eligibleScales.Contains(e.CompetitionScale))
                .ToListAsync(cancellationToken);
        }

        public async Task<PackageUsageTransaction?> GetActiveUsageByReferenceAsync(
            string usageType,
            string referenceType,
            long referenceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.PackageUsageTransactions
                .FirstOrDefaultAsync(u =>
                    u.UsageType == usageType
                    && u.ReferenceType == referenceType
                    && u.ReferenceId == referenceId
                    && u.Status == "CONSUMED",
                    cancellationToken);
        }

        public async Task<PackageUsageTransaction?> GetLatestUsageByReferenceAsync(
            string usageType,
            string referenceType,
            long referenceId,
            CancellationToken cancellationToken = default)
        {
            return await _context.PackageUsageTransactions
                .OrderByDescending(u => u.UsageId)
                .FirstOrDefaultAsync(u =>
                    u.UsageType == usageType
                    && u.ReferenceType == referenceType
                    && u.ReferenceId == referenceId,
                    cancellationToken);
        }

        public async Task AddUsageTransactionAsync(PackageUsageTransaction usage, CancellationToken cancellationToken = default)
        {
            await _context.PackageUsageTransactions.AddAsync(usage, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task UpdateUsageTransactionAsync(PackageUsageTransaction usage, CancellationToken cancellationToken = default)
        {
            _context.PackageUsageTransactions.Update(usage);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task<UserPackageEntitlement?> GetEntitlementByIdForUpdateAsync(long entitlementId, CancellationToken cancellationToken = default)
        {
            if (_context.Database.IsSqlServer())
            {
                return await _context.UserPackageEntitlements
                    .FromSqlInterpolated($"SELECT * FROM UserPackageEntitlements WITH (UPDLOCK, ROWLOCK) WHERE EntitlementId = {entitlementId}")
                    .FirstOrDefaultAsync(cancellationToken);
            }

            return await _context.UserPackageEntitlements
                .FirstOrDefaultAsync(e => e.EntitlementId == entitlementId, cancellationToken);
        }

        public async Task<(List<PackageUsageTransaction> Items, int TotalCount)> GetUsageHistoryAsync(
            int userId,
            int page,
            int pageSize,
            string? usageType = null,
            CancellationToken cancellationToken = default)
        {
            if (page < 1) page = 1;
            if (pageSize < 1) pageSize = 20;
            if (pageSize > 100) pageSize = 100;

            var query = _context.PackageUsageTransactions
                .AsNoTracking()
                .Include(u => u.Entitlement)
                    .ThenInclude(e => e!.ServicePackage)
                .Where(u => u.UserId == userId);

            if (!string.IsNullOrWhiteSpace(usageType))
            {
                query = query.Where(u => u.UsageType == usageType);
            }

            int totalCount = await query.CountAsync(cancellationToken);
            var items = await query
                .OrderByDescending(u => u.CreatedAt)
                .ThenByDescending(u => u.UsageId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            return (items, totalCount);
        }

        public async Task<AdminEntitlementGrant?> GetAdminGrantByRequestIdAsync(
            string requestId,
            CancellationToken cancellationToken = default)
        {
            return await _context.AdminEntitlementGrants
                .Include(g => g.TargetUser)
                .FirstOrDefaultAsync(g => g.RequestId == requestId, cancellationToken);
        }

        public async Task AddAdminGrantAsync(AdminEntitlementGrant grant, CancellationToken cancellationToken = default)
        {
            await _context.AdminEntitlementGrants.AddAsync(grant, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task<(List<AdminEntitlementGrant> Items, int TotalCount)> GetAdminGrantsAsync(
            int? targetUserId,
            int page,
            int pageSize,
            CancellationToken cancellationToken = default)
        {
            if (page < 1) page = 1;
            if (pageSize < 1) pageSize = 20;
            if (pageSize > 100) pageSize = 100;

            var query = _context.AdminEntitlementGrants
                .AsNoTracking()
                .Include(g => g.TargetUser)
                .AsQueryable();

            if (targetUserId.HasValue)
            {
                query = query.Where(g => g.TargetUserId == targetUserId.Value);
            }

            int totalCount = await query.CountAsync(cancellationToken);
            var items = await query
                .OrderByDescending(g => g.GrantedAt)
                .ThenByDescending(g => g.GrantId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            return (items, totalCount);
        }
    }
}
