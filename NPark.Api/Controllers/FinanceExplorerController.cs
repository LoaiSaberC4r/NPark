using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NPark.Application.Feature.Dashboard;

namespace NPark.Api.Controllers;

[ApiController, Authorize(Roles = "Admin,Supervisor"), Route("api/Finance")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), 400)]
[ProducesResponseType(401), ProducesResponseType(403)]
public sealed class FinanceExplorerController(ISender sender) : DashboardReadController(sender)
{
    [HttpGet("payments/explorer")]
    [ProducesResponseType(typeof(DashboardResponse<Money[]>), 200)]
    public Task<IActionResult> Payments([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Payments, filter, ct);

    [HttpGet("settlements/explorer")]
    [ProducesResponseType(typeof(DashboardResponse<Money[]>), 200)]
    public Task<IActionResult> Settlements([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Settlements, filter, ct);

    [HttpGet("balances")]
    [ProducesResponseType(typeof(DashboardResponse<BalanceRow[]>), 200)]
    public Task<IActionResult> Balances([FromQuery] DashboardFilter filter, CancellationToken ct) =>
        Read(Section.Balances, filter, ct);
}
