using Orchestrator.Infrastructure.ConfigStore;
using Shouldly;

namespace Orchestrator.UnitTests.Configuration;

public sealed class EnvPlaceholderResolverTests
{
    [Fact]
    public void Resolve_replaces_env_placeholders()
    {
        Environment.SetEnvironmentVariable("ORCH_TEST_KEY", "secret-value");
        try
        {
            var input = "api_key: ${ENV:ORCH_TEST_KEY}";
            EnvPlaceholderResolver.Resolve(input).ShouldBe("api_key: secret-value");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ORCH_TEST_KEY", null);
        }
    }

    [Fact]
    public void Resolve_missing_env_becomes_empty()
    {
        Environment.SetEnvironmentVariable("ORCH_MISSING_KEY", null);
        EnvPlaceholderResolver.Resolve("x=${ENV:ORCH_MISSING_KEY};").ShouldBe("x=;");
    }

    [Fact]
    public void ContainsPlaceholder_detects_pattern()
    {
        EnvPlaceholderResolver.ContainsPlaceholder("${ENV:FOO}").ShouldBeTrue();
        EnvPlaceholderResolver.ContainsPlaceholder("plain").ShouldBeFalse();
    }
}
