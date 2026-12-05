using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Services.Debate.Interfaces;

namespace SystemService.HostedServices
{
    /// <summary>
    /// Periodically checks InProgress P2P 1v1/2v2 debate sessions whose abandonment countdown deadline has expired
    /// and applies the authoritative Forfeit or CancelledDueToAbandonment outcome under per-session DB lock.
    /// Persisted deadlines in SQL Server survive backend restarts cleanly.
    /// </summary>
    public sealed class DebateAbandonmentWorker : BackgroundService
    {
        private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<DebateAbandonmentWorker> _logger;

        public DebateAbandonmentWorker(IServiceScopeFactory scopes, ILogger<DebateAbandonmentWorker> logger)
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
                    var debateService = scope.ServiceProvider.GetRequiredService<IDebateService>();
                    int processed = await debateService.ProcessAllExpiredAbandonmentsAsync(DateTime.UtcNow, stoppingToken);
                    if (processed > 0)
                    {
                        _logger.LogInformation("Debate abandonment worker finalized {Count} expired session(s).", processed);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Debate abandonment worker sweep failed.");
                }
            }
        }
    }
}

