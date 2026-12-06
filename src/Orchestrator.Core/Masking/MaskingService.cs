using System.Text.RegularExpressions;
using Orchestrator.Core.Configuration;

namespace Orchestrator.Core.Masking;

public interface IMaskingService
{
    string Mask(string input);
}

public sealed class MaskingService : IMaskingService
{
    private readonly IReadOnlyList<(string Name, Regex Regex, string ReplaceWith)> _patterns;

    public MaskingService(IEnumerable<MaskPatternOptions> patterns)
    {
        _patterns = patterns
            .Select(p => (
                p.Name,
                new Regex(p.Regex, RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)),
                p.ReplaceWith))
            .ToList();
    }

    public static MaskingService FromOptions(LoggingOptions logging) =>
        new(logging.MaskPatterns);

    public string Mask(string input)
    {
        if (string.IsNullOrEmpty(input) || _patterns.Count == 0)
            return input;

        var result = input;
        foreach (var (_, regex, replaceWith) in _patterns)
            result = regex.Replace(result, replaceWith);

        return result;
    }
}
