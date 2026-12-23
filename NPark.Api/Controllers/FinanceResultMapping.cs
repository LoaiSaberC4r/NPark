using BuildingBlock.Api;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Mvc;
using NPark.Domain.Resource;

namespace NPark.Api.Controllers;

// ExceptionMappingBehavior may supply exception text for unexpected failures.
// Keep the standard status, trace ID and public conflict details for known application errors.
internal static class FinanceResultMapping
{
    internal static IActionResult ToFinanceActionResult<T>(this Result<T> result, CancellationToken ct = default) =>
        result.IsSuccess ? result.ToIActionResult(ct) : result.Errors.Select(SafeError).ToActionProblem(ct);

    internal static IActionResult ToFinanceActionResult(this Result result, CancellationToken ct = default) =>
        result.IsSuccess ? result.ToIActionResult(ct) : result.Errors.Select(SafeError).ToActionProblem(ct);

    private static Error SafeError(Error error) =>
        error.Type == ErrorType.Unknown || error.Source is "Exception" or "HTTP"
            ? error with { Message = ErrorMessage.ResourceManager.GetString("Finance.Unexpected") ?? "Request failed." }
            : error;
}
