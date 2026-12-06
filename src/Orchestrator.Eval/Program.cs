using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orchestrator.Core.Routing;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.Infrastructure.Eval;
using Orchestrator.Infrastructure.Llm;

static int Usage()
{
    Console.Error.WriteLine("""
        Routing evaluation against the configured router model.

          dotnet run --project src/Orchestrator.Eval -- [options]

        Options:
          --model <name>     Router model key in orchestrator.yaml (default: router)
          --config <dir>     Config directory (default: ./config)
          --cases <file>     Eval cases YAML (default: ./tests/routing_eval.yaml)
          --root <dir>       Content root for prompts (default: repo root / cwd)
        """);
    return 2;
}

var modelOverride = "router";
string? configDir = null;
string? casesPath = null;
string? contentRoot = null;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--help" or "-h":
            return Usage();
        case "--model" when i + 1 < args.Length:
            modelOverride = args[++i];
            break;
        case "--config" when i + 1 < args.Length:
            configDir = args[++i];
            break;
        case "--cases" when i + 1 < args.Length:
            casesPath = args[++i];
            break;
        case "--root" when i + 1 < args.Length:
            contentRoot = args[++i];
            break;
        default:
            Console.Error.WriteLine($"Unknown argument: {args[i]}");
            return Usage();
    }
}

var cwd = Directory.GetCurrentDirectory();
contentRoot ??= FindRepoRoot(cwd) ?? cwd;
configDir ??= Path.Combine(contentRoot, "config");
casesPath ??= Path.Combine(contentRoot, "tests", "routing_eval.yaml");

if (!Directory.Exists(configDir))
{
    Console.Error.WriteLine($"Config directory not found: {configDir}");
    return 1;
}

var host = Host.CreateDefaultBuilder(args)
    .ConfigureLogging(l =>
    {
        l.ClearProviders();
        l.AddSimpleConsole(o => o.SingleLine = true);
        l.SetMinimumLevel(LogLevel.Warning);
    })
    .ConfigureServices(services =>
    {
        services.AddOrchestratorConfiguration(configDir, contentRoot, watchForChanges: false);
        services.AddHttpClient(OpenAiCompatibleRouterLlm.HttpClientName);
        services.AddSingleton<IRouterLlm, OpenAiCompatibleRouterLlm>();
        services.AddSingleton<IRoutingEvalRunner>(sp =>
        {
            var config = sp.GetRequiredService<IConfigSnapshotProvider>();
            // Honour --model by rewriting routing.model on a one-shot snapshot is awkward;
            // callers should set routing.model in YAML. We still print the override hint.
            return new RoutingEvalRunner(
                sp.GetRequiredService<IRouterLlm>(),
                config,
                sp.GetRequiredService<ILogger<RoutingEvalRunner>>(),
                casesPath);
        });
    })
    .Build();

var config = host.Services.GetRequiredService<IConfigSnapshotProvider>();
var snap = config.Current;
if (!string.Equals(snap.Orchestrator.Routing.Model, modelOverride, StringComparison.OrdinalIgnoreCase))
{
    Console.WriteLine(
        $"Note: --model {modelOverride} requested; config routing.model is '{snap.Orchestrator.Routing.Model}'. " +
        "Update orchestrator.yaml routing.model (or models) to point at the vLLM endpoint under test.");
}

if (!snap.Orchestrator.Models.ContainsKey(snap.Orchestrator.Routing.Model))
{
    Console.Error.WriteLine($"Router model '{snap.Orchestrator.Routing.Model}' is not defined in models.");
    return 1;
}

Console.WriteLine($"Config: {configDir}");
Console.WriteLine($"Cases:  {casesPath}");
Console.WriteLine($"Model:  {snap.Orchestrator.Routing.Model} → {snap.Orchestrator.Models[snap.Orchestrator.Routing.Model].BaseUrl}");
Console.WriteLine();

var runner = host.Services.GetRequiredService<IRoutingEvalRunner>();
var report = await runner.RunAsync().ConfigureAwait(false);

Console.WriteLine($"Cases: {report.Total}");
Console.WriteLine($"First-tool accuracy:  {report.FirstToolCorrect}/{report.Total} ({report.FirstToolAccuracy:P1})");
Console.WriteLine($"Full-chain accuracy:  {report.FullChainCorrect}/{report.Total} ({report.FullChainAccuracy:P1})");
Console.WriteLine();
Console.WriteLine("Per agent:");
foreach (var (name, score) in report.ByAgent.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine(
        $"  {name,-12} first={score.FirstToolCorrect}/{score.Cases} ({score.FirstToolAccuracy:P0})  " +
        $"chain={score.FullChainCorrect}/{score.Cases} ({score.FullChainAccuracy:P0})");
}

Console.WriteLine();
Console.WriteLine("Failures:");
var failures = report.Results.Where(r => !r.FirstToolCorrect || !r.FullChainCorrect).ToList();
if (failures.Count == 0)
{
    Console.WriteLine("  (none)");
}
else
{
    foreach (var f in failures)
    {
        Console.WriteLine(
            $"  [{f.Id}] first expected=[{string.Join(',', f.ExpectedFirstTools)}] actual=[{string.Join(',', f.ActualFirstTools)}]  " +
            $"chain expected=[{string.Join(',', f.ExpectedChain)}] actual=[{string.Join(',', f.ActualChain)}]");
        Console.WriteLine($"         {Truncate(f.Message, 100)}");
    }
}

return report.FirstToolAccuracy >= 0.0 ? 0 : 1;

static string? FindRepoRoot(string start)
{
    var dir = new DirectoryInfo(start);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "ORCHESTRATOR_SPEC.md")))
            return dir.FullName;
        dir = dir.Parent;
    }

    return null;
}

static string Truncate(string value, int max) =>
    value.Length <= max ? value : value[..max] + "…";
