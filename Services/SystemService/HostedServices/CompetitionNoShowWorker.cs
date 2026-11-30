using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.HostedServices
{
    /// <summary>Applies the no-show rule every minute (see ICompetitionTournamentService.ProcessNoShowsAsync).</summary>
    public sealed class CompetitionNoShowWorker : BackgroundService
    {
        private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<CompetitionNoShowWorker> _logger;

        public CompetitionNoShowWorker(IServiceScopeFactory scopes, ILogger<CompetitionNoShowWorker> logger)
        {
            _scopes = scopes;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            using var timer = new PeriodicTimer(Interval);
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var decided = await scope.ServiceProvider.GetRequiredService<ICompetitionTournamentService>()
                        .ProcessNoShowsAsync(DateTime.UtcNow, stoppingToken);
                    if (decided > 0) _logger.LogInformation("No-show rule decided {Count} competition match(es)", decided);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "No-show rule run failed");
                }
            }
        }
    }
}
