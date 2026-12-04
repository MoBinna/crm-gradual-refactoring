namespace Crm.Domain;

public sealed class Contact
{
    public long Id { get; set; }
    public Guid TenantId { get; set; }
    public DateTime? LastActivityAt { get; set; }
}