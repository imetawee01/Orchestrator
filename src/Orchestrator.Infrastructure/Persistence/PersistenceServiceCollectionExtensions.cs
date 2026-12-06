using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orchestrator.Core.Feedback;
using Orchestrator.Core.Tracing;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Feedback;

namespace Orchestrator.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    public static IServiceCollection AddOrchestratorPersistence(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var useInMemory = configuration.GetValue("Persistence:UseInMemory", true);
        var feedbackDatasetPath = configuration["Feedback:DatasetPath"];
        var hmacKey = FirstNonEmpty(
            configuration["Tracing:PseudonymHmacKey"],
            Environment.GetEnvironmentVariable("ORCH_HMAC_KEY"),
            "dev-only-change-me-orch-hmac-key");

        services.AddSingleton<IEmployeeKeyHasher>(_ => new EmployeeKeyHasher(hmacKey));
        services.TryAddSingleton<IFeedbackDatasetWriter>(_ =>
            new FileFeedbackDatasetWriter(
                string.IsNullOrWhiteSpace(feedbackDatasetPath)
                    ? Path.Combine(Directory.GetCurrentDirectory(), "data", "feedback-dataset.jsonl")
                    : feedbackDatasetPath));

        // Always register DbContext so local username/password auth can store users.
        if (useInMemory)
        {
            services.AddDbContext<OrchestratorDbContext>(o =>
                o.UseInMemoryDatabase("Orchestrator"));

            services.AddSingleton<ITraceWriter>(NullTraceWriter.Instance);
            services.TryAddSingleton<IFeedbackStore, InMemoryFeedbackStore>();
            return services;
        }

        var cs = configuration.GetConnectionString("SqlServer")
                 ?? throw new InvalidOperationException(
                     "ConnectionStrings:SqlServer is required when Persistence:UseInMemory is false.");

        services.AddDbContext<OrchestratorDbContext>(o =>
            o.UseSqlServer(cs, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "orch")));

        var capacity = configuration.GetValue("Tracing:ChannelCapacity", 1000);
        services.AddSingleton(new ChannelTraceWriter(capacity));
        services.AddSingleton<ITraceWriter>(sp => sp.GetRequiredService<ChannelTraceWriter>());
        services.AddHostedService<TraceWriterBackgroundService>();

        services.RemoveAll<IFeedbackStore>();
        services.AddSingleton<IFeedbackStore, EfFeedbackStore>();

        services.RemoveAll<IConfigVersionStore>();
        services.AddSingleton<EfConfigVersionStore>();
        services.AddSingleton<IConfigVersionStore>(sp => sp.GetRequiredService<EfConfigVersionStore>());

        return services;
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
                return value;
        }

        return "dev-only-change-me-orch-hmac-key";
    }
}
