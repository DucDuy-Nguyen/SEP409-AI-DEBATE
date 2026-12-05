using System.Threading;
using System.Threading.Tasks;

namespace SystemService.BLL.Services.AI.Interfaces
{
    public sealed record MotionValidationResult(
        bool IsValid,
        string? ErrorMessage = null,
        string? SuggestedMotion = null);

    /// <summary>
    /// Validates learner-entered custom debate motions before creating a session:
    /// Layer 1: fast heuristic anti-spam / gibberish filter.
    /// Layer 2: Groq LLM semantic, debate-worthiness, safety, and 3-domain scope check
    /// (Education, Technology, Society).
    /// </summary>
    public interface ICustomMotionValidator
    {
        Task<MotionValidationResult> ValidateAsync(string motion, string categoryCode, CancellationToken ct = default);
    }
}

