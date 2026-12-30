using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace NPark.Infrastructure.Options;

public sealed class DatabaseStartupRetryOptions
{
    public int IntervalSeconds { get; init; } = 5;
    public int ConnectionTimeoutSeconds { get; init; } = 5;
    public int LogWarningIntervalSeconds { get; init; } = 30;

    internal static DatabaseStartupRetryOptions Load(IConfiguration configuration, ILogger logger)
    {
        var section = configuration.GetSection("Database:StartupRetry");
        var defaults = new DatabaseStartupRetryOptions();
        return new()
        {
            IntervalSeconds = Seconds(nameof(IntervalSeconds), defaults.IntervalSeconds, 3600),
            ConnectionTimeoutSeconds = Seconds(nameof(ConnectionTimeoutSeconds), defaults.ConnectionTimeoutSeconds, 60),
            LogWarningIntervalSeconds = Seconds(nameof(LogWarningIntervalSeconds), defaults.LogWarningIntervalSeconds, 86400)
        };

        int Seconds(string key, int fallback, int maximum)
        {
            var value = section[key];
            if (value is null)
                return fallback;
            if (int.TryParse(value, out var seconds) && seconds >= 1 && seconds <= maximum)
                return seconds;

            logger.LogWarning("Invalid Database:StartupRetry:{Setting}. Using {Seconds} seconds.", key, fallback);
            return fallback;
        }
    }
}
