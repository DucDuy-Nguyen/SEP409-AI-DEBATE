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
    public class PaymentRepository : IPaymentRepository
    {
        private readonly SystemDbContext _context;

        public PaymentRepository(SystemDbContext context)
        {
            _context = context;
        }

        public async Task<PaymentTransaction> CreateAsync(PaymentTransaction payment, CancellationToken cancellationToken = default)
        {
            await _context.PaymentTransactions.AddAsync(payment, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
            return payment;
        }

        public async Task<PaymentTransaction?> GetByIdAsync(long paymentId, CancellationToken cancellationToken = default)
        {
            return await _context.PaymentTransactions
                .Include(pt => pt.Package)
                .Include(pt => pt.ServicePackage)
                .FirstOrDefaultAsync(pt => pt.PaymentId == paymentId, cancellationToken);
        }

        public async Task<PaymentTransaction?> GetByProviderOrderCodeAsync(string provider, long providerOrderCode, CancellationToken cancellationToken = default)
        {
            return await _context.PaymentTransactions
                .Include(pt => pt.Package)
                .Include(pt => pt.ServicePackage)
                .FirstOrDefaultAsync(pt => pt.Provider == provider && pt.ProviderOrderCode == providerOrderCode, cancellationToken);
        }

        public async Task<PaymentTransaction?> GetByProviderOrderCodeForUpdateAsync(string provider, long providerOrderCode, CancellationToken cancellationToken = default)
        {
            if (_context.Database.IsSqlServer())
            {
                return await _context.PaymentTransactions
                    .FromSqlInterpolated($"SELECT * FROM PaymentTransactions WITH (UPDLOCK, ROWLOCK) WHERE Provider = {provider} AND ProviderOrderCode = {providerOrderCode}")
                    .FirstOrDefaultAsync(cancellationToken);
            }

            return await _context.PaymentTransactions
                .FirstOrDefaultAsync(pt => pt.Provider == provider && pt.ProviderOrderCode == providerOrderCode, cancellationToken);
        }

        public async Task<(List<PaymentTransaction> Items, int TotalCount)> GetUserPaymentsAsync(
            int userId,
            string? status = null,
            string? purpose = null,
            string? search = null,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            int page = 1,
            int pageSize = 20,
            CancellationToken cancellationToken = default,
            string? workspace = null)
        {
            if (page < 1) page = 1;
            if (pageSize < 1) pageSize = 20;
            if (pageSize > 100) pageSize = 100;

            var query = _context.PaymentTransactions
                .AsNoTracking()
                .Include(pt => pt.Package)
                .Include(pt => pt.ServicePackage)
                .Include(pt => pt.Entitlement)
                .Where(pt => pt.UserId == userId);

            if (!string.IsNullOrWhiteSpace(status))
            {
                var normalizedStatus = status.Trim();
                query = query.Where(pt => pt.Status == normalizedStatus);
            }

            if (!string.IsNullOrWhiteSpace(purpose))
            {
                var normalizedPurpose = purpose.Trim();
                query = query.Where(pt => pt.PaymentPurpose == normalizedPurpose);
            }

            if (!string.IsNullOrWhiteSpace(workspace))
            {
                var ws = workspace.Trim().ToLowerInvariant();
                if (ws == "organizer")
                {
                    query = query.Where(pt => pt.PaymentPurpose == "ORGANIZER_PACKAGE");
                }
                else if (ws == "debater")
                {
                    query = query.Where(pt => pt.PaymentPurpose != "ORGANIZER_PACKAGE");
                }
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                if (long.TryParse(term, out var numericCode))
                {
                    query = query.Where(pt =>
                        pt.ProviderOrderCode == numericCode ||
                        pt.PaymentId == numericCode ||
                        (pt.ProviderTransactionId != null && pt.ProviderTransactionId.Contains(term)));
                }
                else
                {
                    query = query.Where(pt =>
                        (pt.ProviderTransactionId != null && pt.ProviderTransactionId.Contains(term)) ||
                        (pt.ServicePackage != null && (pt.ServicePackage.PackageName.Contains(term) || pt.ServicePackage.PackageCode.Contains(term))) ||
                        (pt.Package != null && (pt.Package.PackageName.Contains(term) || pt.Package.PackageCode.Contains(term))));
                }
            }

            if (fromDate.HasValue)
            {
                query = query.Where(pt => pt.CreatedAt >= fromDate.Value);
            }

            if (toDate.HasValue)
            {
                query = query.Where(pt => pt.CreatedAt <= toDate.Value);
            }

            int totalCount = await query.CountAsync(cancellationToken);
            var items = await query
                .OrderByDescending(pt => pt.CreatedAt)
                .ThenByDescending(pt => pt.PaymentId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            return (items, totalCount);
        }

        public async Task UpdateAsync(PaymentTransaction payment, CancellationToken cancellationToken = default)
        {
            _context.PaymentTransactions.Update(payment);
            await _context.SaveChangesAsync(cancellationToken);
        }
    }
}
