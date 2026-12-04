using Crm.Application;
using MassTransit;
namespace Crm.Infrastructure;

public sealed class WebhookConsumer(IWebhookDelivery delivery) : IConsumer<WebhookRequested>
{
    public Task Consume(ConsumeContext<WebhookRequested> context) =>
        delivery.Deliver(context.Message.TenantId, context.Message.ActivityId, context.CancellationToken);
}
