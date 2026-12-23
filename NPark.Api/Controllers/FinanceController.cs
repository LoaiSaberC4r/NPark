using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NPark.Application.Feature.Finance;

namespace NPark.Api.Controllers;

[ApiController, Authorize, Route("api/[controller]")]
public sealed class FinanceController(ISender sender) : ControllerBase
{
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpGet("gate-outstanding-balance")]
    public async Task<IActionResult> GateOutstandingBalance([FromQuery] GetGateOutstandingBalance query, CancellationToken ct) =>
        (await sender.Send(query, ct)).ToFinanceActionResult(ct);

    [HttpPost("gate-settlements/preview")]
    public async Task<IActionResult> PreviewDrawer(
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)]
        PreviewGateSettlement? request, CancellationToken ct) =>
        (await sender.Send(request ?? new PreviewGateSettlement(), ct)).ToFinanceActionResult(ct);

    [HttpPost("gate-settlements")]
    public async Task<IActionResult> ConfirmDrawer(ConfirmGateSettlement request, CancellationToken ct) =>
        (await sender.Send(request, ct)).ToFinanceActionResult(ct);

    [HttpGet("gate-settlements")]
    public async Task<IActionResult> DrawerHistory([FromQuery] GetGateSettlements query, CancellationToken ct) =>
        (await sender.Send(query, ct)).ToFinanceActionResult(ct);

    [HttpGet("gate-settlements/{id:guid}")]
    public async Task<IActionResult> DrawerReceipt(Guid id, CancellationToken ct) =>
        (await sender.Send(new GetGateReceipt(id, false), ct)).ToFinanceActionResult(ct);

    [HttpGet("gate-settlements/by-request/{requestId:guid}")]
    public async Task<IActionResult> DrawerByRequest(Guid requestId, CancellationToken ct) =>
        (await sender.Send(new GetGateReceipt(requestId, true), ct)).ToFinanceActionResult(ct);

    [HttpPost("settlements/preview")]
    public async Task<IActionResult> Preview(PreviewParkingSettlement command, CancellationToken ct) =>
        (await sender.Send(command, ct)).ToFinanceActionResult(ct);

    [HttpPost("settlements")]
    public async Task<IActionResult> Confirm(ConfirmParkingSettlement command, CancellationToken ct) =>
        (await sender.Send(command, ct)).ToFinanceActionResult(ct);

    [HttpGet("settlements")]
    public async Task<IActionResult> History([FromQuery] FinanceFilter filter, CancellationToken ct) =>
        (await sender.Send(new GetParkingHistory(filter), ct)).ToFinanceActionResult(ct);

    [HttpGet("settlements/{id:guid}")]
    public async Task<IActionResult> Receipt(Guid id, CancellationToken ct) =>
        (await sender.Send(new GetParkingReceipt(id, false), ct)).ToFinanceActionResult(ct);

    [HttpGet("settlements/by-request/{requestId:guid}")]
    public async Task<IActionResult> ByRequest(Guid requestId, CancellationToken ct) =>
        (await sender.Send(new GetParkingReceipt(requestId, true), ct)).ToFinanceActionResult(ct);
}
