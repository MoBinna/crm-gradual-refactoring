using Crm.Domain;

namespace Crm.Application;

public interface IActivityReader
{
    Task<Activity?> Find(Guid tenantId, string key, CancellationToken ct);
}