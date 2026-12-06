using System.Text.RegularExpressions;
using Orchestrator.Infrastructure.Auth;

namespace Orchestrator.Api.Middleware;

/// <summary>
/// Returns 400 when an API key Bearer token is used without a valid X-User-Email.
/// </summary>
public sealed class ApiKeyEmailGuardMiddleware
{
    private static readonly Regex EmailRegex = new(
        @"^[^@\s]+@[^@\s]+\.[^@\s]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private readonly RequestDelegate _next;

    public ApiKeyEmailGuardMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var token = header["Bearer ".Length..].Trim();
            if (token.StartsWith(ApiKeyDefaults.KeyPrefix, StringComparison.Ordinal))
            {
                var email = context.Request.Headers[ApiKeyDefaults.UserEmailHeader].ToString().Trim();
                if (string.IsNullOrWhiteSpace(email))
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        error = $"Header {ApiKeyDefaults.UserEmailHeader} is required for API key requests."
                    }).ConfigureAwait(false);
                    return;
                }

                if (!EmailRegex.IsMatch(email))
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        error = $"Header {ApiKeyDefaults.UserEmailHeader} must be a valid email address."
                    }).ConfigureAwait(false);
                    return;
                }
            }
        }

        await _next(context).ConfigureAwait(false);
    }
}
