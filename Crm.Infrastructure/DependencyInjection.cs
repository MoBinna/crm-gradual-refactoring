using Crm.Application;
using Crm.Infrastructure.Data;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Crm.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddCrm(this IServiceCollection services, IConfiguration configuration,
        bool consumeNotifications = true)
    {
        var connection = configuration.GetConnectionString("Crm") ??
                         throw new InvalidOperationException("ConnectionStrings:Crm is required.");
        services.AddDbContext<CrmDbContext>(o => o.UseSqlServer(connection));
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<BackfillBatch>();
        services.AddScoped<LegacyStateReconciler>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<IWebhookDelivery, WebhookDelivery>();
        services.AddScoped<IWebhookSender>(provider => provider.GetRequiredService<WebhookSender>());
        var webhookUrl = configuration["Webhook:Url"];
        services.AddSingleton(new WebhookDestination(
            Uri.TryCreate(webhookUrl, UriKind.Absolute, out var destination) ? destination : null));
        services.AddHttpClient<WebhookSender>(client => client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        var ownerName = configuration["Processing:Owner"] ?? "Worker";
        if (!Enum.TryParse<ProcessingOwner>(ownerName, true, out var owner)
            || !Enum.IsDefined(owner))
            throw new InvalidOperationException("Processing:Owner must be Legacy or Worker.");
        services.AddSingleton(new ProcessingOwnership(owner));
        services.AddScoped<LegacyProcessingCompletion>();
        services.AddScoped<IRegisterActivityHandler, RegisterActivityHandler>();
        services.AddScoped<ActivityRepository>();
        services.AddScoped<IActivityRepository>(sp => sp.GetRequiredService<ActivityRepository>());
        services.AddScoped<IActivityReader>(sp => sp.GetRequiredService<ActivityRepository>());
        services.AddOptions<SqlTransportOptions>().Configure(o => o.ConnectionString = connection);
        // Transport schema initialization must be explicitly enabled by an operator.
        if (bool.TryParse(configuration["MassTransit:InitializeTransport"], out var initialize) && initialize)
            services.AddSqlServerMigrationHostedService();
        services.AddMassTransit(x =>
        {
            if (consumeNotifications)
            {
                x.AddConsumer<NotificationConsumer>();
                x.AddConsumer<WebhookConsumer>();
            }
            x.AddEntityFrameworkOutbox<CrmDbContext>(outbox =>
            {
                outbox.UseSqlServer();
                outbox.UseBusOutbox();
            });
            x.UsingSqlServer((context, cfg) =>
            {
                cfg.UseMessageRetry(r => r.Interval(5, TimeSpan.FromSeconds(5)));
                cfg.ConfigureEndpoints(context);
            });
        });
        return services;
    }
}