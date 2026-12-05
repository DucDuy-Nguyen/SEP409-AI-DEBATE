using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PayOS.Models.Webhooks;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Payment.Implementations;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.BLL.Services.Payment.Models;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Payment.Implementations;
using Xunit;

namespace SystemService.Tests.Payment
{
    public class SePayPaymentTests : IDisposable
    {
        private readonly string _dbName = $"SePayTests_{Guid.NewGuid():N}";
        private readonly List<SystemDbContext> _contexts = new();

        public SePayPaymentTests()
        {
            using var ctx = CreateContext();
            ctx.Users.Add(new User
            {
                UserId = 1,
                FullName = "Debater Test",
                Email = "debater@test.local",
                IsActive = true
            });
            ctx.ServicePackages.Add(new ServicePackage
            {
                PackageId = 1,
                PackageCode = "DEBATER_PRO",
                PackageName = "Gói Debater Pro",
                PackageType = PackageConstants.PackageTypeDebater,
                PriceVnd = 49000,
                GrantedUses = 25,
                IsActive = true
            });
            ctx.ServicePackages.Add(new ServicePackage
            {
                PackageId = 2,
                PackageCode = "ORG_SMALL",
                PackageName = "Gói Tổ Chức Nhỏ",
                PackageType = PackageConstants.PackageTypeOrganizer,
                PriceVnd = 19000,
                GrantedUses = 1,
                CompetitionScale = "SMALL",
                IsActive = true
            });
            ctx.SaveChanges();
        }

        public void Dispose()
        {
            foreach (var c in _contexts) c.Dispose();
        }

        private SystemDbContext CreateContext()
        {
            var opts = new DbContextOptionsBuilder<SystemDbContext>()
                .UseInMemoryDatabase(_dbName)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var ctx = new SystemDbContext(opts);
            _contexts.Add(ctx);
            return ctx;
        }

        private static SePayOptions DefaultEnabledOptions => new()
        {
            Enabled = true,
            BankCode = "ACB",
            AccountNumber = "123456789",
            AccountName = "NGUYEN VAN A",
            WebhookSecret = "super-secret-webhook-key-2026",
            PaymentCodePrefix = "ADPP",
            PaymentExpirationMinutes = 15
        };

        private sealed class FakePayOsGateway : IPaymentGateway
        {
            public string ProviderName => "PayOS";
            public int CreateCalls { get; private set; }

            public Task<PaymentGatewayResult> CreatePaymentLinkAsync(PaymentLinkArgs args, CancellationToken ct = default)
            {
                CreateCalls++;
                return Task.FromResult(new PaymentGatewayResult { Success = true, CheckoutUrl = "https://payos.test/checkout" });
            }

            public Task<WebhookVerificationResult> VerifyWebhookAsync(Webhook webhook, CancellationToken ct = default)
                => Task.FromResult(new WebhookVerificationResult { IsValid = false });

            public Task<PaymentGatewayOrderInfo> GetPaymentLinkInformationAsync(long orderCode, CancellationToken ct = default)
                => Task.FromResult(new PaymentGatewayOrderInfo { Success = false });
        }

        private sealed class SpyCreditNotifier : ICreditRealtimeNotifier
        {
            public List<(int UserId, string EntitlementType, int GrantedUses, long? PaymentId)> EntitlementEvents { get; } = new();

            public Task NotifyCreditBalanceUpdatedAsync(int userId, long newBalance, long oldBalance, long delta, long? transactionId, string? referenceId = null, string? reason = null, CancellationToken ct = default)
                => Task.CompletedTask;

            public Task NotifyCreditTransactionCreatedAsync(int userId, object transactionDto, CancellationToken ct = default)
                => Task.CompletedTask;

            public Task NotifyEntitlementUpdatedAsync(int userId, string entitlementType, int usesChanged, long? paymentId = null, string? competitionScale = null, string? reason = null, CancellationToken cancellationToken = default)
            {
                EntitlementEvents.Add((userId, entitlementType, usesChanged, paymentId));
                return Task.CompletedTask;
            }
        }

        private PaymentService BuildService(
            SystemDbContext db,
            SePayOptions? options = null,
            FakePayOsGateway? payOs = null,
            SpyCreditNotifier? notifier = null)
        {
            var cfg = new ConfigurationBuilder().Build();
            return new PaymentService(
                db,
                new WalletRepository(db),
                new CreditPackageRepository(db),
                new PaymentRepository(db),
                payOs ?? new FakePayOsGateway(),
                cfg,
                NullLogger<PaymentService>.Instance,
                creditNotifier: notifier,
                servicePackageRepository: new ServicePackageRepository(db),
                entitlementRepository: new EntitlementRepository(db),
                sePayOptions: Options.Create(options ?? DefaultEnabledOptions));
        }

        [Fact]
        public async Task SePay_DisabledByDefault_RejectsCheckoutAndWebhook()
        {
            await using var db = CreateContext();
            var svc = BuildService(db, new SePayOptions { Enabled = false });

            Assert.False(svc.GetPaymentProvidersAvailability().SePay.Enabled);

            var createRes = await svc.CreatePackagePurchasePaymentAsync(1, new PackagePurchaseRequest
            {
                PackageCode = "DEBATER_PRO",
                Provider = "SePay"
            });
            Assert.False(createRes.Success);

            var webhookRes = await svc.ProcessSePayWebhookAsync("{}", "sha256=abc", "1700000000");
            Assert.False(webhookRes.Success);
            Assert.Equal("SEPAY_DISABLED", webhookRes.Code);
        }

        [Fact]
        public async Task CreateSePayOrder_GeneratesTenDigitCodeAndVietQr_WithoutCallingPayOs()
        {
            await using var db = CreateContext();
            var payOs = new FakePayOsGateway();
            var svc = BuildService(db, DefaultEnabledOptions, payOs);

            var res = await svc.CreatePackagePurchasePaymentAsync(1, new PackagePurchaseRequest
            {
                PackageCode = "DEBATER_PRO",
                Provider = "SePay"
            });

            Assert.True(res.Success);
            Assert.Equal(0, payOs.CreateCalls);
            Assert.Equal("SePay", res.Data!.Provider);
            Assert.Null(res.Data.CheckoutUrl);
            Assert.Matches(@"^ADPP\d{10}$", res.Data.PaymentCode!);
            Assert.Equal("ACB", res.Data.BankCode);
            Assert.Equal("123456789", res.Data.AccountNumber);
            Assert.Equal("NGUYEN VAN A", res.Data.AccountName);
            Assert.Contains("https://qr.sepay.vn/img?", res.Data.QrCode);
            Assert.Contains($"des={res.Data.PaymentCode}", res.Data.QrCode);
            Assert.NotNull(res.Data.ExpiredAt);
        }

        [Fact]
        public async Task SePayWebhook_ValidHmac_SettlesOnce_GrantsEntitlement_AndRejectsTamperedOrTestMode()
        {
            await using var db = CreateContext();
            var notifier = new SpyCreditNotifier();
            var svc = BuildService(db, DefaultEnabledOptions, notifier: notifier);

            var created = await svc.CreatePackagePurchasePaymentAsync(1, new PackagePurchaseRequest
            {
                PackageCode = "DEBATER_PRO",
                Provider = "SePay"
            });
            Assert.True(created.Success);
            string code = created.Data!.PaymentCode!;

            // 1. Invalid HMAC is rejected
            string ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            string validBody = JsonSerializer.Serialize(new
            {
                id = 99001L,
                gateway = "ACB",
                accountNumber = "123456789",
                code,
                content = $"Thanh toan {code}",
                transferType = "in",
                transferAmount = 49000m,
                referenceCode = "FT26001"
            });
            var badSig = await svc.ProcessSePayWebhookAsync(validBody, "sha256=0000deadbeef", ts);
            Assert.False(badSig.Success);
            Assert.Equal("SEPAY_INVALID_SIGNATURE", badSig.Code);

            // 2. Test mode payload with valid HMAC is rejected and grants 0 entitlements
            string testBody = JsonSerializer.Serialize(new
            {
                id = 99002L,
                gateway = "ACB",
                accountNumber = "123456789",
                code,
                content = code,
                transferType = "in",
                transferAmount = 49000m,
                isTest = true
            });
            string testSig = SePayWebhookHelper.BuildSignatureHeader(testBody, ts, DefaultEnabledOptions.WebhookSecret);
            var testRes = await svc.ProcessSePayWebhookAsync(testBody, testSig, ts);
            Assert.False(testRes.Success);
            Assert.Equal("SEPAY_TEST_MODE_REJECTED", testRes.Code);
            Assert.Empty(db.UserPackageEntitlements);

            // 3. Valid live webhook settles and grants 25 passes + SignalR
            string goodSig = SePayWebhookHelper.BuildSignatureHeader(validBody, ts, DefaultEnabledOptions.WebhookSecret);
            var settleRes = await svc.ProcessSePayWebhookAsync(validBody, goodSig, ts);
            Assert.True(settleRes.Success);

            var payment = await db.PaymentTransactions.FindAsync(created.Data.PaymentId);
            Assert.Equal("Paid", payment!.Status);
            Assert.Single(db.UserPackageEntitlements);
            Assert.Equal(25, db.UserPackageEntitlements.Single().RemainingUses);
            Assert.Single(notifier.EntitlementEvents);

            // 4. Duplicate webhook is idempotent (still 1 entitlement, 1 SignalR push)
            var dupRes = await svc.ProcessSePayWebhookAsync(validBody, goodSig, ts);
            Assert.True(dupRes.Success);
            Assert.Single(db.UserPackageEntitlements);
            Assert.Single(notifier.EntitlementEvents);
        }

        [Fact]
        public async Task SePayWebhook_AmountMismatchAndLatePayment_RecordForReconciliationWithoutGrant()
        {
            await using var db = CreateContext();
            var svc = BuildService(db, DefaultEnabledOptions);

            // Order 1: Underpaid -> AmountMismatch
            var o1 = await svc.CreatePackagePurchasePaymentAsync(1, new PackagePurchaseRequest
            {
                PackageCode = "ORG_SMALL",
                Provider = "SePay"
            });
            string ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            string mismatchBody = JsonSerializer.Serialize(new
            {
                id = 99010L,
                gateway = "ACB",
                accountNumber = "123456789",
                content = $"CK {o1.Data!.PaymentCode}",
                transferType = "in",
                transferAmount = 10000m
            });
            var mismatchSig = SePayWebhookHelper.BuildSignatureHeader(mismatchBody, ts, DefaultEnabledOptions.WebhookSecret);
            var mismatchRes = await svc.ProcessSePayWebhookAsync(mismatchBody, mismatchSig, ts);
            Assert.True(mismatchRes.Success);
            Assert.Equal("AmountMismatch", (await db.PaymentTransactions.FindAsync(o1.Data.PaymentId))!.Status);
            Assert.Empty(db.UserPackageEntitlements);

            // Order 2: Expired -> LatePayment
            var o2 = await svc.CreatePackagePurchasePaymentAsync(1, new PackagePurchaseRequest
            {
                PackageCode = "ORG_SMALL",
                Provider = "SePay"
            });
            var p2 = await db.PaymentTransactions.FindAsync(o2.Data!.PaymentId);
            p2!.ExpiredAt = DateTime.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();

            string lateBody = JsonSerializer.Serialize(new
            {
                id = 99011L,
                gateway = "ACB",
                accountNumber = "123456789",
                content = o2.Data.PaymentCode,
                transferType = "in",
                transferAmount = 19000m
            });
            var lateSig = SePayWebhookHelper.BuildSignatureHeader(lateBody, ts, DefaultEnabledOptions.WebhookSecret);
            var lateRes = await svc.ProcessSePayWebhookAsync(lateBody, lateSig, ts);
            Assert.True(lateRes.Success);
            var stored2 = await db.PaymentTransactions.FindAsync(o2.Data.PaymentId);
            Assert.Equal("LatePayment", stored2!.Status);
            Assert.Equal("SEPAY-99011", stored2.ProviderTransactionId);
            Assert.Empty(db.UserPackageEntitlements);
        }

        [Fact]
        public async Task SePayWebhook_OnCancelledOrder_RecordsProviderTx_AndAdminReconcileSettlesOnce()
        {
            await using var db = CreateContext();
            var notifier = new SpyCreditNotifier();
            var svc = BuildService(db, DefaultEnabledOptions, notifier: notifier);

            var created = await svc.CreatePackagePurchasePaymentAsync(1, new PackagePurchaseRequest
            {
                PackageCode = "DEBATER_PRO",
                Provider = "SePay"
            });
            Assert.True(created.Success);

            // User cancels order before webhook arrives
            var cancelled = await svc.CancelPaymentByOrderCodeAsync(1, created.Data!.ProviderOrderCode);
            Assert.True(cancelled.Success);
            Assert.Equal("Cancelled", cancelled.Data!.Status);

            // Real HMAC-verified webhook arrives later -> records ProviderTransactionId, does NOT auto-grant
            string ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            string body = JsonSerializer.Serialize(new
            {
                id = 99022L,
                gateway = "ACB",
                accountNumber = "123456789",
                content = $"CK {created.Data.PaymentCode}",
                transferType = "in",
                transferAmount = 49000m,
                referenceCode = "FT26099"
            });
            var sig = SePayWebhookHelper.BuildSignatureHeader(body, ts, DefaultEnabledOptions.WebhookSecret);
            var whRes = await svc.ProcessSePayWebhookAsync(body, sig, ts);
            Assert.True(whRes.Success);

            var stored = await db.PaymentTransactions.FindAsync(created.Data.PaymentId);
            Assert.Equal("Cancelled", stored!.Status);
            Assert.Equal("SEPAY-99022-FT26099", stored.ProviderTransactionId);
            Assert.Empty(db.UserPackageEntitlements);

            // Admin reconciles verified transaction -> settles Paid, grants 25 passes once, pushes SignalR
            var recRes = await svc.ReconcileSePayPaymentAsync(99, created.Data.PaymentId, null, "Verified on SePay ACB");
            Assert.True(recRes.Success);
            Assert.Equal("Paid", recRes.Data!.Status);
            Assert.Single(db.UserPackageEntitlements);
            Assert.Equal(25, db.UserPackageEntitlements.Single().RemainingUses);
            Assert.Single(notifier.EntitlementEvents);

            // Repeat reconcile is idempotent
            var recRes2 = await svc.ReconcileSePayPaymentAsync(99, created.Data.PaymentId, null, "Duplicate");
            Assert.True(recRes2.Success);
            Assert.Single(db.UserPackageEntitlements);
            Assert.Single(notifier.EntitlementEvents);
        }
    }
}
