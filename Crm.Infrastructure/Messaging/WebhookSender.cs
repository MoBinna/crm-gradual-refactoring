using System.Net.Http.Json;
using Crm.Domain;
using Crm.Application;

namespace Crm.Infrastructure;

public sealed record WebhookDestination(Uri? Url);

public sealed class WebhookSender(HttpClient client, WebhookDestination destination) : IWebhookSender
{
    public async Task Send(Activity activity, CancellationToken cancellationToken)
    {
        if (destination.Url is null || destination.Url.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Configure Webhook:Url with an absolute HTTPS destination.");

        using var request = new HttpRequestMessage(HttpMethod.Post, destination.Url);
        request.Headers.Add("Idempotency-Key", $"activity:{activity.TenantId:N}:{activity.Id}:webhook");
        request.Content = JsonContent.Create(new
        {
            activity.Id,
            activity.TenantId,
            activity.ContactId,
            activity.Title,
            activity.CreatedAt
        });
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
