namespace Crm.Application;

public sealed record WebhookRequested(Guid TenantId, long ActivityId);
