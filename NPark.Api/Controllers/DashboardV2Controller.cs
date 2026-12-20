using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NPark.Api.Attribute;
using NPark.Application.Feature.Dashboard;

namespace NPark.Api.Controllers;

[ApiController, Authorize(Roles = "Admin"), Permission("ViewMembershipFinance")]
[Route("api/Dashboard/v2")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), 400)]
[ProducesResponseType(401), ProducesResponseType(403), ProducesResponseType(404)]
public sealed class DashboardV2Controller(ISender sender) : DashboardReadController(sender)
{
    [HttpGet("overview")]
    [ProducesResponseType(typeof(DashboardResponse<OverviewData>), 200)]
    public Task<IActionResult> Overview([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Overview, filter, ct);

    [HttpGet("traffic/summary")]
    [ProducesResponseType(typeof(DashboardResponse<TrafficSummary>), 200)]
    public Task<IActionResult> Traffic([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Traffic, filter, ct);

    [HttpGet("finance/summary")]
    [ProducesResponseType(typeof(DashboardResponse<FinanceSummary>), 200)]
    public Task<IActionResult> Finance([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Finance, filter, ct);

    [HttpGet("memberships/summary")]
    [ProducesResponseType(typeof(DashboardResponse<MembershipSummaryData>), 200)]
    public Task<IActionResult> MembershipSummary([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.MembershipSummary, filter, ct);

    [HttpGet("gates/summary")]
    [ProducesResponseType(typeof(DashboardResponse<GateSummary>), 200)]
    public Task<IActionResult> Gates([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Gates, filter, ct);

    [HttpGet("traffic/trends")]
    [ProducesResponseType(typeof(DashboardResponse<TrafficSeries>), 200)]
    public Task<IActionResult> TrafficTrends([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.TrafficTrends, filter, ct);

    [HttpGet("traffic/heatmap")]
    [ProducesResponseType(typeof(DashboardResponse<HeatmapData>), 200)]
    public Task<IActionResult> Heatmap([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Heatmap, filter, ct);

    [HttpGet("occupancy/history")]
    [ProducesResponseType(typeof(DashboardResponse<OccupancyHistory>), 200)]
    public Task<IActionResult> Occupancy([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Occupancy, filter, ct);

    [HttpGet("finance/trends")]
    [ProducesResponseType(typeof(DashboardResponse<FinanceSeries>), 200)]
    public Task<IActionResult> FinanceTrends([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.FinanceTrends, filter, ct);

    [HttpGet("memberships/analytics")]
    [ProducesResponseType(typeof(DashboardResponse<MembershipAnalyticsData>), 200)]
    public Task<IActionResult> MembershipAnalytics([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.MembershipAnalytics, filter, ct);

    [HttpGet("tickets")]
    [ProducesResponseType(typeof(DashboardResponse<TicketSession[]>), 200)]
    public Task<IActionResult> Tickets([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Tickets, filter, ct);

    [HttpGet("entry-requests")]
    [ProducesResponseType(typeof(DashboardResponse<EntryRequestRow[]>), 200)]
    public Task<IActionResult> EntryRequests([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.EntryRequests, filter, ct);

    [HttpGet("gate-operations")]
    [ProducesResponseType(typeof(DashboardResponse<OperationRow[]>), 200)]
    public Task<IActionResult> Operations([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Operations, filter, ct);

    [HttpGet("memberships")]
    [ProducesResponseType(typeof(DashboardResponse<MemberRow[]>), 200)]
    public Task<IActionResult> Memberships([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Memberships, filter, ct);

    [HttpGet("alerts")]
    [ProducesResponseType(typeof(DashboardResponse<DashboardAlert[]>), 200)]
    public Task<IActionResult> Alerts([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Alerts, filter, ct);

    [HttpGet("activity")]
    [ProducesResponseType(typeof(DashboardResponse<DashboardEvent[]>), 200)]
    public Task<IActionResult> Activity([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Activity, filter, ct);

    [HttpGet("tickets/{ticketId:guid}")]
    [ProducesResponseType(typeof(DashboardResponse<TicketDetail>), 200)]
    public Task<IActionResult> Ticket(Guid ticketId, CancellationToken ct) =>
        Read(Section.Ticket, new(), ct, ticketId);

    [HttpGet("tickets/{ticketId:guid}/timeline")]
    [ProducesResponseType(typeof(DashboardResponse<DashboardEvent[]>), 200)]
    public Task<IActionResult> Timeline(Guid ticketId, [FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Timeline, filter, ct, ticketId);

    [HttpGet("entry-requests/{id:guid}")]
    [ProducesResponseType(typeof(DashboardResponse<EntryRequestRow>), 200)]
    public Task<IActionResult> EntryRequest(Guid id, CancellationToken ct) =>
        Read(Section.EntryRequest, new(), ct, id);

    [HttpGet("gate-operations/{id:guid}")]
    [ProducesResponseType(typeof(DashboardResponse<OperationRow>), 200)]
    public Task<IActionResult> Operation(Guid id, CancellationToken ct) =>
        Read(Section.Operation, new(), ct, id);

    [HttpGet("gates/{id:guid}")]
    [ProducesResponseType(typeof(DashboardResponse<GateSummary>), 200)]
    public Task<IActionResult> Gate(Guid id, [FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Gate, filter, ct, id);

    [HttpGet("memberships/{id:guid}")]
    [ProducesResponseType(typeof(DashboardResponse<MemberDetail>), 200)]
    public Task<IActionResult> Membership(Guid id, CancellationToken ct) =>
        Read(Section.Membership, new(), ct, id);

    [HttpGet("/api/User/{id:guid}/financial-profile"), Permission("Read")]
    [ProducesResponseType(typeof(DashboardResponse<FinancialProfile>), 200)]
    public Task<IActionResult> Employee(Guid id, CancellationToken ct) =>
        Read(Section.Employee, new(), ct, id);

}
