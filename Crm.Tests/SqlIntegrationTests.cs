using MassTransit.EntityFrameworkCoreIntegration;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Crm.Application;
using Crm.Domain;
using Crm.Infrastructure;
using Crm.Infrastructure.Data;
using MassTransit;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Crm.Tests;

[Trait("Category", "SqlIntegration")]
public sealed class SqlIntegrationTests : IAsyncLifetime
{
    private DbContextOptions<CrmDbContext> options = null!;
    private readonly Guid tenant = Guid.NewGuid();
    private long contactId;

    public async Task InitializeAsync()
    {
        var connection = Environment.GetEnvironmentVariable("CRM_TEST_SQL")
                         ?? throw new InvalidOperationException(
                             "Set CRM_TEST_SQL to a SQL Server connection with CREATE DATABASE permission. Tests create and delete only their own uniquely named database.");
        var builder = new SqlConnectionStringBuilder(connection)
        { InitialCatalog = "CrmTests_" + Guid.NewGuid().ToString("N") };
        options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlServer(builder.ConnectionString).Options;
        await using var db = new CrmDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var contact = new Contact { TenantId = tenant };
        db.Contacts.Add(contact);
        await db.SaveChangesAsync();
        contactId = contact.Id;
    }

    public async Task DisposeAsync()
    {
        if (options is null) return;
        await using var db = new CrmDbContext(options);
        await db.Database.EnsureDeletedAsync();
    }

    private static Mock<IPublishEndpoint> Publisher(bool fail = false)
    {
        var publisher = new Mock<IPublishEndpoint>();
        publisher.Setup(p => p.Publish(It.IsAny<ActivityRegistered>(), It.IsAny<CancellationToken>()))
            .Returns(fail
                ? Task.FromException(new InvalidOperationException("Injected publish failure"))
                : Task.CompletedTask);
        return publisher;
    }

    [Fact]
    public async Task Concurrent_notification_deliveries_create_exactly_one_effect()
    {
        long id;
        await using (var seed = new CrmDbContext(options))
            id = (await new ActivityRepository(seed, Publisher().Object)
                .Create(tenant, new(contactId, "Concurrent consumers", "consumers"), DateTime.UtcNow, default))!.Id;
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var db = new CrmDbContext(options);
            await new NotificationRepository(db, NullLogger<NotificationRepository>.Instance)
                .CreateForActivity(tenant, id, default);
        }));
        await using var verify = new CrmDbContext(options);
        Assert.Equal(1, await verify.Notifications.CountAsync());
        Assert.Equal("Completed", (await verify.ProcessingStates.SingleAsync(s => s.Kind == "Notification")).Status);
    }

    [Fact]
    public async Task Late_webhook_failure_cannot_regress_a_completed_delivery()
    {
        long id;
        await using (var seed = new CrmDbContext(options))
            id = (await new ActivityRepository(seed, Publisher().Object)
                .Create(tenant, new(contactId, "Webhook race", "webhook-race"), DateTime.UtcNow, default))!.Id;
        var sender = new Mock<IWebhookSender>();
        sender.Setup(s => s.Send(It.IsAny<Activity>(), It.IsAny<CancellationToken>())).Returns(async () =>
        {
            await using var winner = new CrmDbContext(options);
            await winner.ProcessingStates.Where(s => s.ActivityId == id && s.Kind == "Webhook")
                .ExecuteUpdateAsync(update => update.SetProperty(s => s.Status, "Completed"));
            throw new HttpRequestException("Late failure from competing delivery");
        });
        await using (var db = new CrmDbContext(options))
            await Assert.ThrowsAsync<HttpRequestException>(() => new WebhookDelivery(db, sender.Object,
                NullLogger<WebhookDelivery>.Instance).Deliver(tenant, id, default));
        await using var verify = new CrmDbContext(options);
        Assert.Equal("Completed", (await verify.ProcessingStates.SingleAsync(s => s.Kind == "Webhook")).Status);
    }

    [Fact]
    public async Task Outbox_persists_messages_before_worker_starts_and_delivers_afterward()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Crm"] = new CrmDbContext(options).Database.GetConnectionString(),
            ["MassTransit:InitializeTransport"] = "true"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCrm(configuration);
        services.AddScoped<IWebhookSender>(_ => new SuccessfulWebhookSender());
        await using var provider = services.BuildServiceProvider();
        using (var scope = provider.CreateScope())
            await scope.ServiceProvider.GetRequiredService<IRegisterActivityHandler>()
                .Register(tenant, new(contactId, "Offline worker", "offline"), default);
        await using (var verify = new CrmDbContext(options))
        {
            Assert.Equal(2, await verify.Set<OutboxMessage>().CountAsync());
            Assert.Empty(await verify.Notifications.ToListAsync());
        }
        var hosted = provider.GetServices<IHostedService>().ToArray();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            foreach (var service in hosted) await service.StartAsync(timeout.Token);
            while (true)
            {
                await using var verify = new CrmDbContext(options);
                if (await verify.ProcessingStates.CountAsync(s => s.Status == "Completed", timeout.Token) == 2) break;
                await Task.Delay(100, timeout.Token);
            }
        }
        finally
        {
            foreach (var service in hosted.Reverse()) await service.StopAsync(default);
        }
    }

    [Fact]
    public async Task Webhook_retries_http_failure_and_records_completion()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var receiver = builder.Build();
        var calls = 0;
        var keys = new List<string>();
        receiver.MapPost("/events", async (HttpContext context) =>
        {
            keys.Add(context.Request.Headers["Idempotency-Key"].ToString());
            await context.Request.Body.CopyToAsync(Stream.Null);
            context.Response.StatusCode = Interlocked.Increment(ref calls) == 1 ? 503 : 204;
        });
        await receiver.StartAsync();
        var address = receiver.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        // Test-only adapter permits a plain HTTP loopback receiver; production requires HTTPS.
        using var client = new HttpClient(new LoopbackHttpHandler());
        var destination = new Uri(address.Replace("http://", "https://") + "/events");
        var sender = new WebhookSender(client, new WebhookDestination(destination));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Crm"] = new CrmDbContext(options).Database.GetConnectionString(),
            ["MassTransit:InitializeTransport"] = "true"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCrm(configuration);
        services.AddScoped<IWebhookSender>(_ => sender);
        await using var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().ToArray();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            foreach (var service in hosted) await service.StartAsync(timeout.Token);
            using (var scope = provider.CreateScope())
                await scope.ServiceProvider.GetRequiredService<IRegisterActivityHandler>()
                    .Register(tenant, new(contactId, "HTTP retry", "http-retry"), timeout.Token);
            while (true)
            {
                await using var verify = new CrmDbContext(options);
                if (await verify.ProcessingStates.AnyAsync(s => s.Kind == "Webhook" && s.Status == "Completed", timeout.Token)) break;
                await Task.Delay(100, timeout.Token);
            }
            Assert.Equal(2, calls);
            Assert.Equal(keys[0], keys[1]);
        }
        finally
        {
            foreach (var service in hosted.Reverse()) await service.StopAsync(default);
            await receiver.StopAsync();
        }
    }

    private sealed class LoopbackHttpHandler : DelegatingHandler
    {
        public LoopbackHttpHandler() : base(new HttpClientHandler { AllowAutoRedirect = false }) { }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = new UriBuilder(request.RequestUri!) { Scheme = "http" };
            request.RequestUri = uri.Uri;
            return base.SendAsync(request, cancellationToken);
        }
    }

    [Fact]
    public async Task Shared_ownership_overrides_stale_host_configuration_for_new_registrations()
    {
        await using var db = new CrmDbContext(options);
        db.Set<ProcessingControl>().Add(new ProcessingControl { Id = 1, Owner = "Legacy" });
        await db.SaveChangesAsync();
        var repository = new ActivityRepository(db, Publisher().Object, new ProcessingOwnership(ProcessingOwner.Worker));
        var old = await repository.Create(tenant, new(contactId, "Before switch", "before"), DateTime.UtcNow, default);
        await db.Set<ProcessingControl>().ExecuteUpdateAsync(s => s.SetProperty(x => x.Owner, "Worker"));
        var current = await repository.Create(tenant, new(contactId, "After switch", "after"), DateTime.UtcNow, default);
        Assert.Equal(2, await db.ProcessingStates.CountAsync(s => s.ActivityId == old!.Id && s.Status == "LegacyPending"));
        Assert.Equal(2, await db.ProcessingStates.CountAsync(s => s.ActivityId == current!.Id && s.Status == "Pending"));
    }

    [Fact]
    public async Task Backfill_converges_with_concurrent_legacy_inserts_and_success_updates()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = Task.Run(async () =>
        {
            await start.Task;
            for (var i = 0; i < 40; i++)
            {
                await using var db = new CrmDbContext(options);
                var activity = new Activity { TenantId = tenant, ContactId = contactId, Title = "Concurrent history", CreatedAt = DateTime.UtcNow };
                db.Activities.Add(activity);
                await db.SaveChangesAsync(timeout.Token);
                await db.Activities.Where(a => a.Id == activity.Id).ExecuteUpdateAsync(
                    update => update.SetProperty(a => a.NotificationCreated, true).SetProperty(a => a.WebhookSent, true), timeout.Token);
            }
        });
        var backfill = Task.Run(async () =>
        {
            await start.Task;
            for (var i = 0; i < 20; i++)
            {
                await using var db = new CrmDbContext(options);
                await new BackfillBatch(db).Execute(timeout.Token);
                await new LegacyStateReconciler(db).Execute(timeout.Token);
                await Task.Delay(5, timeout.Token);
            }
        });
        start.SetResult();
        await Task.WhenAll(writer, backfill);
        // Final reconciliation after all old writers have drained is the cutover prerequisite.
        await using var verify = new CrmDbContext(options);
        await new BackfillBatch(verify).Execute(timeout.Token);
        await new LegacyStateReconciler(verify).Execute(timeout.Token);
        Assert.Equal(40, await verify.Activities.CountAsync());
        Assert.Equal(80, await verify.ProcessingStates.CountAsync());
        Assert.Equal(80, await verify.ProcessingStates.CountAsync(s => s.Status == "Completed"));
        Assert.Empty(await verify.Notifications.ToListAsync());
    }

    [Fact]
    public async Task Backfill_resumes_in_a_new_context_and_never_reprocesses_historical_effects()
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await using (var seed = new CrmDbContext(options))
        {
            await seed.Database.ExecuteSqlInterpolatedAsync($@"INSERT dbo.crmActivity
                (TenantId,ContactId,Title,CreatedAt,NotificationCreated,WebhookSent)
                SELECT TOP (12000) {tenant}, {contactId}, N'Volume history', SYSUTCDATETIME(), 1, 0
                FROM sys.all_objects a CROSS JOIN sys.all_objects b");
            await new BackfillBatch(seed).Execute(default);
            Assert.Equal(2000, await seed.ProcessingStates.CountAsync());
        }
        // Dispose simulates stopping between committed batches; restart uses persisted missing state.
        for (var i = 0; i < 13; i++)
        {
            await using var restarted = new CrmDbContext(options);
            await new BackfillBatch(restarted).Execute(default);
        }
        await using var verify = new CrmDbContext(options);
        Assert.Equal(12000, await verify.Activities.CountAsync());
        Assert.Equal(24000, await verify.ProcessingStates.CountAsync());
        Assert.Equal(12000, await verify.ProcessingStates.CountAsync(s => s.Status == "Completed"));
        Assert.Equal(12000, await verify.ProcessingStates.CountAsync(s => s.Status == "LegacyUnconfirmed"));
        Assert.Empty(await verify.Notifications.ToListAsync());
        Console.WriteLine($"12000-row backfill including seeding and assertions: {timer.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task Legacy_expansion_and_backfill_can_be_rerun_without_losing_history()
    {
        await using var db = new CrmDbContext(options);
        await db.Database.EnsureDeletedAsync();
        var connectionString = db.Database.GetConnectionString()!;
        var databaseName = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        var master = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" };
        await using (var admin = new SqlConnection(master.ConnectionString))
        {
            await admin.OpenAsync();
            await using var create = new SqlCommand($"CREATE DATABASE [{databaseName}]", admin);
            await create.ExecuteNonQueryAsync();
        }
        async Task RunScript(string name)
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "scripts", name));
            foreach (var batch in System.Text.RegularExpressions.Regex.Split(sql, @"^GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline))
                if (!string.IsNullOrWhiteSpace(batch)) await db.Database.ExecuteSqlRawAsync(batch);
        }
        await RunScript("legacy-test-schema.sql");
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.cntContact (TenantId) VALUES ({tenant})");
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.crmActivity (TenantId,ContactId,Title,CreatedAt,WebhookSent,NotificationCreated) VALUES ({tenant},1,N'Historical',SYSUTCDATETIME(),0,1)");
        await RunScript("expand-legacy.sql");
        await RunScript("expand-legacy.sql");
        await RunScript("backfill.sql");
        await RunScript("backfill.sql");
        Assert.Equal(1, await db.Activities.CountAsync());
        Assert.Equal(2, await db.ProcessingStates.CountAsync());
        Assert.True((await db.Activities.SingleAsync()).NotificationCreated);
        // An old writer completes after backfill has passed the row.
        await db.Database.ExecuteSqlRawAsync("UPDATE dbo.crmActivity SET WebhookSent = 1");
        await RunScript("reconcile-legacy.sql");
        await RunScript("reconcile-legacy.sql");
        Assert.Equal(2, await db.ProcessingStates.CountAsync(s => s.Status == "Completed"));
        await RunScript("validate-migration.sql");
    }

    [Fact]
    public async Task Backfill_is_rerunnable_and_preserves_existing_worker_state()
    {
        await using var db = new CrmDbContext(options);
        var old = new Activity { TenantId = tenant, ContactId = contactId, Title = "Historical", CreatedAt = DateTime.UtcNow, NotificationCreated = true };
        db.Activities.Add(old);
        await db.SaveChangesAsync();
        var batch = new BackfillBatch(db);
        await batch.Execute(default);
        await batch.Execute(default);
        Assert.Equal(2, await db.ProcessingStates.CountAsync());
        Assert.Equal("Completed", (await db.ProcessingStates.SingleAsync(s => s.Kind == "Notification")).Status);
        Assert.Equal("LegacyUnconfirmed", (await db.ProcessingStates.SingleAsync(s => s.Kind == "Webhook")).Status);
        Assert.Empty(await db.Notifications.ToListAsync());
    }

    [Fact]
    public async Task Legacy_owned_activity_is_not_published_and_completion_updates_both_states()
    {
        var publisher = Publisher();
        long activityId;
        await using (var db = new CrmDbContext(options))
        {
            var activity = await new ActivityRepository(db, publisher.Object, new ProcessingOwnership(ProcessingOwner.Legacy))
                .Create(tenant, new(contactId, "Legacy call", "legacy"), DateTime.UtcNow, default);
            activityId = activity!.Id;
            publisher.Verify(p => p.Publish(It.IsAny<ActivityRegistered>(), It.IsAny<CancellationToken>()), Times.Never);
        }
        await using (var db = new CrmDbContext(options))
            await new LegacyProcessingCompletion(db).RecordSuccess(tenant, activityId, "Notification", default);
        await using var verify = new CrmDbContext(options);
        Assert.True((await verify.Activities.SingleAsync()).NotificationCreated);
        Assert.Equal("Completed", (await verify.ProcessingStates.SingleAsync(s => s.Kind == "Notification")).Status);
        Assert.Equal("LegacyPending", (await verify.ProcessingStates.SingleAsync(s => s.Kind == "Webhook")).Status);
    }

    [Fact]
    public async Task Transactional_outbox_delivers_notification_over_sql_transport()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Crm"] = new CrmDbContext(options).Database.GetConnectionString(),
            ["MassTransit:InitializeTransport"] = "true"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCrm(configuration);
        services.AddScoped<IWebhookSender>(_ => new SuccessfulWebhookSender());
        await using var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().ToArray();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            foreach (var service in hosted) await service.StartAsync(timeout.Token);
            using (var scope = provider.CreateScope())
            {
                var result = await scope.ServiceProvider.GetRequiredService<IRegisterActivityHandler>()
                    .Register(tenant, new(contactId, "Outbox delivery", "outbox"), timeout.Token);
                Assert.Equal(RegistrationStatus.Created, result.Status);
            }

            while (true)
            {
                await using var verify = new CrmDbContext(options);
                if (await verify.Notifications.AnyAsync(timeout.Token)
                    && await verify.ProcessingStates.AnyAsync(s => s.Kind == "Webhook" && s.Status == "Completed", timeout.Token)) break;
                await Task.Delay(100, timeout.Token);
            }

            await using var final = new CrmDbContext(options);
            Assert.Equal(1, await final.Notifications.CountAsync(timeout.Token));
            Assert.Equal("Completed",
                (await final.ProcessingStates.SingleAsync(s => s.Kind == "Notification", timeout.Token)).Status);
        }
        finally
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            foreach (var service in hosted.Reverse()) await service.StopAsync(stop.Token);
        }
    }

    [Fact]
    public async Task Publish_failure_rolls_back_activity_contact_and_processing_state()
    {
        await using (var db = new CrmDbContext(options))
            await Assert.ThrowsAsync<InvalidOperationException>(() => new ActivityRepository(db, Publisher(true).Object)
                .Create(tenant, new(contactId, "Call", "rollback"), DateTime.UtcNow, default));
        await using var verify = new CrmDbContext(options);
        Assert.Empty(await verify.Activities.ToListAsync());
        Assert.Empty(await verify.ProcessingStates.ToListAsync());
        Assert.Null((await verify.Contacts.SingleAsync()).LastActivityAt);
    }

    [Fact]
    public async Task Concurrent_duplicate_registrations_create_one_activity()
    {
        async Task<RegistrationResult> Register()
        {
            await using var db = new CrmDbContext(options);
            var store = new ActivityRepository(db, Publisher().Object);
            return await new RegisterActivityHandler(store, store, TimeProvider.System)
                .Register(tenant, new(contactId, "Call", "same-key"), default);
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Register()));
        Assert.Single(results.Where(r => r.Status == RegistrationStatus.Created));
        Assert.All(results,
            r => Assert.Contains(r.Status, new[] { RegistrationStatus.Created, RegistrationStatus.Replayed }));
        Assert.Single(results.Select(r => r.Activity!.Id).Distinct());
        await using var verify = new CrmDbContext(options);
        Assert.Equal(1, await verify.Activities.CountAsync());
        Assert.Equal(2, await verify.ProcessingStates.CountAsync());
    }

    [Fact]
    public async Task Repeated_notification_processing_creates_one_notification()
    {
        Activity activity;
        await using (var db = new CrmDbContext(options))
            activity = (await new ActivityRepository(db, Publisher().Object).Create(tenant,
                new(contactId, "Call", "notification"), DateTime.UtcNow, default))!;
        for (var i = 0; i < 2; i++)
        {
            await using var db = new CrmDbContext(options);
            var context = new Mock<ConsumeContext<ActivityRegistered>>();
            context.SetupGet(c => c.Message).Returns(new ActivityRegistered(tenant, activity.Id));
            await new NotificationConsumer(new NotificationRepository(db, NullLogger<NotificationRepository>.Instance)).Consume(context.Object);
        }

        await using var verify = new CrmDbContext(options);
        Assert.Equal(1, await verify.Notifications.CountAsync());
        Assert.Equal("Completed", (await verify.ProcessingStates.SingleAsync(s => s.Kind == "Notification")).Status);
    }
    private sealed class SuccessfulWebhookSender : IWebhookSender
    {
        public Task Send(Activity activity, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}