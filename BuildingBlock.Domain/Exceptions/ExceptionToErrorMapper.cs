using BuildingBlock.Domain.Results;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BuildingBlock.Domain.Exceptions
{
    public static class ExceptionToErrorMapper
    {
        public static Error ToError(Exception ex) => ex switch
        {
            ArgumentException aex
                => Error.Domain(ErrorCodes.Common.BadRequest, aex.Message, source: "Exception"),
            KeyNotFoundException knf
                => Error.NotFound(ErrorCodes.User.NotFound, knf.Message, source: "Exception"),
            UnauthorizedAccessException
                => Error.Security(ErrorCodes.Common.Unauthorized, "Unauthorized.", source: "Exception"),
            OperationCanceledException
                => Error.Infra(ErrorCodes.Common.InfraTimeout, "Request was canceled.", retryAfter: TimeSpan.FromSeconds(1)),
#if NET8_0_OR_GREATER
            DbUpdateConcurrencyException
                => Error.Conflict(ErrorCodes.Common.Conflict, "Concurrency conflict.", source: "EFCore"),
            _ when IsSqlDeadlock(ex)
                => Error.Conflict(ErrorCodes.Common.Conflict, "A concurrent database operation conflicted with this request.", source: "SQLServer"),
            DbUpdateException dbex when IsUniqueViolation(dbex)
                => Error.Conflict(ErrorCodes.Common.Conflict, "Unique constraint violated.", source: "EFCore"),
            _ when FindSqlException(ex) is not null
                => Error.Infra("Database.Unavailable", "The database operation could not be completed.", source: "SQLServer"),
#endif
            HttpRequestException hex
                => Error.Infra(ErrorCodes.Common.InfraTimeout, hex.Message, source: "HTTP"),
            _ => Error.Unknown("Unknown.Exception", ex.ToString(), source: ex.GetType().FullName)
            //Should be ex.Tostring() unhandled service exception
        };

#if NET8_0_OR_GREATER

        private static bool IsUniqueViolation(DbUpdateException ex)
            => ex.InnerException is SqlException sql && sql.Number is 2627 or 2601;

        private static bool IsSqlDeadlock(Exception exception) => FindSqlException(exception)?.Number == 1205;

        private static SqlException? FindSqlException(Exception exception)
        {
            for (Exception? cause = exception; cause is not null; cause = cause.InnerException)
            {
                if (cause is SqlException sql)
                    return sql;
            }
            return null;
        }

#endif
    }
}
