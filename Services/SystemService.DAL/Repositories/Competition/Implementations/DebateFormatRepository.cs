using System.Linq;
using Microsoft.EntityFrameworkCore;
using System.Threading;
using System.Threading.Tasks;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Repositories.Competition.Interfaces;

namespace SystemService.DAL.Repositories.Competition.Implementations
{
    public class DebateFormatRepository : IDebateFormatRepository
    {
        private readonly SystemDbContext _context;

        public DebateFormatRepository(SystemDbContext context)
        {
            _context = context;
        }

        public async Task<bool> ExistsAsync(int formatId, CancellationToken cancellationToken = default)
        {
            return await _context.DebateFormats.AnyAsync(f => f.FormatId == formatId, cancellationToken);
        }

        public async Task<int> GetOrCreateForCompetitionTypeAsync(string competitionType, CancellationToken cancellationToken = default)
        {
            bool isTeam = string.Equals(competitionType, "TEAM", System.StringComparison.OrdinalIgnoreCase);
            string name = isTeam ? "2 vs 2" : "1 vs 1";

            var existing = await _context.DebateFormats
                .Where(f => f.FormatName.ToLower() == name && f.IsActive) // the match bridge only uses active formats
                .OrderBy(f => f.FormatId)
                .Select(f => (int?)f.FormatId)
                .FirstOrDefaultAsync(cancellationToken);
            if (existing.HasValue) return existing.Value;

            var format = new DebateFormat
            {
                FormatName = name,
                MaxParticipants = isTeam ? 4 : 2,
                TotalRounds = 3,
                RoundDurationSeconds = 180,
                IsActive = true,
                CreatedAt = System.DateTime.UtcNow
            };
            _context.DebateFormats.Add(format);
            await _context.SaveChangesAsync(cancellationToken);
            return format.FormatId;
        }
    }
}
