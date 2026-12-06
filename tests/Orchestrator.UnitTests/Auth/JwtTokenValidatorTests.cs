using Microsoft.Extensions.Logging.Abstractions;
using Orchestrator.Core.Configuration;
using Orchestrator.Infrastructure.Auth;
using Orchestrator.Infrastructure.ConfigStore;
using Orchestrator.UnitTests.TestSupport;
using Shouldly;

namespace Orchestrator.UnitTests.Auth;

public sealed class JwtTokenValidatorTests : IDisposable
{
    private readonly JwtTestKeys _keys = new();
    private readonly string _root;
    private readonly string _configDir;
    private readonly string _promptsDir;

    private const string Issuer = "https://login.example/v2.0";
    private const string Audience = "api://orch";

    public JwtTokenValidatorTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "orch-jwt-" + Guid.NewGuid().ToString("N"));
        _configDir = Path.Combine(_root, "config");
        _promptsDir = Path.Combine(_root, "prompts");
        Directory.CreateDirectory(_configDir);
        Directory.CreateDirectory(_promptsDir);
        SeedConfig();
    }

    [Fact]
    public async Task Accepts_valid_token()
    {
        var validator = CreateValidator();
        var token = _keys.CreateToken(Issuer, Audience, oid: "emp-42", name: "Sara", roles: ["employee"]);

        var principal = await validator.ValidateAsync(token);
        principal.ShouldNotBeNull();
        principal!.EmployeeId.ShouldBe("emp-42");
        principal.DisplayName.ShouldBe("Sara");
        principal.Roles.ShouldContain("employee");
    }

    [Fact]
    public async Task Rejects_expired_token()
    {
        var validator = CreateValidator();
        var token = _keys.CreateToken(
            Issuer,
            Audience,
            oid: "emp-42",
            expires: DateTime.UtcNow.AddMinutes(-10),
            notBefore: DateTime.UtcNow.AddMinutes(-20));

        (await validator.ValidateAsync(token)).ShouldBeNull();
    }

    [Fact]
    public async Task Rejects_wrong_audience()
    {
        var validator = CreateValidator();
        var token = _keys.CreateToken(Issuer, "api://other", oid: "emp-42");
        (await validator.ValidateAsync(token)).ShouldBeNull();
    }

    [Fact]
    public async Task Rejects_wrong_issuer()
    {
        var validator = CreateValidator();
        var token = _keys.CreateToken("https://evil.example", Audience, oid: "emp-42");
        (await validator.ValidateAsync(token)).ShouldBeNull();
    }

    private IJwtTokenValidator CreateValidator()
    {
        var provider = new YamlConfigSnapshotProvider(
            _configDir,
            _root,
            new YamlConfigLoader(),
            new InMemoryConfigVersionStore(),
            NullLogger<YamlConfigSnapshotProvider>.Instance,
            watchForChanges: false);

        var jwks = new JwksKeyProvider(
            provider,
            _root,
            NullLogger<JwksKeyProvider>.Instance,
            httpClientFactory: null,
            refreshInterval: TimeSpan.FromHours(1));

        return new JwtTokenValidator(jwks, () => provider.Current.Orchestrator.Auth);
    }

    private void SeedConfig()
    {
        File.WriteAllText(Path.Combine(_configDir, "jwks.json"), _keys.CreateJwksJson());
        File.WriteAllText(Path.Combine(_configDir, ConfigFileNames.Orchestrator), $"""
            assistant:
              name: "Employee Assistant"
              description: "Helps"
              default_language: auto
              system_prompt_file: prompts/orchestrator_system.md
              out_of_scope_reply: "no"
            models:
              router:
                base_url: http://localhost:8000/v1
                model: test
                temperature: 0
                max_tokens: 100
                timeout_s: 30
            routing:
              model: router
            confirmation:
              confirm_words: ["yes"]
            limits:
              max_message_chars: 2000
              request_timeout_s: 90
            auth:
              issuer: {Issuer}
              audience: {Audience}
              jwks_file: config/jwks.json
              employee_id_claim: oid
              display_name_claim: name
              roles_claim: roles
              admin_role: assistant_admin
            logging:
              mask_patterns: []
            resilience:
              circuit_breaker_failures: 5
              circuit_breaker_break_seconds: 30
              circuit_breaker_half_open_probes: 1
            """);

        File.WriteAllText(Path.Combine(_configDir, ConfigFileNames.Agents), """
            agents:
              - name: knowledge
                display_name: Knowledge
                description: d
                endpoint: http://localhost/agent
                auth: none
                allowed_roles: ["*"]
            """);

        File.WriteAllText(Path.Combine(_configDir, ConfigFileNames.Quotas), """
            timezone: Asia/Riyadh
            default_daily_requests: 5
            message_when_exceeded: limit {limit}
            """);

        File.WriteAllText(Path.Combine(_promptsDir, "orchestrator_system.md"), "You are {{assistant_name}}.");
    }

    public void Dispose()
    {
        _keys.Dispose();
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, true);
        }
        catch
        {
            // ignore
        }
    }
}
