using Crm.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddCrm(builder.Configuration, consumeNotifications: false);
var app = builder.Build();
app.MapGet("/health/live", () => Results.Ok());
app.MapControllers();
app.Run();
public partial class Program;
