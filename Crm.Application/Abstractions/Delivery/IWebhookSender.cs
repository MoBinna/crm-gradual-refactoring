using Crm.Domain;

namespace Crm.Application;

public interface IWebhookSender
{
    Task Send(Activity activity, CancellationToken cancellationToken);
}
