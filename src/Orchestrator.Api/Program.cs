using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Orchestrator.Api.Auth;
using Orchestrator.Api.Endpoints;
using Orchestrator.Api.Middleware;
using Orchestrator.Core.Feedback;
using Orchestrator.Core.Masking;
using Orchestrator.Core.Observability;
using Orchestrator.Core.Routing;
using Orchestrator.Infrastructure.Agents;
using Orchestrator.Infrastructure.Auth;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Eval;
using Orchestrator.Infrastructure.Feedback;
using Orchestrator.Infrastructure.Observability;
using Orchestrator.Infrastructure.Persistence;
using Orchestrator.Infrastructure.Persistence.Entities;
using Orchestrator.Infrastructure.Redis;
using Serilog;
using Serilog.Formatting.Compact;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .WriteTo.Console(new RenderedCompactJsonFormatter()));

var contentRoot = builder.Environment.ContentRootPath;
var repoRootCandidate = Path.GetFullPath(Path.Combine(contentRoot, "..", ".."));
var repoRoot = File.Exists(Path.Combine(repoRootCandidate, "ORCHESTRATOR_SPEC.md"))
    ? repoRootCandidate
    : contentRoot;

var configDirectory = builder.Configuration["ConfigDirectory"]
    ?? (Directory.Exists(Path.Combine(repoRoot, "config"))
        ? Path.Combine(repoRoot, "config")
        : Path.Combine(contentRoot, "config"));

builder.Services.AddOrchestratorConfiguration(
    configDirectory: configDirectory,
    contentRoot: repoRoot,
    watchForChanges: builder.Configuration.GetValue("Config:Watch", true));

builder.Services.AddOrchestratorRedis(builder.Configuration);
builder.Services.AddOrchestratorAuth(repoRoot);
builder.Services.AddOrchestratorRouting();
builder.Services.AddOrchestratorPersistence(builder.Configuration);
builder.Services.AddOrchestratorObservability(builder.Configuration);

builder.Services.AddOpenTelemetry()
    .WithMetrics(metrics =>
    {
        metrics.AddMeter(OrchestratorMetrics.MeterName);
        metrics.AddAspNetCoreInstrumentation();
        metrics.AddPrometheusExporter();
    });

builder.Services.AddSingleton<IMaskingService>(sp =>
{
    var config = sp.GetRequiredService<IConfigSnapshotProvider>();
    return MaskingService.FromOptions(config.Current.Orchestrator.Logging);
});

builder.Services.AddSingleton<ITurnOwnershipStore, InMemoryTurnOwnershipStore>();
builder.Services.AddSingleton<IRoutingEvalRunner>(sp =>
{
    var cases = Path.Combine(repoRoot, "tests", "routing_eval.yaml");
    return new RoutingEvalRunner(
        sp.GetRequiredService<IRouterLlm>(),
        sp.GetRequiredService<IConfigSnapshotProvider>(),
        sp.GetRequiredService<ILogger<RoutingEvalRunner>>(),
        File.Exists(cases) ? cases : null);
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AdminAuth.RateLimitPolicy, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.User.Identity?.Name
                          ?? httpContext.Connection.RemoteIpAddress?.ToString()
                          ?? "anon",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("Admin:RateLimitPerMinute", 60),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Services.AddSingleton<LocalJwtIssuer>();
builder.Services.AddSingleton<IPasswordHasher<AppUserEntity>, PasswordHasher<AppUserEntity>>();

var app = builder.Build();

_ = app.Services.GetRequiredService<IConfigSnapshotProvider>();
app.Services.BindOrchestratorMetricsProviders();

app.Services.GetRequiredService<LocalJwtIssuer>().EnsureJwksWritten();

if (!builder.Configuration.GetValue("Persistence:UseInMemory", true)
    && builder.Configuration.GetValue("Persistence:MigrateOnStartup", false))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<OrchestratorDbContext>();
    db.Database.Migrate();
}

await AuthUserSeeder.SeedAdminIfEmptyAsync(app.Services);

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseSerilogRequestLogging();
app.UseMiddleware<ApiKeyEmailGuardMiddleware>();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false,
    ResultStatusCodes =
    {
        [HealthStatus.Healthy] = StatusCodes.Status200OK
    }
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(ObservabilityServiceCollectionExtensions.ReadyTag)
});

app.MapPrometheusScrapingEndpoint().DisableHttpMetrics();

app.MapAuthEndpoints();

if (app.Environment.IsDevelopment())
    app.MapDevAuthEndpoints();

app.MapQuotaEndpoints();
app.MapSessionEndpoints();
app.MapChatEndpoints();
app.MapFeedbackEndpoints();
app.MapAdminEndpoints();

app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
