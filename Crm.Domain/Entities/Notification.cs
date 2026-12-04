namespace Crm.Domain;

public sealed class Notification
{
    public long Id { get; set; }
    public Guid TenantId { get; set; }
    public long ActivityId { get; set; }
    public DateTime CreatedAt { get; set; }
}