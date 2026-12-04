using Crm.Domain;

namespace Crm.Application;

public sealed class RegisterActivityHandler(IActivityRepository store, IActivityReader reader, TimeProvider clock)
    : IRegisterActivityHandler
{
    public async Task<RegistrationResult> Register(Guid tenantId, RegisterActivityCommand request, CancellationToken ct)
    {
        if (tenantId == Guid.Empty
            || request.ContactId <= 0
            || string.IsNullOrWhiteSpace(request.Title)
            || request.Title.Length > 500
            || string.IsNullOrWhiteSpace(request.RequestKey)
            || request.RequestKey.Length > 128)
            return new(RegistrationStatus.Invalid);
        var previous = await reader.Find(tenantId, request.RequestKey, ct);
        if (previous is not null) return Replay(previous, request);
        try
        {
            var activity = await store.Create(tenantId, request, clock.GetUtcNow().UtcDateTime, ct);
            return activity is null
                ? new(RegistrationStatus.ContactNotFound)
                : new(RegistrationStatus.Created, new(activity.Id, activity.CreatedAt));
        }
        catch (DuplicateRequestException)
        {
            var winner = await reader.Find(tenantId, request.RequestKey, ct)
                         ?? throw new InvalidOperationException(
                             "Concurrent request did not produce a readable activity.");
            return Replay(winner, request);
        }
    }

    private static RegistrationResult Replay(Activity activity, RegisterActivityCommand request) =>
        activity.ContactId == request.ContactId &&
        string.Equals(activity.Title, request.Title, StringComparison.Ordinal)
            ? new(RegistrationStatus.Replayed, new(activity.Id, activity.CreatedAt))
            : new(RegistrationStatus.Conflict);
}