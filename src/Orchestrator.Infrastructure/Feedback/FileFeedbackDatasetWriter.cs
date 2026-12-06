using System.Text.Json;
using Orchestrator.Core.Contracts;

namespace Orchestrator.Infrastructure.Feedback;

public interface IFeedbackDatasetWriter
{
    Task AppendAsync(FeedbackDatasetRow row, CancellationToken cancellationToken = default);
}

public sealed record FeedbackDatasetRow(
    Guid FeedbackId,
    Guid TurnId,
    DateTimeOffset CreatedAt,
    short? Rating,
    string? Comment,
    string? CorrectedAnswer,
    string? AgentName,
    string? AnswerSource,
    string EmployeeKey);

public sealed class FileFeedbackDatasetWriter : IFeedbackDatasetWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _path;

    public FileFeedbackDatasetWriter(string path)
    {
        _path = path;
    }

    public async Task AppendAsync(FeedbackDatasetRow row, CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var line = JsonSerializer.Serialize(row, JsonOptions) + Environment.NewLine;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await File.AppendAllTextAsync(_path, line, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }
}
