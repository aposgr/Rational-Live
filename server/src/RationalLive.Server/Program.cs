using Microsoft.EntityFrameworkCore;
using RationalLive.Server;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDb>(o => o.UseSqlite(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Passwords>();
builder.Services.AddSingleton<LoginThrottle>();
builder.Services.AddSingleton<PushSignal>();
builder.Services.AddScoped<PushDispatcher>();
builder.Services.AddHostedService<PushWorker>();
builder.Services.AddHttpClient<ExpoPushClient>(http =>
{
    http.BaseAddress = new Uri("https://exp.host/--/api/v2/push/");
    http.Timeout = TimeSpan.FromSeconds(30);
    if (builder.Configuration["Expo:AccessToken"] is { Length: > 0 } token)
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
});

var app = builder.Build();

if ((app.Configuration["Admin:ApiKey"] ?? "").Length < AdminAuthFilter.MinKeyLength)
    throw new InvalidOperationException(
        $"Set Admin:ApiKey (environment variable Admin__ApiKey) to a secret of at least {AdminAuthFilter.MinKeyLength} characters.");

using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<AppDb>().Database.Migrate();

app.MapGet("/health", () => "ok");
CustomerApi.Map(app);
AdminApi.Map(app);

app.Run();

public partial class Program;
