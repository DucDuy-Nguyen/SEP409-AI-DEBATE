using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SystemService.BLL.Services.Payment.Implementations
{
    public class SePayWebhookPayload
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }

        [JsonPropertyName("gateway")]
        public string? Gateway { get; set; }

        [JsonPropertyName("transactionDate")]
        public string? TransactionDate { get; set; }

        [JsonPropertyName("accountNumber")]
        public string? AccountNumber { get; set; }

        [JsonPropertyName("code")]
        public string? Code { get; set; }

        [JsonPropertyName("content")]
        public string? Content { get; set; }

        [JsonPropertyName("transferType")]
        public string? TransferType { get; set; }

        [JsonPropertyName("transferAmount")]
        public decimal TransferAmount { get; set; }

        [JsonPropertyName("accumulated")]
        public decimal? Accumulated { get; set; }

        [JsonPropertyName("subAccount")]
        public string? SubAccount { get; set; }

        [JsonPropertyName("referenceCode")]
        public string? ReferenceCode { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("isTest")]
        public bool? IsTest { get; set; }

        [JsonPropertyName("test")]
        public bool? Test { get; set; }

        [JsonPropertyName("environment")]
        public string? Environment { get; set; }
    }

    public static class SePayWebhookHelper
    {
        public const long MaxTimestampDriftSeconds = 300;

        /// <summary>
        /// Verifies SePay HMAC-SHA256 signature per official documentation:
        /// string_to_sign = "{timestamp}.{rawBody}", header = "sha256={hex}".
        /// </summary>
        public static bool VerifyHmacSignature(
            string rawBody,
            string? signatureHeader,
            string? timestampHeader,
            string? webhookSecret,
            out string failureReason,
            DateTimeOffset? nowUtc = null)
        {
            failureReason = string.Empty;

            if (string.IsNullOrWhiteSpace(webhookSecret))
            {
                failureReason = "SePay webhook secret is not configured.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(signatureHeader) || string.IsNullOrWhiteSpace(timestampHeader))
            {
                failureReason = "Missing X-SePay-Signature or X-SePay-Timestamp header.";
                return false;
            }

            if (!long.TryParse(timestampHeader.Trim(), out long tsSeconds))
            {
                failureReason = "Invalid X-SePay-Timestamp format.";
                return false;
            }

            var currentUnix = (nowUtc ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
            if (Math.Abs(currentUnix - tsSeconds) > MaxTimestampDriftSeconds)
            {
                failureReason = "Webhook timestamp outside allowed replay window.";
                return false;
            }

            string normalizedSig = signatureHeader.Trim();
            if (!normalizedSig.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase))
            {
                failureReason = "Unsupported signature format.";
                return false;
            }

            string providedHex = normalizedSig["sha256=".Length..].Trim().ToLowerInvariant();
            string stringToSign = $"{timestampHeader.Trim()}.{rawBody}";

            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(webhookSecret));
            byte[] computedBytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(stringToSign));
            string expectedHex = Convert.ToHexString(computedBytes).ToLowerInvariant();

            byte[] expectedAscii = Encoding.ASCII.GetBytes(expectedHex);
            byte[] providedAscii = Encoding.ASCII.GetBytes(providedHex);

            if (expectedAscii.Length != providedAscii.Length ||
                !CryptographicOperations.FixedTimeEquals(expectedAscii, providedAscii))
            {
                failureReason = "HMAC-SHA256 signature mismatch.";
                return false;
            }

            return true;
        }

        public static string BuildSignatureHeader(string rawBody, string timestamp, string webhookSecret)
        {
            string stringToSign = $"{timestamp}.{rawBody}";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(webhookSecret));
            byte[] hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(stringToSign));
            return "sha256=" + Convert.ToHexString(hash).ToLowerInvariant();
        }

        public static bool TryExtractOrderCode(
            SePayWebhookPayload payload,
            string prefix,
            out long orderCode,
            out string matchedCode)
        {
            orderCode = 0;
            matchedCode = string.Empty;

            string effectivePrefix = string.IsNullOrWhiteSpace(prefix) ? "ADPP" : prefix.Trim().ToUpperInvariant();
            var regex = new Regex($@"(?i)\b{Regex.Escape(effectivePrefix)}(\d{{10}})\b");

            foreach (var candidate in new[] { payload.Code, payload.Content, payload.Description })
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                var match = regex.Match(candidate);
                if (match.Success && long.TryParse(match.Groups[1].Value, out orderCode))
                {
                    matchedCode = $"{effectivePrefix}{match.Groups[1].Value}";
                    return true;
                }
            }

            return false;
        }

        public static string NormalizeDigitsOrUpper(string? value)
            => string.IsNullOrWhiteSpace(value)
                ? string.Empty
                : Regex.Replace(value.Trim(), @"[\s\-]+", "").ToUpperInvariant();

        public static string BuildVietQrUrl(
            string bankCode,
            string accountNumber,
            decimal amount,
            string paymentCode)
        {
            long intAmount = (long)Math.Round(amount, MidpointRounding.AwayFromZero);
            return $"https://qr.sepay.vn/img?acc={Uri.EscapeDataString(accountNumber.Trim())}" +
                   $"&bank={Uri.EscapeDataString(bankCode.Trim())}" +
                   $"&amount={intAmount}" +
                   $"&des={Uri.EscapeDataString(paymentCode)}" +
                   $"&template=compact";
        }
    }
}
