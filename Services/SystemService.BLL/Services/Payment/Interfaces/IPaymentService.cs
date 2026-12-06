using System;
using System.Threading;
using System.Threading.Tasks;
using PayOS.Models.Webhooks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Payment;

namespace SystemService.BLL.Services.Payment.Interfaces
{
    public interface IPaymentService
    {
        Task<ApiResponse<CustomDebatePassesQuoteResponse>> GetCustomDebatePassesQuoteAsync(decimal amountVnd, CancellationToken cancellationToken = default);
        Task<ApiResponse<PaymentLinkResponse>> CreatePackagePurchasePaymentAsync(int userId, PackagePurchaseRequest request, CancellationToken cancellationToken = default);
        Task<ApiResponse<PaymentLinkResponse>> CreateCustomDebatePassesPaymentAsync(int userId, CustomDebatePassesRequest request, CancellationToken cancellationToken = default);

        Task<ApiResponse<CustomTopUpQuoteResponse>> GetCustomTopUpQuoteAsync(long creditAmount, CancellationToken cancellationToken = default);
        Task<ApiResponse<PaymentLinkResponse>> CreateCustomTopUpPaymentAsync(int userId, CustomTopUpRequest request, CancellationToken cancellationToken = default);
        Task<ApiResponse<PaymentLinkResponse>> CreateTopUpPaymentAsync(int userId, TopUpRequest request, CancellationToken cancellationToken = default);
        Task<ApiResponse<PaymentStatusResponse>> GetPaymentStatusAsync(int userId, long paymentId, CancellationToken cancellationToken = default);
        Task<ApiResponse<PaymentStatusResponse>> GetPaymentStatusByOrderCodeAsync(int userId, long orderCode, CancellationToken cancellationToken = default);
        Task<ApiResponse<PagedPaymentHistoryResponse>> GetMyPaymentsAsync(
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
        Task<ApiResponse<PaymentStatusResponse>> CancelPaymentByOrderCodeAsync(int userId, long orderCode, CancellationToken cancellationToken = default);
        Task<ApiResponse<object>> ProcessPayOSWebhookAsync(Webhook webhook, CancellationToken cancellationToken = default);
        PaymentProvidersResponse GetPaymentProvidersAvailability();
        Task<ApiResponse<object>> ProcessSePayWebhookAsync(string rawBody, string? signatureHeader, string? timestampHeader, CancellationToken cancellationToken = default);
        Task<ApiResponse<PaymentStatusResponse>> ReconcileSePayPaymentAsync(int adminUserId, long paymentId, string? providerTransactionId, string? reason, CancellationToken cancellationToken = default);
    }
}
