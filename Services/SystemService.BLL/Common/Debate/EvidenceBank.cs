using System;
using System.Collections.Generic;
using System.Linq;

namespace SystemService.BLL.Common.Debate
{
    /// <summary>
    /// Topics of the evidence bank (the AI Evaluator's fact base). Wider than the debate categories (TopicCategories):
    /// the fact base also has "environment" evidence, which learners can read even though no debate category maps to it.
    /// </summary>
    public static class EvidenceBankTopics
    {
        public sealed record Topic(string Code, string Label);

        public static readonly IReadOnlyList<Topic> All = new[]
        {
            new Topic("education", "Giáo dục"),
            new Topic("technology", "Công nghệ"),
            new Topic("environment", "Môi trường"),
            new Topic("society", "Xã hội"),
        };

        public const string InvalidMessage = "Chủ đề không hợp lệ. Chọn một trong: Giáo dục, Công nghệ, Môi trường, Xã hội.";

        /// <summary>The code of a topic given as its code or its Vietnamese label (case and spaces ignored), or null.</summary>
        public static string? Normalize(string? value)
        {
            var v = value?.Trim();
            if (string.IsNullOrEmpty(v)) return null;
            return All.FirstOrDefault(t =>
                t.Code.Equals(v, StringComparison.OrdinalIgnoreCase) ||
                t.Label.Equals(v, StringComparison.OrdinalIgnoreCase))?.Code;
        }

        public static string LabelOf(string? code) =>
            All.FirstOrDefault(t => t.Code.Equals(code ?? string.Empty, StringComparison.OrdinalIgnoreCase))?.Label ?? code ?? string.Empty;
    }

    /// <summary>Codes returned (as ApiErrorDetail) by the evidence bank so the controller picks the HTTP status.</summary>
    public static class EvidenceBankErrorCodes
    {
        public const string InvalidRequest = "INVALID_REQUEST";
        public const string NotFound = "NOT_FOUND";
        public const string NotParticipant = "NOT_PARTICIPANT";
        /// <summary>The room panel is for practice only: a competition match is played without outside help.</summary>
        public const string NotAllowedInCompetition = "EVIDENCE_NOT_ALLOWED_IN_COMPETITION";
        public const string SavedLimitReached = "SAVED_LIMIT_REACHED";
        /// <summary>The AI Evaluator (or its fact base) cannot be reached.</summary>
        public const string Unavailable = "EVIDENCE_BANK_UNAVAILABLE";
    }
}
