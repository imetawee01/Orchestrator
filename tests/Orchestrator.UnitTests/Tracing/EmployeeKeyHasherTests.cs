using Orchestrator.Core.Tracing;
using Shouldly;

namespace Orchestrator.UnitTests.Tracing;

public sealed class EmployeeKeyHasherTests
{
    [Fact]
    public void Hash_is_stable_hex_hmac()
    {
        var hasher = new EmployeeKeyHasher("secret-key");
        var a = hasher.Hash("emp-42");
        var b = hasher.Hash("emp-42");
        a.ShouldBe(b);
        a.Length.ShouldBe(64);
        a.ShouldBe(a.ToLowerInvariant());
    }

    [Fact]
    public void Different_employees_produce_different_keys()
    {
        var hasher = new EmployeeKeyHasher("secret-key");
        hasher.Hash("emp-1").ShouldNotBe(hasher.Hash("emp-2"));
    }

    [Fact]
    public void Different_secrets_produce_different_keys()
    {
        new EmployeeKeyHasher("a").Hash("emp").ShouldNotBe(new EmployeeKeyHasher("b").Hash("emp"));
    }
}
