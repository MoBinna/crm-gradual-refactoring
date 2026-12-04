-- Read-only checks. Zero missing/orphan/mismatched rows is required, not sufficient, for cutover.
SELECT COUNT_BIG(*) AS MissingStates
FROM dbo.crmActivity a
CROSS JOIN (VALUES ('Notification'), ('Webhook')) k(Kind)
WHERE NOT EXISTS (SELECT 1 FROM dbo.crmActivityProcessingState s
 WHERE s.TenantId = a.TenantId AND s.ActivityId = a.Id AND s.Kind = k.Kind);
SELECT COUNT_BIG(*) AS OrphanStates
FROM dbo.crmActivityProcessingState s
WHERE NOT EXISTS (SELECT 1 FROM dbo.crmActivity a WHERE a.TenantId = s.TenantId AND a.Id = s.ActivityId);
SELECT COUNT_BIG(*) AS ConfirmedLegacyMismatches
FROM dbo.crmActivityProcessingState s
JOIN dbo.crmActivity a ON a.TenantId = s.TenantId AND a.Id = s.ActivityId
WHERE s.Status IN ('LegacyPending', 'LegacyUnconfirmed')
 AND ((s.Kind = 'Notification' AND a.NotificationCreated = 1)
 OR (s.Kind = 'Webhook' AND a.WebhookSent = 1));
SELECT Kind, Status, COUNT_BIG(*) AS WorkItems
FROM dbo.crmActivityProcessingState GROUP BY Kind, Status;
SELECT TenantId, RequestKey, COUNT_BIG(*) AS Duplicates
FROM dbo.crmActivity WHERE RequestKey IS NOT NULL
GROUP BY TenantId, RequestKey HAVING COUNT_BIG(*) > 1;
