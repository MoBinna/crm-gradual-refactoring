using Crm.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
namespace Crm.Infrastructure;

public sealed class LegacyStateReconciler(CrmDbContext db)
{
    public Task Execute(CancellationToken cancellationToken) => db.Database.ExecuteSqlRawAsync(Sql, cancellationToken);
    private const string Sql = """
-- Run repeatedly after backfill while compatible legacy processing remains active.
-- Only confirmed legacy success is propagated. Never regress Completed or overwrite worker-owned work.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET LOCK_TIMEOUT 5000;
BEGIN TRANSACTION;
;WITH Batch AS (
    SELECT TOP (1000) s.TenantId, s.ActivityId, s.Kind
    FROM dbo.crmActivityProcessingState s
    JOIN dbo.crmActivity a ON a.TenantId = s.TenantId AND a.Id = s.ActivityId
    WHERE s.Status IN ('LegacyPending', 'LegacyUnconfirmed')
      AND ((s.Kind = 'Notification' AND a.NotificationCreated = 1)
        OR (s.Kind = 'Webhook' AND a.WebhookSent = 1))
    ORDER BY s.ActivityId, s.Kind
)
UPDATE s SET Status = 'Completed', UpdatedAt = SYSUTCDATETIME()
FROM dbo.crmActivityProcessingState s
JOIN Batch b ON b.TenantId = s.TenantId AND b.ActivityId = s.ActivityId AND b.Kind = s.Kind
WHERE s.Status IN ('LegacyPending', 'LegacyUnconfirmed');
SELECT @@ROWCOUNT AS ReconciledRows;
COMMIT;
""";
}
