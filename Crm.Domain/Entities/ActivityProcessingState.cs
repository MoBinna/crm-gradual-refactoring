namespace Crm.Domain;

public sealed class ActivityProcessingState
{
    public Guid TenantId { get; set; }
    public long ActivityId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; }
}