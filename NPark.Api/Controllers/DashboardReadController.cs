using System.Text.Json;
using System.Text.Json.Serialization;
using BuildingBlock.Api;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using NPark.Application.Feature.Dashboard;

namespace NPark.Api.Controllers;

public abstract class DashboardReadController(ISender sender) : ControllerBase
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(), new TechnicalTimestampConverter() }
    };

    protected async Task<IActionResult> Read(Section section, DashboardFilter filter, CancellationToken ct, Guid? id = null)
    {
        var allowed = DashboardFilter.Parameters(section).Split(' ');
        if (Request.Query.Any(p => !allowed.Contains(p.Key, StringComparer.OrdinalIgnoreCase) || p.Value.Count != 1))
            return InvalidFilter("Unknown or repeated dashboard parameter.");
        var result = await sender.Send(new DashboardQuery(section, filter, id), ct);
        if (!result.IsSuccess && result.Errors.FirstOrDefault() is { Code: "Dashboard.InvalidFilter" } error)
            return InvalidFilter(error.Message);
        if (!result.IsSuccess && result.Errors.Any(e => e.Type is BuildingBlock.Domain.Results.ErrorType.Unknown
            or BuildingBlock.Domain.Results.ErrorType.Infrastructure))
            return Problem(statusCode: 500, title: "Unable to read the dashboard section.");
        return result.IsSuccess ? new JsonResult(result.Value, Json) : result.ToIActionResult(ct);
    }

    private ObjectResult InvalidFilter(string detail)
    {
        var result = Problem(statusCode: 400, title: "Invalid dashboard filter", detail: detail);
        if (result.Value is ProblemDetails problem) problem.Extensions["code"] = "Dashboard.InvalidFilter";
        return result;
    }

    // SQL datetime2 loses Kind. Local business dates are projected as DateOnly or DateTimeOffset.
    private sealed class TechnicalTimestampConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.GetDateTime();
        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
            writer.WriteStringValue(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
