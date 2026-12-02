using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemService.DAL.Entities.Payment;

namespace SystemService.DAL.Repositories.Payment.Interfaces
{
    public interface IPaymentRepository
    {
        Task<PaymentTransaction> CreateAsync(PaymentTransaction payment, CancellationToken cancellationToken = default);
        Task<PaymentTransaction?> GetByIdAsync(long paymentId, CancellationToken cancellationToken = default);
        Task<PaymentTransaction?> GetByProviderOrderCodeAsync(string provider, long providerOrderCode, CancellationToken cancellationToken = default);
        Task<PaymentTransaction?> GetByProviderOrderCodeForUpdateAsync(string provider, long providerOrderCode, CancellationToken cancellationToken = default);
        Task<(List<PaymentTransaction> Items, int TotalCount)> GetUserPaymentsAsync(
            int userId,
            string? status = null,
            string? purpose = null,
            string? search = null,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            int page = 1,
            int pageSize = 20,
            CancellationToken cancellationToken = default,
            string? workspace = null);
        Task UpdateAsync(PaymentTransaction payment, CancellationToken cancellationToken = default);
    }
}
