using Crm.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

// Called by the compatibility version after its existing processing succeeds.
// This records results; it never sends a webhook or creates a notification.
public sealed class LegacyProcessingCompletion(CrmDbContext db)
{
    public async Task RecordSuccess(Guid tenantId, long activityId, string kind, CancellationToken cancellationToken)
    {
        if (kind is not ("Notification" or "Webhook"))
            throw new ArgumentException("Unsupported processing kind.", nameof(kind));

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var state = await db.ProcessingStates.SingleAsync(
            s => s.TenantId == tenantId && s.ActivityId == activityId && s.Kind == kind,
            cancellationToken);
        if (state.Status is not ("LegacyPending" or "LegacyUnconfirmed" or "Completed"))
            throw new InvalidOperationException("Legacy completion cannot update worker-owned pending work.");

        var activity = await db.Activities.SingleAsync(
            a => a.TenantId == tenantId && a.Id == activityId, cancellationToken);
        if (kind == "Notification") activity.NotificationCreated = true;
        else activity.WebhookSent = true;
        state.Status = "Completed";
        state.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
