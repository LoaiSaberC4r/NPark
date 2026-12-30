using System.ComponentModel;
using Microsoft.Data.SqlClient;

namespace NPark.Infrastructure.Services.Startup;

internal static class StartupConnectivity
{
    // Only used for connection opening and read-only schema discovery.
    internal static bool IsTemporary(Exception error) => error switch
    {
        SqlException sql => IsTemporarySqlError(sql),
        TimeoutException => true,
        Win32Exception native => IsNetworkError(native.NativeErrorCode),
        IOException or InvalidOperationException when error.InnerException is { } inner => IsTemporary(inner),
        _ => false
    };

    private static bool IsTemporarySqlError(SqlException sql)
    {
        var transient = false;
        foreach (SqlError error in sql.Errors)
        {
            if (IsNetworkError(error.Number) || error.Number is -2 or 26 or 921 or 922 or 927 or 17187 or 18401 or 40613)
                transient = true;
            // The SNI provider code is often embedded in the message with a different SQL number.
            else if (error.Message.Contains("SQL Network Interfaces, error: 26", StringComparison.OrdinalIgnoreCase) ||
                     error.Message.Contains("Error Locating Server/Instance Specified", StringComparison.OrdinalIgnoreCase))
                transient = true;
            else if (error.Number is not (0 or -1))
                return false; // Do not mask authentication, permission or other server errors.
        }
        return transient || sql.InnerException is { } inner && IsTemporary(inner);
    }

    private static bool IsNetworkError(int number) => number is
        2 or 53 or 64 or 67 or 121 or 233 or 258 or
        10050 or 10051 or 10052 or 10053 or 10054 or 10060 or 10061 or 10064 or 10065 or 11001 or 11002 or 11004;
}
