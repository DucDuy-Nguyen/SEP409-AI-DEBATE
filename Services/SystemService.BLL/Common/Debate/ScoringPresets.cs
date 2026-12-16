using System;
using System.Collections.Generic;
using System.Linq;

namespace SystemService.BLL.Common.Debate
{
    /// <summary>
    /// Score weight presets a learner picks for an AI practice session, to favour the criteria they want to train.
    /// The AI Evaluator owns the weights (app/services/scoring.py WEIGHT_PRESETS); only the code travels.
    /// The AI still grades all five criteria the same way: a preset changes only how they add up to the round score.
    /// </summary>
    public static class ScoringPresets
    {
        public const string Balanced = "balanced";
        public const string Logic = "logic";
        public const string Evidence = "evidence";
        public const string Persuasion = "persuasion";

        public static readonly IReadOnlyList<string> All = new[] { Balanced, Logic, Evidence, Persuasion };

        public const string InvalidMessage = "Kiểu tính điểm không hợp lệ. Chọn một trong: balanced, logic, evidence, persuasion.";

        /// <summary>Evaluator criterion name the preset favours (Logic, Evidence, Persuasiveness); null for balanced or unknown.</summary>
        public static string? PriorityCriterion(string? preset) => Normalize(preset) switch
        {
            Logic => "Logic",
            Evidence => "Evidence",
            Persuasion => "Persuasiveness",
            _ => null
        };

        /// <summary>The preset code in lower case, Balanced when empty, null when unknown.</summary>
        public static string? Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return Balanced;
            var code = value.Trim().ToLowerInvariant();
            return All.Contains(code) ? code : null;
        }
    }
}
