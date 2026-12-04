using Crm.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

public sealed class BackfillBatch(CrmDbContext db)
{
    public Task Execute(CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(Sql, cancellationToken);

    private const string Sql = """
-- Run repeatedly during coexistence and once after legacy writers are stopped.
-- This is intentionally bounded; repeat until Remaining is zero after cutover.
SET NOCOUNT ON;
SET XACT_ABORT ON;
DECLARE @BatchSize int = 1000;
BEGIN TRANSACTION;
;WITH Batch AS (
    SELECT TOP (@BatchSize) a.TenantId, a.Id, a.NotificationCreated, a.WebhookSent
    FROM dbo.crmActivity a
    WHERE NOT EXISTS (SELECT 1 FROM dbo.crmActivityProcessingState s WHERE s.TenantId = a.TenantId AND s.ActivityId = a.Id AND s.Kind = 'Notification')
       OR NOT EXISTS (SELECT 1 FROM dbo.crmActivityProcessingState s WHERE s.TenantId = a.TenantId AND s.ActivityId = a.Id AND s.Kind = 'Webhook')
    ORDER BY a.Id
)
INSERT dbo.crmActivityProcessingState (TenantId, ActivityId, Kind, Status, UpdatedAt)
SELECT b.TenantId, b.Id, x.Kind, x.Status, SYSUTCDATETIME()
FROM Batch b
CROSS APPLY (VALUES ('Notification', CASE WHEN b.NotificationCreated = 1 THEN 'Completed' ELSE 'LegacyUnconfirmed' END),
                    ('Webhook', CASE WHEN b.WebhookSent = 1 THEN 'Completed' ELSE 'LegacyUnconfirmed' END)) x(Kind, Status)
WHERE NOT EXISTS (SELECT 1 FROM dbo.crmActivityProcessingState s WITH (UPDLOCK, HOLDLOCK)
                  WHERE s.TenantId = b.TenantId AND s.ActivityId = b.Id AND s.Kind = x.Kind);
COMMIT;
""";
}
