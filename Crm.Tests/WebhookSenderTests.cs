using System.Net;
using Crm.Domain;
using Crm.Infrastructure;

namespace Crm.Tests;

public sealed class WebhookSenderTests
{
    [Fact]
    public async Task Sends_json_with_stable_idempotency_key()
    {
        var activity = new Activity { Id = 42, TenantId = Guid.NewGuid(), ContactId = 7, Title = "Call" };
        var handler = new Receiver(HttpStatusCode.NoContent);
        using var client = new HttpClient(handler);
        var sender = new WebhookSender(client, new(new Uri("https://receiver.example/events")));
        await sender.Send(activity, default);
        await sender.Send(activity, default);
        Assert.Equal(2, handler.Keys.Count);
        Assert.Equal(handler.Keys[0], handler.Keys[1]);
        Assert.Contains("42", handler.Body);
    }

    [Fact]
    public async Task Unsuccessful_response_is_reported_for_retry()
    {
        using var client = new HttpClient(new Receiver(HttpStatusCode.ServiceUnavailable));
        var sender = new WebhookSender(client, new(new Uri("https://receiver.example/events")));
        await Assert.ThrowsAsync<HttpRequestException>(() => sender.Send(new Activity(), default));
    }

    private sealed class Receiver(HttpStatusCode status) : HttpMessageHandler
    {
        public List<string> Keys { get; } = [];
        public string Body { get; private set; } = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Keys.Add(request.Headers.GetValues("Idempotency-Key").Single());
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status);
        }
    }
}
