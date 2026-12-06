using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orchestrator.Core.Tracing;
using Orchestrator.Infrastructure.Persistence.Entities;

namespace Orchestrator.Infrastructure.Persistence;

public sealed class NullTraceWriter : ITraceWriter
{
    public static readonly NullTraceWriter Instance = new();
    public long DroppedCount => 0;
    public bool TryEnqueue(TurnTrace trace) => true;
}

public sealed class ChannelTraceWriter : ITraceWriter
{
    private readonly Channel<TurnTrace> _channel;
    private long _dropped;

    public ChannelTraceWriter(int capacity = 1000)
    {
        _channel = Channel.CreateBounded<TurnTrace>(new BoundedChannelOptions(capacity)
        {
            // Wait mode: TryWrite returns false when full — we treat that as a dropped trace.
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    }

    public ChannelReader<TurnTrace> Reader => _channel.Reader;

    public long DroppedCount => Interlocked.Read(ref _dropped);

    public bool TryEnqueue(TurnTrace trace)
    {
        if (_channel.Writer.TryWrite(trace))
            return true;

        Interlocked.Increment(ref _dropped);
        return false;
    }
}

/// <summary>
/// Drains the trace channel and batch-inserts into SQL Server.
/// </summary>
public sealed class TraceWriterBackgroundService : BackgroundService
{
    private readonly ChannelTraceWriter _writer;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IEmployeeKeyHasher _hasher;
    private readonly ILogger<TraceWriterBackgroundService> _logger;
    private readonly int _batchSize;
    private readonly TimeSpan _batchDelay;

    public TraceWriterBackgroundService(
        ChannelTraceWriter writer,
        IServiceScopeFactory scopeFactory,
        IEmployeeKeyHasher hasher,
        ILogger<TraceWriterBackgroundService> logger,
        int batchSize = 25,
        TimeSpan? batchDelay = null)
    {
        _writer = writer;
        _scopeFactory = scopeFactory;
        _hasher = hasher;
        _logger = logger;
        _batchSize = batchSize;
        _batchDelay = batchDelay ?? TimeSpan.FromMilliseconds(250);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<TurnTrace>(_batchSize);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                while (batch.Count < _batchSize &&
                       _writer.Reader.TryRead(out var item))
                {
                    batch.Add(item);
                }

                if (batch.Count == 0)
                {
                    var waited = await _writer.Reader
                        .WaitToReadAsync(stoppingToken)
                        .ConfigureAwait(false);
                    if (!waited)
                        break;
                    continue;
                }

                // brief linger to accumulate a batch
                using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                delayCts.CancelAfter(_batchDelay);
                try
                {
                    while (batch.Count < _batchSize &&
                           await _writer.Reader.WaitToReadAsync(delayCts.Token).ConfigureAwait(false) &&
                           _writer.Reader.TryRead(out var more))
                    {
                        batch.Add(more);
                    }
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
                    // batch delay elapsed
                }

                await PersistBatchAsync(batch, stoppingToken).ConfigureAwait(false);
                batch.Clear();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Trace writer batch failed; will retry with next batch.");
                batch.Clear();
                await Task.Delay(500, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task PersistBatchAsync(List<TurnTrace> batch, CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrchestratorDbContext>();
        await PersistBatchAsync(db, _hasher, batch, cancellationToken).ConfigureAwait(false);
        _logger.LogDebug("Persisted {Count} turn traces", batch.Count);
    }

    public static async Task PersistBatchAsync(
        OrchestratorDbContext db,
        IEmployeeKeyHasher hasher,
        IReadOnlyList<TurnTrace> batch,
        CancellationToken cancellationToken = default)
    {
        foreach (var trace in batch)
        {
            var turn = new TurnEntity
            {
                TurnId = trace.TurnId,
                SessionId = trace.SessionId,
                EmployeeKey = hasher.Hash(trace.EmployeeId),
                EmployeeRoles = JsonSerializer.Serialize(trace.EmployeeRoles),
                CreatedAt = DateTimeOffset.UtcNow,
                MessageMasked = trace.MessageMasked,
                Answer = trace.Answer,
                Outcome = trace.Outcome,
                IsConfirmation = trace.IsConfirmation,
                Hops = trace.Hops,
                LatencyMs = trace.LatencyMs,
                PromptTokens = trace.PromptTokens,
                CompletionTokens = trace.CompletionTokens,
                RouterModel = trace.RouterModel,
                ConfigVersion = trace.ConfigVersion,
                PromptVersion = trace.PromptVersion,
                ToolCalls = trace.ToolCalls.Select(tc => new ToolCallEntity
                {
                    TurnId = trace.TurnId,
                    Seq = tc.Seq,
                    AgentName = tc.AgentName,
                    RequestText = tc.RequestText,
                    ConfirmedActionId = tc.ConfirmedActionId,
                    Status = tc.Status,
                    ActionId = tc.ActionId,
                    LatencyMs = tc.LatencyMs,
                    CreatedAt = DateTimeOffset.UtcNow
                }).ToList()
            };

            db.Turns.Add(turn);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
