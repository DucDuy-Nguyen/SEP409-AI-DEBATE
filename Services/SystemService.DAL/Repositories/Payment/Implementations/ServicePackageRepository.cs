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
    public class ServicePackageRepository : IServicePackageRepository
    {
        private readonly SystemDbContext _context;

        public ServicePackageRepository(SystemDbContext context)
        {
            _context = context;
        }

        public async Task<List<ServicePackage>> GetActiveByTypeAsync(string? packageType = null, CancellationToken cancellationToken = default)
        {
            var query = _context.ServicePackages
                .AsNoTracking()
                .Where(sp => sp.IsActive);

            if (!string.IsNullOrWhiteSpace(packageType))
            {
                var normalizedType = packageType.Trim().ToUpperInvariant();
                query = query.Where(sp => sp.PackageType == normalizedType);
            }

            return await query
                .OrderBy(sp => sp.PackageType)
                .ThenBy(sp => sp.PriceVnd)
                .ToListAsync(cancellationToken);
        }

        public async Task<ServicePackage?> GetActiveByCodeAsync(string packageCode, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(packageCode))
            {
                return null;
            }

            var normalizedCode = packageCode.Trim().ToUpperInvariant();
            return await _context.ServicePackages
                .AsNoTracking()
                .FirstOrDefaultAsync(sp => sp.PackageCode == normalizedCode && sp.IsActive, cancellationToken);
        }

        public async Task<ServicePackage?> GetByIdAsync(int packageId, CancellationToken cancellationToken = default)
        {
            return await _context.ServicePackages
                .FirstOrDefaultAsync(sp => sp.PackageId == packageId, cancellationToken);
        }

        public async Task<List<ServicePackage>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            return await _context.ServicePackages
                .AsNoTracking()
                .OrderBy(sp => sp.PackageType)
                .ThenBy(sp => sp.PriceVnd)
                .ToListAsync(cancellationToken);
        }

        public async Task AddAsync(ServicePackage package, CancellationToken cancellationToken = default)
        {
            await _context.ServicePackages.AddAsync(package, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task UpdateAsync(ServicePackage package, CancellationToken cancellationToken = default)
        {
            _context.ServicePackages.Update(package);
            await _context.SaveChangesAsync(cancellationToken);
        }
    }
}
