using Crm.Domain;

namespace Crm.Application;

public interface IActivityRepository
{
    Task<Activity?> Create(Guid tenantId, RegisterActivityCommand request, DateTime createdAt, CancellationToken ct);
}