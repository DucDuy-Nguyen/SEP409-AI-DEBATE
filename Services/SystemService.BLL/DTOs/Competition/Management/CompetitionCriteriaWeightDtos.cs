using System.Collections.Generic;

namespace SystemService.BLL.DTOs.Competition.Management
{
    /// <summary>The scoring criteria of a competition and the share of each in the match score.</summary>
    public sealed class CompetitionCriteriaWeightsResponse
    {
        public int CompetitionId { get; init; }
        /// <summary>False = the system defaults (DebateScoreWeight), shown as percents.</summary>
        public bool IsCustom { get; init; }
        /// <summary>The caller is the organizer and the competition has not started.</summary>
        public bool CanEdit { get; init; }
        public IReadOnlyList<CompetitionCriterionWeightDto> Criteria { get; init; } = new List<CompetitionCriterionWeightDto>();
    }

    public sealed class CompetitionCriterionWeightDto
    {
        public int CriteriaId { get; init; }
        public string CriterionCode { get; init; } = "";
        public string CriteriaName { get; init; } = "";
        public string? Description { get; init; }
        public decimal MaxScore { get; init; }
        /// <summary>Percent of the match score, 0–100, two decimals; all criteria add up to 100.</summary>
        public decimal WeightPercent { get; init; }
    }

    public sealed class UpdateCompetitionCriteriaWeightsRequest
    {
        /// <summary>Every active criterion exactly once.</summary>
        public List<CriterionWeightInput> Criteria { get; set; } = new();
    }

    public sealed class CriterionWeightInput
    {
        public int CriteriaId { get; set; }
        public decimal WeightPercent { get; set; }
    }
}
