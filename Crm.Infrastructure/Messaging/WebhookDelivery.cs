using Crm.Application;
using Crm.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
namespace Crm.Infrastructure;

public sealed class WebhookDelivery(CrmDbContext db, IWebhookSender sender, ILogger<WebhookDelivery> logger) : IWebhookDelivery
{
    public async Task Deliver(Guid tenantId, long activityId, CancellationToken cancellationToken)
    {
        var state = await db.ProcessingStates.AsNoTracking().SingleAsync(s => s.TenantId == tenantId
            && s.ActivityId == activityId && s.Kind == "Webhook", cancellationToken);
        if (state.Status == "Completed") return;
        if (state.Status is not ("Pending" or "Failed"))
            throw new InvalidOperationException("Webhook is not owned by worker processing.");
        var activity = await db.Activities.AsNoTracking().SingleAsync(a => a.TenantId == tenantId
            && a.Id == activityId, cancellationToken);
        try
        {
            // No database transaction is held across an external HTTP call.
            await sender.Send(activity, cancellationToken);

        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown leaves work retryable without misreporting a destination failure.
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            using var recordFailure = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await db.ProcessingStates.Where(s => s.TenantId == tenantId && s.ActivityId == activityId
                && s.Kind == "Webhook" && (s.Status == "Pending" || s.Status == "Failed"))
                .ExecuteUpdateAsync(update => update.SetProperty(s => s.Status, "Failed")
                    .SetProperty(s => s.UpdatedAt, DateTime.UtcNow), recordFailure.Token);
            logger.LogWarning(exception, "Webhook failed for tenant {TenantId}, activity {ActivityId}", tenantId, activityId);
            throw;
        }
        await db.ProcessingStates.Where(s => s.TenantId == tenantId && s.ActivityId == activityId
            && s.Kind == "Webhook" && (s.Status == "Pending" || s.Status == "Failed"))
            .ExecuteUpdateAsync(update => update.SetProperty(s => s.Status, "Completed")
                .SetProperty(s => s.UpdatedAt, DateTime.UtcNow), cancellationToken);
    }
}
