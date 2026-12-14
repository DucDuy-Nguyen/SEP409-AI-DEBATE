using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemService.DAL.Entities.Payment;

namespace SystemService.DAL.Repositories.Payment.Interfaces
{
    public interface IEntitlementRepository
    {
        Task<UserPackageEntitlement?> GetByPaymentIdAsync(long paymentId, CancellationToken cancellationToken = default);
        Task AddEntitlementAsync(UserPackageEntitlement entitlement, CancellationToken cancellationToken = default);
        Task UpdateEntitlementAsync(UserPackageEntitlement entitlement, CancellationToken cancellationToken = default);

        Task<List<UserPackageEntitlement>> GetUserEntitlementsAsync(int userId, string entitlementType, bool onlyActiveWithRemaining = true, CancellationToken cancellationToken = default);
        Task<List<UserPackageEntitlement>> GetAvailableDebatePassEntitlementsForUpdateAsync(int userId, DateTime nowUtc, CancellationToken cancellationToken = default);
        Task<List<UserPackageEntitlement>> GetAvailableOrganizerEntitlementsForUpdateAsync(int userId, IReadOnlyCollection<string> eligibleScales, DateTime nowUtc, CancellationToken cancellationToken = default);

        Task<PackageUsageTransaction?> GetActiveUsageByReferenceAsync(string usageType, string referenceType, long referenceId, CancellationToken cancellationToken = default);
        Task<PackageUsageTransaction?> GetLatestUsageByReferenceAsync(string usageType, string referenceType, long referenceId, CancellationToken cancellationToken = default);
        Task AddUsageTransactionAsync(PackageUsageTransaction usage, CancellationToken cancellationToken = default);
        Task UpdateUsageTransactionAsync(PackageUsageTransaction usage, CancellationToken cancellationToken = default);
        Task<UserPackageEntitlement?> GetEntitlementByIdForUpdateAsync(long entitlementId, CancellationToken cancellationToken = default);

        Task<(List<PackageUsageTransaction> Items, int TotalCount)> GetUsageHistoryAsync(int userId, int page, int pageSize, string? usageType = null, CancellationToken cancellationToken = default);

        Task<AdminEntitlementGrant?> GetAdminGrantByRequestIdAsync(string requestId, CancellationToken cancellationToken = default);
        Task AddAdminGrantAsync(AdminEntitlementGrant grant, CancellationToken cancellationToken = default);
        Task<(List<AdminEntitlementGrant> Items, int TotalCount)> GetAdminGrantsAsync(int? targetUserId, int page, int pageSize, CancellationToken cancellationToken = default);
    }
}
