using System;
using System.Collections.Generic;

namespace SystemService.BLL.Common.Payment
{
    public static class PackageConstants
    {
        public const string PackageTypeDebater = "DEBATER";
        public const string PackageTypeOrganizer = "ORGANIZER";

        public const string EntitlementTypeDebatePass = "DEBATE_PASS";
        public const string EntitlementTypeOrganizerRight = "ORGANIZER_RIGHT";

        public const string GrantSourcePayOS = "PAYOS";
        public const string GrantSourceAdmin = "ADMIN_GRANT";
        public const string GrantSourceWelcomeBonus = "WELCOME_BONUS";
        public const string GrantSourceRewardRedeem = "REWARD_REDEEM";

        public const int DefaultWelcomeDebatePasses = 5;
        public const long DefaultRedeemDebatePassPoints = 200;

        public const string PurposeDebaterPackage = "DEBATER_PACKAGE";
        public const string PurposeCustomDebatePasses = "CUSTOM_DEBATE_PASSES";
        public const string PurposeOrganizerPackage = "ORGANIZER_PACKAGE";
        public const string PurposeLegacyCreditTopup = "LEGACY_CREDIT_TOPUP";

        public const string UsageTypeAiDebatePass = "AI_DEBATE_PASS";
        public const string UsageTypeP2pDebatePass = "P2P_DEBATE_PASS";
        public const string UsageTypeCreateCompetition = "CREATE_COMPETITION";

        public const string ReferenceTypeDebateSession = "DebateSession";
        public const string ReferenceTypeDebateParticipant = "DebateParticipant";
        public const string ReferenceTypeCompetition = "Competition";

        public const string UsageStatusConsumed = "CONSUMED";
        public const string UsageStatusRefunded = "REFUNDED";

        public const decimal CustomPassUnitPriceVnd = 2500m;
        public const decimal CustomPassMinAmountVnd = 10000m;
        public const decimal CustomPassMaxAmountVnd = 1000000m;
        public const int CustomPassMinUses = 4;
        public const int CustomPassMaxUses = 400;

        public const string ErrorInsufficientDebatePasses = "INSUFFICIENT_DEBATE_PASSES";
        public const string ErrorInsufficientOrganizerEntitlement = "INSUFFICIENT_ORGANIZER_ENTITLEMENT";
        public const string ErrorLegacyTopupDisabled = "LEGACY_CREDIT_TOPUP_DISABLED";

        public static IReadOnlyList<string> GetEligibleOrganizerScalesInPriorityOrder(string requiredScale)
        {
            return requiredScale.Trim().ToUpperInvariant() switch
            {
                CreditRuleCodes.ScaleSmall => new[] { CreditRuleCodes.ScaleSmall, CreditRuleCodes.ScaleMedium, CreditRuleCodes.ScaleLarge },
                CreditRuleCodes.ScaleMedium => new[] { CreditRuleCodes.ScaleMedium, CreditRuleCodes.ScaleLarge },
                CreditRuleCodes.ScaleLarge => new[] { CreditRuleCodes.ScaleLarge },
                _ => Array.Empty<string>()
            };
        }

        public static int GetScaleRank(string? scale)
        {
            return scale?.Trim().ToUpperInvariant() switch
            {
                CreditRuleCodes.ScaleSmall => 1,
                CreditRuleCodes.ScaleMedium => 2,
                CreditRuleCodes.ScaleLarge => 3,
                _ => int.MaxValue
            };
        }
    }
}
