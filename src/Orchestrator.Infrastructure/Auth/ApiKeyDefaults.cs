namespace Orchestrator.Infrastructure.Auth;

public static class ApiKeyDefaults
{
    public const string AuthenticationScheme = "ApiKey";
    public const string PolicyScheme = "OrchestratorAuth";
    public const string KeyPrefix = "orch_live_";
    public const string UserEmailHeader = "X-User-Email";
    public const string ApiKeyIdClaim = "api_key_id";
}
