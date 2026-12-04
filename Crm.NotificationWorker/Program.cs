using Microsoft.Extensions.DependencyInjection;
using Crm.Infrastructure;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddCrm(builder.Configuration, consumeNotifications: true);
if (bool.TryParse(builder.Configuration["Backfill:Enabled"], out var backfillEnabled) && backfillEnabled)
    builder.Services.AddHostedService<BackfillWorker>();
await builder.Build().RunAsync();