using System.Collections.Concurrent;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

// Script queue: each POST /v1/chat/completions dequeues one scripted response.
// Seed via POST /admin/script with { "responses": [ { "content": "..." } | { "tool_calls": [...] } ] }
var scripts = new ConcurrentQueue<JsonElement>();

app.MapPost("/admin/script", async (HttpRequest request) =>
{
    using var doc = await JsonDocument.ParseAsync(request.Body);
    if (!doc.RootElement.TryGetProperty("responses", out var responses))
        return Results.BadRequest(new { error = "responses array required" });

    while (scripts.TryDequeue(out _)) { }

    foreach (var item in responses.EnumerateArray())
        scripts.Enqueue(item.Clone());

    return Results.Ok(new { queued = scripts.Count });
});

app.MapPost("/v1/chat/completions", async (HttpRequest request) =>
{
    _ = await new StreamReader(request.Body).ReadToEndAsync();

    if (!scripts.TryDequeue(out var scripted))
    {
        return Results.Json(new
        {
            id = "chatcmpl-mock",
            choices = new[]
            {
                new
                {
                    index = 0,
                    message = new { role = "assistant", content = "No scripted response was queued." },
                    finish_reason = "stop"
                }
            },
            usage = new { prompt_tokens = 10, completion_tokens = 5 }
        });
    }

    object message;
    if (scripted.TryGetProperty("tool_calls", out var toolCalls))
    {
        message = new
        {
            role = "assistant",
            content = (string?)null,
            tool_calls = JsonSerializer.Deserialize<object>(toolCalls.GetRawText())
        };
    }
    else
    {
        var content = scripted.TryGetProperty("content", out var c) ? c.GetString() : "";
        message = new { role = "assistant", content };
    }

    return Results.Json(new
    {
        id = "chatcmpl-mock",
        choices = new[]
        {
            new
            {
                index = 0,
                message,
                finish_reason = scripted.TryGetProperty("tool_calls", out _) ? "tool_calls" : "stop"
            }
        },
        usage = new { prompt_tokens = 12, completion_tokens = 8 }
    });
});

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.Run();

public partial class Program;
