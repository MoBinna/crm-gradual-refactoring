using Crm.Application;
using MassTransit;
namespace Crm.Infrastructure;

public sealed class NotificationConsumer(INotificationRepository notifications) : IConsumer<ActivityRegistered>
{
    public Task Consume(ConsumeContext<ActivityRegistered> context) =>
        notifications.CreateForActivity(context.Message.TenantId, context.Message.ActivityId, context.CancellationToken);
}
