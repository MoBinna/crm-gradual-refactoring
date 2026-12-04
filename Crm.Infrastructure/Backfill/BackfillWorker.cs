using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Crm.Infrastructure;

public sealed class BackfillWorker(IServiceScopeFactory scopes, ILogger<BackfillWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<BackfillBatch>().Execute(stoppingToken);
                await scope.ServiceProvider.GetRequiredService<LegacyStateReconciler>().Execute(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception)
            {
                logger.LogError(exception, "Backfill batch failed; the next iteration will retry");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
