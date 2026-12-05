using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Payment.Interfaces;

namespace SystemService.BLL.Services.Payment.Implementations
{
    public class RewardService : IRewardService
    {
        private readonly SystemDbContext _context;
        private readonly IRewardRepository _rewardRepository;
        private readonly IWalletRepository _walletRepository;
        private readonly ILogger<RewardService> _logger;
        private readonly ICreditRealtimeNotifier? _creditNotifier;
        private readonly IEntitlementRepository? _entitlementRepository;

        public const string RuleDailyLogin = "DAILY_LOGIN";
        public const string RuleFirstLogin = "FIRST_LOGIN";
        public const long DailyStreakDay1Amount = 100;
        public const long DailyStreakDay2PlusAmount = 200;

        private static DateOnly TodayVnDate() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

        private async Task<(bool ClaimedToday, int CurrentStreak, int NextStreakNumber, long TodayAmount, int StreakDayInWeek, List<DailyRewardStepDto> WeeklySteps)>
            ComputeDailyStreakAsync(int userId, int ruleId, DateOnly today, CancellationToken ct)
        {
            var claimedKeys = (await _context.RewardClaims
                .AsNoTracking()
                .Where(c => c.UserId == userId && c.RuleId == ruleId)
                .Select(c => c.ClaimKey)
                .ToListAsync(ct))
                .ToHashSet(StringComparer.Ordinal);

            var todayKey = today.ToString("yyyy-MM-dd");
            bool claimedToday = claimedKeys.Contains(todayKey);

            int streakEndingYesterday = 0;
            var cursor = today.AddDays(-1);
            while (claimedKeys.Contains(cursor.ToString("yyyy-MM-dd")))
            {
                streakEndingYesterday++;
                cursor = cursor.AddDays(-1);
            }

            int currentStreak = claimedToday ? streakEndingYesterday + 1 : streakEndingYesterday;
            int nextStreakNumber = claimedToday ? currentStreak : streakEndingYesterday + 1;
            long todayAmount = nextStreakNumber <= 1 ? DailyStreakDay1Amount : DailyStreakDay2PlusAmount;
            int weekDayIndex = ((Math.Max(1, nextStreakNumber) - 1) % 7) + 1;
            bool inSubsequentWeek = nextStreakNumber > 7;

            var steps = Enumerable.Range(1, 7).Select(day => new DailyRewardStepDto
            {
                Day = day,
                Amount = (inSubsequentWeek || day >= 2) ? DailyStreakDay2PlusAmount : DailyStreakDay1Amount,
                Claimed = claimedToday ? day <= weekDayIndex : day < weekDayIndex,
                IsToday = day == weekDayIndex,
            }).ToList();

            return (claimedToday, currentStreak, nextStreakNumber, todayAmount, weekDayIndex, steps);
        }

        public RewardService(
            SystemDbContext context,
            IRewardRepository rewardRepository,
            IWalletRepository walletRepository,
            ILogger<RewardService> logger,
            ICreditRealtimeNotifier? creditNotifier = null,
            IEntitlementRepository? entitlementRepository = null)
        {
            _context = context;
            _rewardRepository = rewardRepository;
            _walletRepository = walletRepository;
            _logger = logger;
            _creditNotifier = creditNotifier;
            _entitlementRepository = entitlementRepository;
        }

        public async Task<ApiResponse<RewardStatusResponse>> GetRewardStatusAsync(int userId, CancellationToken cancellationToken = default)
        {
            var today = TodayVnDate();

            var dailyRule = await _rewardRepository.GetActiveRuleByCodeAsync(RuleDailyLogin, cancellationToken);
            bool canClaimDaily = false;
            long dailyAmount = 0;
            int currentStreak = 0;
            int streakDayInWeek = 1;
            var weeklySteps = new List<DailyRewardStepDto>();
            if (dailyRule != null)
            {
                var streak = await ComputeDailyStreakAsync(userId, dailyRule.RuleId, today, cancellationToken);
                canClaimDaily = !streak.ClaimedToday;
                dailyAmount = streak.TodayAmount;
                currentStreak = streak.CurrentStreak;
                streakDayInWeek = streak.StreakDayInWeek;
                weeklySteps = streak.WeeklySteps;
            }

            var firstLoginRule = await _rewardRepository.GetActiveRuleByCodeAsync(RuleFirstLogin, cancellationToken);
            bool canClaimFirst = false;
            long firstAmount = 0;
            if (firstLoginRule != null)
            {
                firstAmount = firstLoginRule.CreditAmount;
                bool alreadyClaimedFirst = await _rewardRepository.HasClaimedAsync(userId, firstLoginRule.RuleId, "LIFETIME", cancellationToken);
                canClaimFirst = !alreadyClaimedFirst;
            }

            var redeemRule = await _rewardRepository.GetActiveRuleByCodeAsync(CreditRuleCodes.RedeemDebatePassPoints, cancellationToken);
            long redeemCost = redeemRule != null && redeemRule.CreditAmount > 0
                ? redeemRule.CreditAmount
                : PackageConstants.DefaultRedeemDebatePassPoints;

            var response = new RewardStatusResponse
            {
                CanClaimDailyLogin = canClaimDaily,
                DailyLoginAmount = dailyAmount,
                CanClaimFirstLogin = canClaimFirst,
                FirstLoginAmount = firstAmount,
                RedeemDebatePassCost = redeemCost,
                CurrentStreak = currentStreak,
                StreakDayInWeek = streakDayInWeek,
                WeeklySteps = weeklySteps,
            };

            return ApiResponse<RewardStatusResponse>.SuccessResponse(response);
        }

        public async Task<ApiResponse<RewardClaimResponse>> ClaimDailyLoginRewardAsync(int userId, CancellationToken cancellationToken = default)
        {
            var rule = await _rewardRepository.GetActiveRuleByCodeAsync(RuleDailyLogin, cancellationToken);
            if (rule == null)
            {
                return ApiResponse<RewardClaimResponse>.FailureResponse("Daily login reward is currently not active or not configured.");
            }

            var today = TodayVnDate();
            var todayKey = today.ToString("yyyy-MM-dd");
            var streak = await ComputeDailyStreakAsync(userId, rule.RuleId, today, cancellationToken);
            if (streak.ClaimedToday)
            {
                return ApiResponse<RewardClaimResponse>.FailureResponse("Bạn đã nhận điểm thưởng điểm danh hôm nay rồi.");
            }

            long rewardAmount = streak.TodayAmount;
            int claimedStreakDay = streak.NextStreakNumber;

            using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                // Lock wallet
                var wallet = await _walletRepository.GetByUserIdForUpdateAsync(userId, cancellationToken);
                if (wallet == null)
                {
                    wallet = await _walletRepository.GetOrCreateWalletByUserIdAsync(userId, cancellationToken);
                }

                // Check again to protect against race conditions
                bool duplicateCheck = await _rewardRepository.HasClaimedAsync(userId, rule.RuleId, todayKey, cancellationToken);
                if (duplicateCheck)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return ApiResponse<RewardClaimResponse>.FailureResponse("Bạn đã nhận điểm thưởng điểm danh hôm nay rồi.");
                }

                var claim = new RewardClaim
                {
                    UserId = userId,
                    RuleId = rule.RuleId,
                    ClaimKey = todayKey,
                    ClaimedAt = DateTime.UtcNow
                };

                await _rewardRepository.CreateClaimAsync(claim, cancellationToken);

                long balanceBefore = wallet.Balance;
                long balanceAfter = balanceBefore + rewardAmount;

                wallet.Balance = balanceAfter;
                wallet.UpdatedAt = DateTime.UtcNow;
                await _walletRepository.UpdateWalletAsync(wallet, cancellationToken);

                var walletTx = new WalletTransaction
                {
                    WalletId = wallet.WalletId,
                    TransactionType = "Credit",
                    SourceType = "Reward",
                    Amount = rewardAmount,
                    BalanceBefore = balanceBefore,
                    BalanceAfter = balanceAfter,
                    ReferenceType = "RewardClaim",
                    ReferenceId = claim.RewardClaimId,
                    Description = $"Điểm thưởng điểm danh chuỗi ngày {claimedStreakDay} ({todayKey})",
                    CreatedAt = DateTime.UtcNow
                };

                await _walletRepository.AddTransactionAsync(walletTx, cancellationToken);

                await transaction.CommitAsync(cancellationToken);

                if (_creditNotifier != null)
                {
                    _ = _creditNotifier.NotifyCreditBalanceUpdatedAsync(
                        userId, balanceAfter, balanceBefore, rewardAmount, walletTx.WalletTransactionId, claim.RewardClaimId.ToString(), "CLAIM_DAILY_LOGIN", CancellationToken.None);
                    _ = _creditNotifier.NotifyCreditTransactionCreatedAsync(
                        userId,
                        new
                        {
                            transactionId = walletTx.WalletTransactionId,
                            walletId = wallet.WalletId,
                            amount = rewardAmount,
                            type = "Credit",
                            sourceType = "RewardClaim",
                            balanceAfter = balanceAfter,
                            description = walletTx.Description,
                            createdAt = walletTx.CreatedAt
                        },
                        CancellationToken.None);
                }

                var response = new RewardClaimResponse
                {
                    RewardClaimId = claim.RewardClaimId,
                    RuleCode = rule.RuleCode,
                    CreditAmount = rewardAmount,
                    NewBalance = balanceAfter,
                    ClaimedAt = claim.ClaimedAt
                };

                return ApiResponse<RewardClaimResponse>.SuccessResponse(response, "Daily login reward claimed successfully.");
            }
            catch (DbUpdateException ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                _logger.LogWarning(ex, "Concurrency or duplicate claim detected for user {UserId}", userId);
                return ApiResponse<RewardClaimResponse>.FailureResponse("Daily login reward has already been claimed for today.");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                _logger.LogError(ex, "Failed to claim daily login reward for user {UserId}", userId);
                throw;
            }
        }

        public async Task<ApiResponse<RewardClaimResponse?>> ClaimFirstLoginRewardAsync(int userId, CancellationToken cancellationToken = default)
        {
            var rule = await _rewardRepository.GetActiveRuleByCodeAsync(RuleFirstLogin, cancellationToken);
            if (rule == null)
            {
                return ApiResponse<RewardClaimResponse?>.SuccessResponse(null, "First login reward is not configured.");
            }

            const string lifetimeKey = "LIFETIME";
            var alreadyClaimed = await _rewardRepository.HasClaimedAsync(userId, rule.RuleId, lifetimeKey, cancellationToken);
            if (alreadyClaimed)
            {
                return ApiResponse<RewardClaimResponse?>.SuccessResponse(null, "First login reward already claimed.");
            }

            using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                var wallet = await _walletRepository.GetByUserIdForUpdateAsync(userId, cancellationToken);
                if (wallet == null)
                {
                    wallet = await _walletRepository.GetOrCreateWalletByUserIdAsync(userId, cancellationToken);
                }

                bool duplicateCheck = await _rewardRepository.HasClaimedAsync(userId, rule.RuleId, lifetimeKey, cancellationToken);
                if (duplicateCheck)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return ApiResponse<RewardClaimResponse?>.SuccessResponse(null, "First login reward already claimed.");
                }

                var claim = new RewardClaim
                {
                    UserId = userId,
                    RuleId = rule.RuleId,
                    ClaimKey = lifetimeKey,
                    ClaimedAt = DateTime.UtcNow
                };

                await _rewardRepository.CreateClaimAsync(claim, cancellationToken);

                long balanceBefore = wallet.Balance;
                long balanceAfter = balanceBefore + rule.CreditAmount;

                wallet.Balance = balanceAfter;
                wallet.UpdatedAt = DateTime.UtcNow;
                await _walletRepository.UpdateWalletAsync(wallet, cancellationToken);

                var walletTx = new WalletTransaction
                {
                    WalletId = wallet.WalletId,
                    TransactionType = "Credit",
                    SourceType = "Reward",
                    Amount = rule.CreditAmount,
                    BalanceBefore = balanceBefore,
                    BalanceAfter = balanceAfter,
                    ReferenceType = "RewardClaim",
                    ReferenceId = claim.RewardClaimId,
                    Description = "First login welcome reward",
                    CreatedAt = DateTime.UtcNow
                };

                await _walletRepository.AddTransactionAsync(walletTx, cancellationToken);

                await transaction.CommitAsync(cancellationToken);

                if (_creditNotifier != null)
                {
                    _ = _creditNotifier.NotifyCreditBalanceUpdatedAsync(
                        userId, balanceAfter, balanceBefore, rule.CreditAmount, walletTx.WalletTransactionId, claim.RewardClaimId.ToString(), "CLAIM_DAILY_LOGIN", CancellationToken.None);
                    _ = _creditNotifier.NotifyCreditTransactionCreatedAsync(
                        userId,
                        new
                        {
                            transactionId = walletTx.WalletTransactionId,
                            walletId = wallet.WalletId,
                            amount = rule.CreditAmount,
                            type = "Credit",
                            sourceType = "RewardClaim",
                            balanceAfter = balanceAfter,
                            description = walletTx.Description,
                            createdAt = walletTx.CreatedAt
                        },
                        CancellationToken.None);
                }

                var response = new RewardClaimResponse
                {
                    RewardClaimId = claim.RewardClaimId,
                    RuleCode = rule.RuleCode,
                    CreditAmount = rule.CreditAmount,
                    NewBalance = balanceAfter,
                    ClaimedAt = claim.ClaimedAt
                };

                return ApiResponse<RewardClaimResponse?>.SuccessResponse(response, "First login reward claimed successfully.");
            }
            catch (DbUpdateException ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                _logger.LogWarning(ex, "First login reward duplicate caught for user {UserId}", userId);
                return ApiResponse<RewardClaimResponse?>.SuccessResponse(null, "First login reward already claimed.");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                _logger.LogError(ex, "Failed to claim first login reward for user {UserId}", userId);
                throw;
            }
        }

        public async Task<ApiResponse<RedeemDebatePassResponse>> RedeemDebatePassAsync(
            int userId,
            int quantity = 1,
            CancellationToken cancellationToken = default)
        {
            if (quantity < 1 || quantity > 50)
            {
                return ApiResponse<RedeemDebatePassResponse>.FailureWithCode(
                    "Số lượt quy đổi phải từ 1 đến 50 lượt mỗi lần.",
                    "INVALID_REDEEM_QUANTITY");
            }

            var redeemRule = await _rewardRepository.GetActiveRuleByCodeAsync(CreditRuleCodes.RedeemDebatePassPoints, cancellationToken);
            long pointsPerPass = redeemRule != null && redeemRule.CreditAmount > 0
                ? redeemRule.CreditAmount
                : PackageConstants.DefaultRedeemDebatePassPoints;

            long totalPointsRequired = pointsPerPass * quantity;

            await _walletRepository.GetOrCreateWalletByUserIdAsync(userId, cancellationToken);

            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                var wallet = await _walletRepository.GetByUserIdForUpdateAsync(userId, cancellationToken);
                if (wallet == null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return ApiResponse<RedeemDebatePassResponse>.FailureResponse("Không tìm thấy ví điểm thưởng.");
                }

                if (wallet.Balance < totalPointsRequired)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return ApiResponse<RedeemDebatePassResponse>.FailureWithCode(
                        $"Bạn cần {totalPointsRequired} điểm thưởng để đổi {quantity} lượt AI Debate (hiện có {wallet.Balance} điểm).",
                        "INSUFFICIENT_REWARD_POINTS");
                }

                var nowUtc = DateTime.UtcNow;
                long balanceBefore = wallet.Balance;
                long balanceAfter = balanceBefore - totalPointsRequired;
                wallet.Balance = balanceAfter;
                wallet.UpdatedAt = nowUtc;
                await _walletRepository.UpdateWalletAsync(wallet, cancellationToken);

                var entitlement = new UserPackageEntitlement
                {
                    UserId = userId,
                    PackageId = null,
                    PaymentId = null,
                    GrantSource = PackageConstants.GrantSourceRewardRedeem,
                    EntitlementType = PackageConstants.EntitlementTypeDebatePass,
                    GrantedUses = quantity,
                    RemainingUses = quantity,
                    CompetitionScale = null,
                    PurchasedAt = nowUtc,
                    ExpiresAt = null
                };

                if (_entitlementRepository != null)
                {
                    await _entitlementRepository.AddEntitlementAsync(entitlement, cancellationToken);
                }
                else
                {
                    _context.UserPackageEntitlements.Add(entitlement);
                    await _context.SaveChangesAsync(cancellationToken);
                }

                var walletTx = new WalletTransaction
                {
                    WalletId = wallet.WalletId,
                    TransactionType = "Debit",
                    SourceType = "RewardRedeem",
                    Amount = totalPointsRequired,
                    BalanceBefore = balanceBefore,
                    BalanceAfter = balanceAfter,
                    ReferenceType = "DebatePassRedeem",
                    ReferenceId = (int)Math.Min(int.MaxValue, entitlement.EntitlementId),
                    Description = $"Đổi {totalPointsRequired} điểm thưởng lấy {quantity} lượt AI Debate",
                    CreatedAt = nowUtc
                };
                await _walletRepository.AddTransactionAsync(walletTx, cancellationToken);

                await transaction.CommitAsync(cancellationToken);

                int totalRemainingPasses = _entitlementRepository != null
                    ? (await _entitlementRepository.GetUserEntitlementsAsync(userId, PackageConstants.EntitlementTypeDebatePass, onlyActiveWithRemaining: true, cancellationToken: cancellationToken)).Sum(e => e.RemainingUses)
                    : await _context.UserPackageEntitlements
                        .Where(e => e.UserId == userId
                            && e.EntitlementType == PackageConstants.EntitlementTypeDebatePass
                            && e.RemainingUses > 0
                            && (e.ExpiresAt == null || e.ExpiresAt > nowUtc))
                        .SumAsync(e => e.RemainingUses, cancellationToken);

                if (_creditNotifier != null)
                {
                    _ = _creditNotifier.NotifyCreditBalanceUpdatedAsync(
                        userId, balanceAfter, balanceBefore, -totalPointsRequired, walletTx.WalletTransactionId,
                        entitlement.EntitlementId.ToString(), "REDEEM_DEBATE_PASS", CancellationToken.None);
                    _ = _creditNotifier.NotifyCreditTransactionCreatedAsync(
                        userId,
                        new
                        {
                            transactionId = walletTx.WalletTransactionId,
                            walletId = wallet.WalletId,
                            amount = totalPointsRequired,
                            type = "Debit",
                            sourceType = "RewardRedeem",
                            balanceAfter = balanceAfter,
                            description = walletTx.Description,
                            createdAt = walletTx.CreatedAt
                        },
                        CancellationToken.None);
                    _ = _creditNotifier.NotifyEntitlementUpdatedAsync(
                        userId, PackageConstants.EntitlementTypeDebatePass, quantity,
                        paymentId: null, competitionScale: null, reason: "REDEEM_DEBATE_PASS", cancellationToken: CancellationToken.None);
                }

                return ApiResponse<RedeemDebatePassResponse>.SuccessResponse(new RedeemDebatePassResponse
                {
                    PassesGranted = quantity,
                    PointsSpent = totalPointsRequired,
                    NewRewardBalance = balanceAfter,
                    TotalRemainingPasses = totalRemainingPasses,
                    RedeemedAt = nowUtc
                }, $"Đã đổi thành công {quantity} lượt AI Debate (-{totalPointsRequired} điểm thưởng).");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                _logger.LogError(ex, "Failed to redeem {Quantity} debate pass(es) for user {UserId}", quantity, userId);
                throw;
            }
        }
    }
}
