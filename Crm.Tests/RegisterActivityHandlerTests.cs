using Crm.Application;
using Crm.Domain;

namespace Crm.Tests;

public sealed class RegisterActivityHandlerTests
{
    private static readonly Guid Tenant = Guid.NewGuid();
    private static readonly RegisterActivityCommand Request = new(7, "Call", "key-1");

    [Fact]
    public async Task Invalid_request_does_not_touch_storage()
    {
        var store = new Store();
        var result =
            await new RegisterActivityHandler(store, store, TimeProvider.System).Register(Tenant,
                Request with { Title = " " }, default);
        Assert.Equal(RegistrationStatus.Invalid, result.Status);
        Assert.Equal(0, store.Reads);
        Assert.Equal(0, store.Creates);
    }

    [Fact]
    public async Task Duplicate_request_returns_original_without_creating()
    {
        var store = new Store { Existing = Existing() };
        var result =
            await new RegisterActivityHandler(store, store, TimeProvider.System).Register(Tenant, Request, default);
        Assert.Equal(RegistrationStatus.Replayed, result.Status);
        Assert.Equal(42, result.Activity!.Id);
        Assert.Equal(0, store.Creates);
    }

    [Fact]
    public async Task Reused_key_with_changed_payload_is_conflict()
    {
        var store = new Store { Existing = Existing() };
        var result =
            await new RegisterActivityHandler(store, store, TimeProvider.System).Register(Tenant,
                Request with { ContactId = 9 }, default);
        Assert.Equal(RegistrationStatus.Conflict, result.Status);
        Assert.Equal(0, store.Creates);
    }

    [Fact]
    public async Task Concurrent_winner_is_returned_after_unique_constraint_race()
    {
        var store = new Store { Race = true };
        var result =
            await new RegisterActivityHandler(store, store, TimeProvider.System).Register(Tenant, Request, default);
        Assert.Equal(RegistrationStatus.Replayed, result.Status);
        Assert.Equal(42, result.Activity!.Id);
        Assert.Equal(1, store.Creates);
    }

    [Fact]
    public async Task Missing_contact_is_reported()
    {
        var store = new Store();
        var result =
            await new RegisterActivityHandler(store, store, TimeProvider.System).Register(Tenant, Request, default);
        Assert.Equal(RegistrationStatus.ContactNotFound, result.Status);
    }

    [Fact]
    public void Inner_layers_do_not_reference_frameworks_or_outer_layers()
    {
        foreach (var assembly in new[] { typeof(Activity).Assembly, typeof(IRegisterActivityHandler).Assembly })
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(),
                a => a.Name!.StartsWith("Microsoft.EntityFrameworkCore") || a.Name.StartsWith("MassTransit") ||
                     a.Name.StartsWith("Crm.Infrastructure") || a.Name.StartsWith("Crm.Api"));
    }

    private static Activity Existing() => new()
    {
        Id = 42,
        TenantId = Tenant,
        ContactId = Request.ContactId,
        Title = Request.Title,
        RequestKey = Request.RequestKey
    };

    private sealed class Store : IActivityRepository, IActivityReader
    {
        public Activity? Existing { get; set; }
        public bool Race { get; init; }
        public int Reads { get; private set; }
        public int Creates { get; private set; }

        public Task<Activity?> Find(Guid tenantId, string key, CancellationToken ct)
        {
            Assert.Equal(Tenant, tenantId);
            Assert.Equal(Request.RequestKey, key);
            Reads++;
            return Task.FromResult(Existing);
        }

        public Task<Activity?> Create(Guid tenantId, RegisterActivityCommand request, DateTime createdAt,
            CancellationToken ct)
        {
            Creates++;
            if (Race)
            {
                Existing = RegisterActivityHandlerTests.Existing();
                throw new DuplicateRequestException();
            }

            return Task.FromResult<Activity?>(null);
        }
    }
}