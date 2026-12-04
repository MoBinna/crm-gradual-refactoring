using Crm.Application;
using Crm.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
namespace Crm.Infrastructure;

public sealed class NotificationRepository(CrmDbContext db, ILogger<NotificationRepository> logger) : INotificationRepository
{
    public async Task CreateForActivity(Guid tenantId, long activityId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var exists = await db.Activities.AnyAsync(a => a.TenantId == tenantId && a.Id == activityId,
            cancellationToken);
        if (!exists)
            throw new InvalidOperationException("Activity for notification was not found in the specified tenant.");

        var state = await db.ProcessingStates.SingleOrDefaultAsync(
            s => s.TenantId == tenantId && s.ActivityId == activityId && s.Kind == "Notification",
            cancellationToken);
        if (state is null) throw new InvalidOperationException("Notification processing state is missing.");
        if (state.Status is not ("Pending" or "Completed"))
            throw new InvalidOperationException("This activity is owned by legacy processing; ownership must be reconciled before worker processing.");
        if (state.Status == "Completed") return;

        // The unique index on (TenantId, ActivityId) and serializable key-range locks protect the effect.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $@"IF NOT EXISTS (SELECT 1 FROM dbo.crmNotification WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = {tenantId} AND ActivityId = {activityId}) INSERT INTO dbo.crmNotification (TenantId, ActivityId, CreatedAt) VALUES ({tenantId}, {activityId}, SYSUTCDATETIME())",
            cancellationToken);
        var updated = await db.ProcessingStates.Where(s =>
                s.TenantId == tenantId && s.ActivityId == activityId && s.Kind == "Notification")
            .ExecuteUpdateAsync(
                s => s.SetProperty(x => x.Status, "Completed").SetProperty(x => x.UpdatedAt, DateTime.UtcNow),
                cancellationToken);
        if (updated != 1) throw new InvalidOperationException("Notification processing state is missing.");
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Notification processed for tenant {TenantId}, activity {ActivityId}", tenantId,
            activityId);
    }
}
