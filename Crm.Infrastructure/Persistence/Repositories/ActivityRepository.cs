using Crm.Domain;
using Crm.Application;
using Crm.Infrastructure.Data;
using MassTransit;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

public sealed class ActivityRepository(CrmDbContext db, IPublishEndpoint publisher, ProcessingOwnership? ownership = null)
    : IActivityRepository, IActivityReader
{
    public async Task<Crm.Domain.Activity?> Create(Guid tenantId, RegisterActivityCommand request, DateTime now,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // HOLDLOCK keeps the shared ownership decision stable until registration commits.
            var control = await db.Set<ProcessingControl>()
                .FromSqlRaw("SELECT * FROM dbo.crmProcessingControl WITH (HOLDLOCK) WHERE Id = 1")
                .AsNoTracking().SingleOrDefaultAsync(ct);
            var owner = control?.Owner ?? ownership?.Owner.ToString() ?? "Worker";
            if (owner is not ("Legacy" or "Worker")) throw new InvalidOperationException("Invalid processing owner.");
            var legacyOwned = owner == "Legacy";
            var initialStatus = legacyOwned ? "LegacyPending" : "Pending";

            var updated = await db.Contacts.Where(c => c.Id == request.ContactId && c.TenantId == tenantId)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(c => c.LastActivityAt,
                        c => c.LastActivityAt == null || c.LastActivityAt < now ? now : c.LastActivityAt), ct);
            if (updated == 0) return null;

            var activity = new Crm.Domain.Activity
            {
                TenantId = tenantId,
                ContactId = request.ContactId,
                Title = request.Title,
                RequestKey = request.RequestKey,
                CreatedAt = now
            };
            db.Activities.Add(activity);
            await db.SaveChangesAsync(ct);
            db.ProcessingStates.AddRange(
                new ActivityProcessingState
                {
                    TenantId = tenantId,
                    ActivityId = activity.Id,
                    Kind = "Notification",
                    Status = initialStatus,
                    UpdatedAt = now
                },
                new ActivityProcessingState
                {
                    TenantId = tenantId,
                    ActivityId = activity.Id,
                    Kind = "Webhook",
                    Status = initialStatus,
                    UpdatedAt = now
                });
            // Scoped IPublishEndpoint is replaced by the EF Bus Outbox registration.
            // Publish queues the message in this DbContext; SaveChanges and Commit
            // persist activity, contact, processing states, and message atomically.
            if (!legacyOwned)
            {
                await publisher.Publish(new ActivityRegistered(tenantId, activity.Id), ct);
                await publisher.Publish(new WebhookRequested(tenantId, activity.Id), ct);
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return activity;
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw new DuplicateRequestException();
        }
    }

    public Task<Crm.Domain.Activity?> Find(Guid tenantId, string key, CancellationToken ct) =>
        db.Activities.AsNoTracking().SingleOrDefaultAsync(a => a.TenantId == tenantId && a.RequestKey == key, ct);
}