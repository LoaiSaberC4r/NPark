using BuildingBlock.Api;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Mvc;
using NPark.Domain.Resource;

namespace NPark.Api.Controllers;

internal static class PricingResultMapping
{
    internal static IActionResult ToPricingActionResult(this Result result, CancellationToken ct) =>
        result.IsSuccess ? result.ToIActionResult(ct) : result.Errors.ToPricingProblem(ct);

    internal static IActionResult ToPricingActionResult<T>(this Result<T> result, CancellationToken ct) =>
        result.IsSuccess ? result.ToIActionResult(ct) : result.Errors.ToPricingProblem(ct);

    internal static IActionResult ToPricingProblem(this IEnumerable<Error> errors, CancellationToken ct) =>
        errors.Select(SafeError).ToActionProblem(ct);

    // The shared exception fallback can place exception text in Message. Keep status and retry semantics.
    private static Error SafeError(Error error)
    {
        if (error.Type != ErrorType.Unknown && error.Source is not ("Exception" or "HTTP"))
            return error;

        const string code = "PricingScheme.Operation.Unexpected";
        return error with { Message = ErrorMessage.ResourceManager.GetString(code) ?? code };
    }
}
