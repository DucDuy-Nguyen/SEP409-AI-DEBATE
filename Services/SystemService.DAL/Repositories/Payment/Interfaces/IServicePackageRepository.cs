using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemService.DAL.Entities.Payment;

namespace SystemService.DAL.Repositories.Payment.Interfaces
{
    public interface IServicePackageRepository
    {
        Task<List<ServicePackage>> GetActiveByTypeAsync(string? packageType = null, CancellationToken cancellationToken = default);
        Task<ServicePackage?> GetActiveByCodeAsync(string packageCode, CancellationToken cancellationToken = default);
        Task<ServicePackage?> GetByCodeAsync(string packageCode, CancellationToken cancellationToken = default);
        Task<ServicePackage?> GetByIdAsync(int packageId, CancellationToken cancellationToken = default);
        Task<List<ServicePackage>> GetAllAsync(CancellationToken cancellationToken = default);
        Task<List<ServicePackage>> GetAllByTypeAsync(string? packageType = null, CancellationToken cancellationToken = default);
        Task<bool> HasReferencesAsync(int packageId, CancellationToken cancellationToken = default);
        Task AddAsync(ServicePackage package, CancellationToken cancellationToken = default);
        Task UpdateAsync(ServicePackage package, CancellationToken cancellationToken = default);
        Task DeleteAsync(ServicePackage package, CancellationToken cancellationToken = default);
    }
}
