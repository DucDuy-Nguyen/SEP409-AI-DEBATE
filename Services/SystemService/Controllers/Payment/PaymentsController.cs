using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PayOS.Models.Webhooks;
using System;
using System.IO;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Payment.Interfaces;

namespace SystemService.Controllers.Payment
{
    [ApiController]
    [Route("api/payments")]
    public class PaymentsController : ControllerBase
    {
        private readonly IPaymentService _paymentService;

        public PaymentsController(IPaymentService paymentService)
        {
            _paymentService = paymentService;
        }

        private int? GetCurrentUserId()
        {
            var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (int.TryParse(userIdClaim, out int userId))
            {
                return userId;
            }
            return null;
        }

        [Authorize]
        [HttpPost("package-purchase")]
        public async Task<IActionResult> CreatePackagePurchasePayment(
            [FromBody] PackagePurchaseRequest request,
            CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (!userId.HasValue)
            {
                return Unauthorized(ApiResponse<PaymentLinkResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _paymentService.CreatePackagePurchasePaymentAsync(userId.Value, request, cancellationToken);
            if (!result.Success)
            {
                if (result.Code == "FORBIDDEN_PACKAGE_WORKSPACE")
                {
                    return StatusCode(StatusCodes.Status403Forbidden, result);
                }
                return BadRequest(result);
            }
            return Ok(result);
        }

        [AllowAnonymous]
        [HttpGet("custom-debate-passes/quote")]
        public async Task<IActionResult> GetCustomDebatePassesQuote(
            [FromQuery] decimal amountVnd,
            CancellationToken cancellationToken)
        {
            var result = await _paymentService.GetCustomDebatePassesQuoteAsync(amountVnd, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpPost("custom-debate-passes")]
        public async Task<IActionResult> CreateCustomDebatePassesPayment(
            [FromBody] CustomDebatePassesRequest request,
            CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (!userId.HasValue)
            {
                return Unauthorized(ApiResponse<PaymentLinkResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _paymentService.CreateCustomDebatePassesPaymentAsync(userId.Value, request, cancellationToken);
            if (!result.Success)
            {
                if (result.Code == "FORBIDDEN_PACKAGE_WORKSPACE")
                {
                    return StatusCode(StatusCodes.Status403Forbidden, result);
                }
                return BadRequest(result);
            }
            return Ok(result);
        }

        [AllowAnonymous]
        [HttpGet("custom-topup/quote")]
        public async Task<IActionResult> GetCustomTopUpQuote(
            [FromQuery] long creditAmount,
            CancellationToken cancellationToken)
        {
            var result = await _paymentService.GetCustomTopUpQuoteAsync(creditAmount, cancellationToken);
            return StatusCode(StatusCodes.Status410Gone, result);
        }

        [Authorize]
        [HttpPost("custom-topup")]
        public async Task<IActionResult> CreateCustomTopUpPayment(
            [FromBody] CustomTopUpRequest request,
            CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (!userId.HasValue)
            {
                return Unauthorized(ApiResponse<PaymentLinkResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _paymentService.CreateCustomTopUpPaymentAsync(userId.Value, request, cancellationToken);
            return StatusCode(StatusCodes.Status410Gone, result);
        }

        [Authorize]
        [HttpPost("top-up")]
        public async Task<IActionResult> CreateTopUpPayment([FromBody] TopUpRequest request, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (!userId.HasValue)
            {
                return Unauthorized(ApiResponse<PaymentLinkResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _paymentService.CreateTopUpPaymentAsync(userId.Value, request, cancellationToken);
            return StatusCode(StatusCodes.Status410Gone, result);
        }

        [Authorize]
        [HttpGet("me")]
        public async Task<IActionResult> GetMyPayments(
            [FromQuery] string? status = null,
            [FromQuery] string? purpose = null,
            [FromQuery] string? search = null,
            [FromQuery] DateTime? fromDate = null,
            [FromQuery] DateTime? toDate = null,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20,
            [FromQuery] string? workspace = null,
            CancellationToken cancellationToken = default)
        {
            var userId = GetCurrentUserId();
            if (!userId.HasValue)
            {
                return Unauthorized(ApiResponse<PagedPaymentHistoryResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _paymentService.GetMyPaymentsAsync(
                userId.Value, status, purpose, search, fromDate, toDate, page, pageSize, cancellationToken, workspace);
            return result.Success ? Ok(result) : BadRequest(result);
        }

        [Authorize]
        [HttpGet("{paymentId:long}")]
        public async Task<IActionResult> GetPaymentStatus(long paymentId, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (!userId.HasValue)
            {
                return Unauthorized(ApiResponse<PaymentStatusResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _paymentService.GetPaymentStatusAsync(userId.Value, paymentId, cancellationToken);
            if (!result.Success)
            {
                if (result.Message == "Access denied.")
                {
                    return Forbid();
                }
                if (result.Message == "Payment not found.")
                {
                    return NotFound(result);
                }
                return BadRequest(result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpGet("order/{orderCode:long}/status")]
        public async Task<IActionResult> GetPaymentStatusByOrderCode(long orderCode, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (!userId.HasValue)
            {
                return Unauthorized(ApiResponse<PaymentStatusResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _paymentService.GetPaymentStatusByOrderCodeAsync(userId.Value, orderCode, cancellationToken);
            if (!result.Success)
            {
                if (result.Message == "Access denied.")
                {
                    return Forbid();
                }
                if (result.Message == "Payment not found.")
                {
                    return NotFound(result);
                }
                return BadRequest(result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpPost("order/{orderCode:long}/cancel")]
        public async Task<IActionResult> CancelPaymentByOrderCode(long orderCode, CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (!userId.HasValue)
            {
                return Unauthorized(ApiResponse<PaymentStatusResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _paymentService.CancelPaymentByOrderCodeAsync(userId.Value, orderCode, cancellationToken);
            if (!result.Success)
            {
                if (result.Message == "Access denied.")
                {
                    return Forbid();
                }
                if (result.Message == "Payment not found.")
                {
                    return NotFound(result);
                }
                return BadRequest(result);
            }
            return Ok(result);
        }

        [Authorize]
        [HttpGet("providers")]
        public IActionResult GetProviders()
        {
            var providers = _paymentService.GetPaymentProvidersAvailability();
            return Ok(ApiResponse<PaymentProvidersResponse>.SuccessResponse(providers));
        }

        [AllowAnonymous]
        [HttpPost("payos/webhook")]
        public async Task<IActionResult> PayOSWebhook([FromBody] Webhook webhook, CancellationToken cancellationToken)
        {
            var result = await _paymentService.ProcessPayOSWebhookAsync(webhook, cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }

        [AllowAnonymous]
        [HttpPost("sepay/webhook")]
        public async Task<IActionResult> SePayWebhook(CancellationToken cancellationToken)
        {
            Request.EnableBuffering();
            string rawBody;
            using (var reader = new StreamReader(Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true))
            {
                rawBody = await reader.ReadToEndAsync(cancellationToken);
            }
            if (Request.Body.CanSeek)
            {
                Request.Body.Position = 0;
            }

            var signature = Request.Headers["X-SePay-Signature"].ToString();
            var timestamp = Request.Headers["X-SePay-Timestamp"].ToString();

            var result = await _paymentService.ProcessSePayWebhookAsync(rawBody, signature, timestamp, cancellationToken);
            if (!result.Success)
            {
                if (result.Code is "SEPAY_INVALID_SIGNATURE" or "SEPAY_DISABLED")
                {
                    return Unauthorized(result);
                }
                return BadRequest(result);
            }
            return Ok(result);
        }

        public sealed class ReconcileSePayRequest
        {
            public string? ProviderTransactionId { get; set; }
            public string? Reason { get; set; }
        }

        [Authorize(Roles = "Admin")]
        [HttpPost("admin/{paymentId:long}/reconcile-sepay")]
        public async Task<IActionResult> ReconcileSePayPayment(
            long paymentId,
            [FromBody] ReconcileSePayRequest? request,
            CancellationToken cancellationToken)
        {
            var userId = GetCurrentUserId();
            if (!userId.HasValue)
            {
                return Unauthorized(ApiResponse<PaymentStatusResponse>.FailureResponse("Unauthorized access."));
            }

            var result = await _paymentService.ReconcileSePayPaymentAsync(
                userId.Value,
                paymentId,
                request?.ProviderTransactionId,
                request?.Reason,
                cancellationToken);
            if (!result.Success)
            {
                return BadRequest(result);
            }
            return Ok(result);
        }
    }
}
