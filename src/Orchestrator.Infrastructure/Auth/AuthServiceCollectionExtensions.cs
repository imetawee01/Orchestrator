using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Orchestrator.Infrastructure.ConfigStore;

namespace Orchestrator.Infrastructure.Auth;

public static class AuthServiceCollectionExtensions
{
    public static IServiceCollection AddOrchestratorAuth(
        this IServiceCollection services,
        string contentRoot)
    {
        services.AddHttpClient("jwks");
        services.AddSingleton<IJwksKeyProvider>(sp =>
        {
            var config = sp.GetRequiredService<IConfigSnapshotProvider>();
            var logger = sp.GetRequiredService<ILogger<JwksKeyProvider>>();
            var http = sp.GetRequiredService<IHttpClientFactory>();
            return new JwksKeyProvider(config, contentRoot, logger, http);
        });

        services.AddSingleton<IJwtTokenValidator>(sp =>
        {
            var keys = sp.GetRequiredService<IJwksKeyProvider>();
            var config = sp.GetRequiredService<IConfigSnapshotProvider>();
            return new JwtTokenValidator(keys, () => config.Current.Orchestrator.Auth);
        });

        services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = ApiKeyDefaults.PolicyScheme;
                options.DefaultChallengeScheme = ApiKeyDefaults.PolicyScheme;
            })
            .AddPolicyScheme(ApiKeyDefaults.PolicyScheme, "JWT or API key", options =>
            {
                options.ForwardDefaultSelector = context =>
                {
                    var header = context.Request.Headers.Authorization.ToString();
                    if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    {
                        var token = header["Bearer ".Length..].Trim();
                        if (token.StartsWith(ApiKeyDefaults.KeyPrefix, StringComparison.Ordinal))
                            return ApiKeyDefaults.AuthenticationScheme;
                    }

                    return JwtBearerDefaults.AuthenticationScheme;
                };
            })
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(
                ApiKeyDefaults.AuthenticationScheme,
                _ => { })
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateIssuerSigningKey = true,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromMinutes(2)
                };

                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context => Task.CompletedTask,
                    OnTokenValidated = context => Task.CompletedTask
                };
            });

        services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            options.Events ??= new JwtBearerEvents();

            options.Events.OnMessageReceived = async context =>
            {
                var config = context.HttpContext.RequestServices.GetRequiredService<IConfigSnapshotProvider>();
                var keys = context.HttpContext.RequestServices.GetRequiredService<IJwksKeyProvider>();
                var auth = config.Current.Orchestrator.Auth;
                var signingKeys = await keys.GetSigningKeysAsync(context.HttpContext.RequestAborted)
                    .ConfigureAwait(false);

                context.Options.TokenValidationParameters.ValidIssuer = auth.Issuer;
                context.Options.TokenValidationParameters.ValidAudience = auth.Audience;
                context.Options.TokenValidationParameters.IssuerSigningKeys = signingKeys;
                context.Options.TokenValidationParameters.NameClaimType = auth.DisplayNameClaim;
                context.Options.TokenValidationParameters.RoleClaimType = auth.RolesClaim;
            };
        });

        services.AddAuthorization();
        services.AddScoped<UserRoleResolver>();
        return services;
    }
}
