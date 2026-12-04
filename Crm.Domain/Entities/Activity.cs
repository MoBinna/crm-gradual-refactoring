namespace Crm.Domain;

public sealed class Activity
{
    public long Id { get; set; }
    public Guid TenantId { get; set; }
    public long ContactId { get; set; }
    public string Title { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    // Nullable for activities created by the legacy application.
    public string? RequestKey { get; set; }
    public bool WebhookSent { get; set; }
    public bool NotificationCreated { get; set; }
}