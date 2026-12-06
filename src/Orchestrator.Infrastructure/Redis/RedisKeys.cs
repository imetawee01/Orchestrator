namespace Orchestrator.Infrastructure.Redis;

public static class RedisKeys
{
    public static string Quota(string employeeId, string dateKey) => $"quota:{employeeId}:{dateKey}";

    public static string InFlight(string employeeId) => $"inflight:{employeeId}";

    public static string Session(string employeeId) => $"session:{employeeId}";

    public static string Pending(Guid sessionId) => $"pending:{sessionId:D}";
}
