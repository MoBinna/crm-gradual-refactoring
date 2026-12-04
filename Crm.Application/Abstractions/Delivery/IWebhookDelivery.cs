namespace Crm.Application;

public interface IWebhookDelivery
{
    Task Deliver(Guid tenantId, long activityId, CancellationToken cancellationToken);
}
