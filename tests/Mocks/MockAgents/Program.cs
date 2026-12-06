using System.Collections.Concurrent;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var scripts = new ConcurrentDictionary<string, ConcurrentQueue<JsonElement>>(StringComparer.OrdinalIgnoreCase);

app.MapPost("/admin/script/{agent}", async (string agent, HttpRequest request) =>
{
    using var doc = await JsonDocument.ParseAsync(request.Body);
    if (!doc.RootElement.TryGetProperty("responses", out var responses))
        return Results.BadRequest(new { error = "responses array required" });

    var queue = new ConcurrentQueue<JsonElement>();
    foreach (var item in responses.EnumerateArray())
        queue.Enqueue(item.Clone());

    scripts[agent] = queue;
    return Results.Ok(new { agent, queued = queue.Count });
});

app.MapPost("/{agent}/agent", async (string agent, HttpRequest request) =>
{
    _ = await new StreamReader(request.Body).ReadToEndAsync();

    if (scripts.TryGetValue(agent, out var queue) && queue.TryDequeue(out var scripted))
        return Results.Json(JsonSerializer.Deserialize<object>(scripted.GetRawText()));

    // Default behaviors by agent name for quick local demos.
    if (string.Equals(agent, "knowledge", StringComparison.OrdinalIgnoreCase))
    {
        return Results.Json(new
        {
            status = "done",
            answer = "Remote work is allowed up to 3 days per week.",
            sources = new[] { "IT Hardware Policy v3" }
        });
    }

    if (string.Equals(agent, "tickets", StringComparison.OrdinalIgnoreCase))
    {
        return Results.Json(new
        {
            status = "needs_confirmation",
            answer = "I can create this ticket. Please confirm.",
            action_id = "a1",
            draft_summary = "Ticket: Laptop issue, category Hardware"
        });
    }

    return Results.Json(new { status = "error", answer = $"No script for agent '{agent}'." });
});

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.Run();

public partial class Program;
