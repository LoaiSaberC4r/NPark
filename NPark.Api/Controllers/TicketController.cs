using NPark.Application.Services;
using NPark.Application.Abstraction.Security;
using Microsoft.AspNetCore.Authorization;
using NPark.Api.Contracts;
using BuildingBlock.Api;
using BuildingBlock.Api.ControllerTemplate;
using BuildingBlock.Domain.Results;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using NPark.Api.Attribute;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Application.Feature.TicketsManagement.Command.CalculateSalary;
using NPark.Application.Feature.TicketsManagement.Command.CalculateSalaryForSubscriber;
using NPark.Application.Feature.TicketsManagement.Command.CollectDailyTicket;
using NPark.Application.Feature.TicketsManagement.Command.CollectEnterTickets;
using NPark.Application.Feature.TicketsManagement.Command.ColletByCachier;
using NPark.Application.Feature.TicketsManagement.Command.ExitTicket;
using NPark.Application.Feature.TicketsManagement.Command.ScanQrCode;
using NPark.Application.Feature.TicketsManagement.Command.SearchTicket;
using NPark.Application.Feature.TicketsManagement.Command.ValidateExitByText;
using NPark.Application.Feature.TicketsManagement.Query.GetEntryTicketForAdmin;
using NPark.Application.Feature.TicketsManagement.Query.GetExitTicketForAdmin;
using NPark.Application.Feature.TicketsManagement.Query.GetTicketDetails;
using NPark.Application.Feature.TicketsManagement.Query.GetTicketForEntryGate;
using NPark.Application.Feature.TicketsManagement.Query.GetTicketForExitGate;
using NPark.Application.Feature.TicketsManagement.Query.GetTicketInsidePark;
using NPark.Application.Feature.TicketsManagement.Query.GetTicketInsideParkV2;
using NPark.Application.Feature.TicketsManagement.Query.GetUncollectedEnterTickets;
using NPark.Application.Feature.TicketsManagement.Query.ReportTickets;
using NPark.Application.Feature.TicketsManagement.Query.SearchTicket;
using NPark.Application.Feature.TicketsManagement.Query.ValidateExitByVehicleNumber;

namespace NPark.Api.Controllers
{
    [Route("api/[controller]")]
    public class TicketController : ControllerTemplate
    {
        public TicketController(ISender sender) : base(sender)
        {
        }

        [Permission("GenerateTicket")]
        [HttpPost(nameof(AddTicketV2))]
        public Task<IActionResult> AddTicketV2([FromForm] AddTicketCommand command, CancellationToken ct) =>
            AddTicket(command with { RequireExpectedAmount = true }, ct);

        [Permission("GenerateTicket")]
        [HttpPost(nameof(AddTicket))]
        public async Task<IActionResult> AddTicket([FromForm] AddTicketCommand command, CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return EntryResult(result);
        }

        [Permission("GenerateTicket")]
        [HttpGet("EntryRequests/by-client-request/{clientRequestId:guid}")]
        public async Task<IActionResult> GetEntryRequestByClient(Guid clientRequestId, CancellationToken ct) =>
            (await sender.Send(new GetEntryRequestByClientId(clientRequestId), ct)).ToIActionResult(ct);

        [Permission("GenerateTicket")]
        [HttpGet("EntryRequests/{entryRequestId:guid}")]
        public async Task<IActionResult> GetEntryRequestStatus(Guid entryRequestId, CancellationToken cancellationToken) =>
            (await sender.Send(new GetEntryRequest(entryRequestId), cancellationToken)).ToIActionResult();

        [Permission("GenerateTicket")]
        [HttpPost("EntryRequests/{entryRequestId:guid}/Attempts")]
        public async Task<IActionResult> RetryEntry(Guid entryRequestId, [FromBody] RetryEntryBody body, CancellationToken cancellationToken) =>
            EntryResult(await sender.Send(new RetryEntryRequest(entryRequestId, body.AttemptRequestId), cancellationToken));

        public sealed record RetryEntryBody(Guid AttemptRequestId);

        private IActionResult EntryResult(Result<AddTicketCommandResponse> result) =>
            result.IsSuccess && result.Value.EntryStatus is "InProgress" or "Acknowledged"
                ? AcceptedAtAction(nameof(GetEntryRequestStatus), new { entryRequestId = result.Value.EntryRequestId }, result.Value)
                : result.ToIActionResult();

        [Permission("GetTickets")]
        [HttpGet(nameof(GetTicketForEntry))]
        public async Task<IActionResult> GetTicketForEntry([FromQuery] GetTicketForEntryGateQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToIActionResult();
        }

        [Permission("GetTickets")]
        [Authorize(Roles = "Admin")]
        [Permission("ViewMembershipFinance")]
        [HttpGet(nameof(GetTicketsForEntryAdmin))]
        public async Task<IActionResult> GetTicketsForEntryAdmin([FromQuery] GetEntryTicketForAdminQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToIActionResult();
        }

        [Permission("GetTickets")]
        [HttpGet(nameof(GetTicketForExit))]
        public async Task<IActionResult> GetTicketForExit([FromQuery] GetTicketForExitGateQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToIActionResult();
        }

        [Permission("GetTickets")]
        [Authorize(Roles = "Admin")]
        [Permission("ViewMembershipFinance")]
        [HttpGet(nameof(GetTicketsForExitAdmin))]
        public async Task<IActionResult> GetTicketsForExitAdmin([FromQuery] GetExitTicketForAdminQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToIActionResult();
        }

        [Permission("GetTickets")]
        [HttpPost(nameof(VerifyBasePayment))]
        public async Task<IActionResult> VerifyBasePayment([FromBody] VerifyBasePayment request, CancellationToken ct) =>
            (await sender.Send(request, ct)).ToIActionResult();

        [Authorize]
        [HttpPost(nameof(CollectCashierV2))]
        public Task<IActionResult> CollectCashierV2([FromBody] ColletByCachierCommand command, CancellationToken ct) =>
            CollectCashier(command with { RequireExpectedAmount = true }, ct);

        [Authorize]
        [HttpPost(nameof(CollectCashier))]
        public async Task<IActionResult> CollectCashier([FromBody] ColletByCachierCommand command, CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return result.ToIActionResult();
        }

        [Permission("CollectTickets")]
        [HttpPost(nameof(CollectDailyTickets))]
        public async Task<IActionResult> CollectDailyTickets([FromBody] CollectDailyTicketCommand command, CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return result.ToIActionResult();
        }

        [Authorize]
        [HttpPost(nameof(CalculateQrCodeTicketSalary))]
        public async Task<IActionResult> CalculateQrCodeTicketSalary([FromBody] CalculateSalaryCommand command, CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return result.ToIActionResult();
        }

        [Authorize]
        [HttpPost(nameof(CalculateSalaryForSubscriberCommand))]
        public async Task<IActionResult> CalculateCardTicketSalary([FromBody] CalculateSalaryForSubscriberCommand command, CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return result.ToIActionResult();
        }

        [Authorize]
        [HttpPost(nameof(ExitTicket))]
        [ProducesResponseType(typeof(GateOperationResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(GateOperationResponse), StatusCodes.Status202Accepted)]
        public async Task<IActionResult> ExitTicket(ExitTicketCommand command, CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return result.ToOperationResponse();
        }

        [Permission("GetTickets")]
        [HttpGet(nameof(SearchTicket))]
        public async Task<IActionResult> SearchTicket([FromQuery] SearchTicketCommand query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToIActionResult();
        }

        [Permission("GetTickets")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        [HttpGet(nameof(TicketsInsideParkV2))]
        public async Task<IActionResult> TicketsInsideParkV2([FromQuery] GetTicketInsideParkV2Query query, CancellationToken ct) =>
            (await sender.Send(query, ct)).ToIActionResult();

        [Permission("GetTickets")]
        [HttpGet(nameof(TicketsInsidePark))]
        public async Task<IActionResult> TicketsInsidePark([FromQuery] GetTicketInsideParkQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToIActionResult();
        }

        [Authorize]
        [HttpPost(nameof(ScanTicket))]
        public async Task<IActionResult> ScanTicket([FromBody] ScanQrCodeCommand command, CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return result.ToIActionResult();
        }

        [Permission("ViewMembershipFinance")]
        [Authorize(Roles = "Admin")]
        [HttpGet(nameof(Report))]
        public async Task<IActionResult> Report([FromQuery] ReportTicketsQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToIActionResult();
        }

        [Authorize]
        [HttpGet("validate-exit-by-vehicle-number")]
        public async Task<IActionResult> ValidateExitByVehicleNumber(
           [FromQuery] string vehicleNumber,
           CancellationToken cancellationToken)
        {
            var result = await sender.Send(
                new ValidateExitByVehicleNumberQuery(vehicleNumber),
                cancellationToken);

            return result.ToIActionResult();
        }

        [Authorize]
        [HttpPost("validate-exit-by-text")]
        public async Task<IActionResult> ValidateExitByText(
        [FromBody] ValidateExitByTextCommand command,
        CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return result.ToIActionResult();
        }

        [Permission("GetTickets")]
        [HttpGet("search")]
        public async Task<IActionResult> Search(
          [FromQuery] SearchTicketQuery query,
          CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToIActionResult(cancellationToken);
        }

        [Permission("CollectTickets")]
        [HttpGet("uncollected-enter-tickets")]
        public async Task<IActionResult> GetUncollectedEnterTickets(
          CancellationToken cancellationToken)
        {
            var result = await sender.Send(
                new GetUncollectedEnterTicketsQuery(),
                cancellationToken);

            return result.ToIActionResult(cancellationToken);
        }

        [Permission("CollectTickets")]
        [HttpPost("collect-enter-tickets")]
        public async Task<IActionResult> CollectEnterTickets(
           CancellationToken cancellationToken)
        {
            var result = await sender.Send(
                new CollectEnterTicketsCommand(),
                cancellationToken);

            return result.ToIActionResult(cancellationToken);
        }

        [Permission("GetTickets")]
        [HttpGet("GetDetails")]
        public async Task<IActionResult> GetDetails(
            [FromQuery] GetTicketDetailsQuery query,
            CancellationToken cancellationToken)
        {
            if (!User.IsInRole("Admin") || !User.GetPermissions().Contains("ViewMembershipFinance"))
            {
                if (!Guid.TryParse(User.FindFirst(JwtClaimTypesCustom.GateId)?.Value, out var gate) ||
                    gate == Guid.Empty || query.GateId.HasValue && query.GateId != gate)
                    return Forbid();
                query.GateId = gate;
            }
            var result = await sender.Send(query, cancellationToken);
            return result.ToIActionResult(cancellationToken);
        }
    }
}
