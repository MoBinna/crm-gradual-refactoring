namespace Crm.Application;

public interface INotificationRepository
{
    Task CreateForActivity(Guid tenantId, long activityId, CancellationToken cancellationToken);
}
