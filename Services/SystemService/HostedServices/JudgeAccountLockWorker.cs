using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Services.Competition.Interfaces;

namespace SystemService.HostedServices
{
    /// <summary>Every hour, locks the JudgeOnly accounts whose competitions all ended (see IJudgeAccountService.LockFinishedJudgeAccountsAsync).</summary>
    public sealed class JudgeAccountLockWorker : BackgroundService
    {
        private static readonly TimeSpan Interval = TimeSpan.FromHours(1);
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<JudgeAccountLockWorker> _logger;

        public JudgeAccountLockWorker(IServiceScopeFactory scopes, ILogger<JudgeAccountLockWorker> logger)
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
                    var locked = await scope.ServiceProvider.GetRequiredService<IJudgeAccountService>()
                        .LockFinishedJudgeAccountsAsync(DateTime.UtcNow, stoppingToken);
                    if (locked > 0) _logger.LogInformation("Locked {Count} judge account(s) after their competitions ended", locked);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Judge account lock run failed");
                }
            }
        }
    }
}
