using System.Text.Json;
using System.Text.Json.Serialization;
using BuildingBlock.Api;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NPark.Api.Attribute;
using NPark.Application.Feature.Dashboard;

namespace NPark.Api.Controllers;

[ApiController, Authorize(Roles = "Admin"), Permission("ViewMembershipFinance")]
[Route("api/Dashboard/v2")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(DashboardResponse), 200)]
[ProducesResponseType(typeof(ProblemDetails), 400)]
[ProducesResponseType(401), ProducesResponseType(403), ProducesResponseType(404)]
public sealed class DashboardV2Controller(ISender sender) : ControllerBase
{
    [HttpGet("overview")]
    public Task<IActionResult> Overview([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Overview, filter, ct);

    [HttpGet("traffic/summary")]
    public Task<IActionResult> Traffic([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Traffic, filter, ct);

    [HttpGet("finance/summary")]
    public Task<IActionResult> Finance([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Finance, filter, ct);

    [HttpGet("memberships/summary")]
    public Task<IActionResult> MembershipSummary([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.MembershipSummary, filter, ct);

    [HttpGet("gates/summary")]
    public Task<IActionResult> Gates([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Gates, filter, ct);

    [HttpGet("traffic/trends")]
    public Task<IActionResult> TrafficTrends([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.TrafficTrends, filter, ct);

    [HttpGet("traffic/heatmap")]
    public Task<IActionResult> Heatmap([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Heatmap, filter, ct);

    [HttpGet("occupancy/history")]
    public Task<IActionResult> Occupancy([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Occupancy, filter, ct);

    [HttpGet("finance/trends")]
    public Task<IActionResult> FinanceTrends([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.FinanceTrends, filter, ct);

    [HttpGet("memberships/analytics")]
    public Task<IActionResult> MembershipAnalytics([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.MembershipAnalytics, filter, ct);

    [HttpGet("tickets")]
    public Task<IActionResult> Tickets([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Tickets, filter, ct);

    [HttpGet("entry-requests")]
    public Task<IActionResult> EntryRequests([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.EntryRequests, filter, ct);

    [HttpGet("gate-operations")]
    public Task<IActionResult> Operations([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Operations, filter, ct);

    [HttpGet("memberships")]
    public Task<IActionResult> Memberships([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Memberships, filter, ct);

    [HttpGet("alerts")]
    public Task<IActionResult> Alerts([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Alerts, filter, ct);

    [HttpGet("activity")]
    public Task<IActionResult> Activity([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Activity, filter, ct);

    [HttpGet("tickets/{ticketId:guid}")]
    public Task<IActionResult> Ticket(Guid ticketId, CancellationToken ct) =>
        Read(Section.Ticket, new(), ct, ticketId);

    [HttpGet("tickets/{ticketId:guid}/timeline")]
    public Task<IActionResult> Timeline(Guid ticketId, [FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Timeline, filter, ct, ticketId);

    [HttpGet("entry-requests/{id:guid}")]
    public Task<IActionResult> EntryRequest(Guid id, CancellationToken ct) =>
        Read(Section.EntryRequest, new(), ct, id);

    [HttpGet("gate-operations/{id:guid}")]
    public Task<IActionResult> Operation(Guid id, CancellationToken ct) =>
        Read(Section.Operation, new(), ct, id);

    [HttpGet("gates/{id:guid}")]
    public Task<IActionResult> Gate(Guid id, [FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Gate, filter, ct, id);

    [HttpGet("memberships/{id:guid}")]
    public Task<IActionResult> Membership(Guid id, CancellationToken ct) =>
        Read(Section.Membership, new(), ct, id);

    [HttpGet("/api/Finance/payments/explorer")]
    public Task<IActionResult> Payments([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Payments, filter, ct);

    [HttpGet("/api/Finance/settlements/explorer")]
    public Task<IActionResult> Settlements([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Settlements, filter, ct);

    [HttpGet("/api/User/{id:guid}/financial-profile"), Permission("Read")]
    public Task<IActionResult> Employee(Guid id, CancellationToken ct) =>
        Read(Section.Employee, new(), ct, id);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(), new TechnicalTimestampConverter() }
    };

    private async Task<IActionResult> Read(Section section, DashboardFilter filter, CancellationToken ct, Guid? id = null)
    {
        var allowed = DashboardFilter.Parameters(section).Split(' ');
        if (Request.Query.Any(p => !allowed.Contains(p.Key, StringComparer.OrdinalIgnoreCase) || p.Value.Count != 1))
            return Problem(statusCode: 400, detail: "Unknown or repeated dashboard parameter.");
        var result = await sender.Send(new DashboardQuery(section, filter, id), ct);
        if (!result.IsSuccess && result.Errors.FirstOrDefault() is { Code: "Dashboard.InvalidFilter" } error)
            return Problem(statusCode: 400, title: "Invalid dashboard filter", detail: error.Message);
        if (!result.IsSuccess && result.Errors.Any(e => e.Type is BuildingBlock.Domain.Results.ErrorType.Unknown
            or BuildingBlock.Domain.Results.ErrorType.Infrastructure))
            return Problem(statusCode: 500, title: "Unable to read the dashboard section.");
        return result.IsSuccess ? new JsonResult(result.Value, Json) : result.ToIActionResult(ct);
    }

    // SQL datetime2 loses Kind. Local business dates are projected as DateOnly or DateTimeOffset.
    private sealed class TechnicalTimestampConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.GetDateTime();
        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
            writer.WriteStringValue(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
