using BuildingBlock.Api.ControllerTemplate;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using NPark.Api.Attribute;
using NPark.Application.Feature.ParkingMembershipsManagement;
using NPark.Application.Feature.ParkingMembershipsManagement.Command.Add;
using NPark.Application.Feature.ParkingMembershipsManagement.Command.Update;
using NPark.Application.Feature.ParkingMembershipsManagement.Query.CheckMembershipByCardNumber;
using NPark.Application.Feature.ParkingMembershipsManagement.Query.GetActiveMembership;
using NPark.Application.Feature.ParkingMembershipsManagement.Query.GetAll;
using NPark.Application.Feature.ParkingMembershipsManagement.Query.GetInactiveMembership;
using NPark.Application.Feature.ParkingMembershipsManagement.Query.GetMembershipExpireNextSevenDays;
using NPark.Application.Feature.ParkingMembershipsManagement.Query.GetSummaryById;
using NPark.Application.Feature.ParkingMembershipsManagement.Query.MemberShipExist;
using NPark.Application.Feature.ParkingMembershipsManagement.Query.MemberShipExistByVehicleNumber;

namespace NPark.Api.Controllers
{
    [Route("api/[controller]")]
    public class ParkingMembershipsController : ControllerTemplate
    {
        public ParkingMembershipsController(ISender sender) : base(sender)
        {
        }

        [Permission("CreateMemberships")]
        [HttpPost(nameof(Add))]
        public async Task<IActionResult> Add([FromForm] AddParkingMembershipCommand command, CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return result.ToFinanceActionResult();
        }

        [Permission("RenewMemberships")]
        [HttpPost("{id:guid}/Renew")]
        public async Task<IActionResult> Renew(Guid id, [FromBody] RenewalRequest request, CancellationToken ct) =>
            (await sender.Send(new RenewParkingMembershipCommand(id, request), ct)).ToFinanceActionResult(ct);

        [Permission("ReadMembershipHistory")]
        [HttpGet("{id:guid}/History")]
        public async Task<IActionResult> History(Guid id, [FromQuery] MembershipPeriod filter, CancellationToken ct) =>
            (await sender.Send(new GetMembershipHistory(id, filter), ct)).ToFinanceActionResult(ct);

        [Permission("ViewMembershipFinance")]
        [HttpGet("transactions")]
        public async Task<IActionResult> Transactions([FromQuery] PaymentFilter filter, CancellationToken ct) =>
            (await sender.Send(new GetMembershipPayments(filter), ct)).ToFinanceActionResult(ct);

        [Authorize(Roles = "Supervisor"), Permission("SettleMemberships")]
        [HttpGet("settlements/unsettled")]
        public async Task<IActionResult> Unsettled([FromQuery] PaymentFilter filter, CancellationToken ct) =>
            (await sender.Send(new GetMembershipPayments(filter, UnsettledOnly: true), ct)).ToFinanceActionResult(ct);

        [Authorize(Roles = "Supervisor"), Permission("SettleMemberships")]
        [HttpPost("settlements/preview")]
        public async Task<IActionResult> Preview([FromBody] PreviewMembershipSettlement request, CancellationToken ct) =>
            (await sender.Send(request, ct)).ToFinanceActionResult(ct);

        [Authorize(Roles = "Supervisor"), Permission("SettleMemberships")]
        [HttpPost("settlements")]
        public async Task<IActionResult> Settle([FromBody] ConfirmMembershipSettlement request, CancellationToken ct) =>
            (await sender.Send(request, ct)).ToFinanceActionResult(ct);

        [Authorize(Roles = "Supervisor"), Permission("SettleMemberships")]
        [HttpGet("settlements")]
        public async Task<IActionResult> Settlements([FromQuery] SettlementFilter filter, CancellationToken ct) =>
            (await sender.Send(new GetMembershipSettlements(filter), ct)).ToFinanceActionResult(ct);

        [Authorize(Roles = "Supervisor"), Permission("SettleMemberships")]
        [HttpGet("settlements/{id:guid}")]
        public async Task<IActionResult> Settlement(Guid id, CancellationToken ct) =>
            (await sender.Send(new GetMembershipSettlement(id), ct)).ToFinanceActionResult(ct);

        [Permission("ReadMemberships")]
        [HttpGet(nameof(GetAll))]
        public async Task<IActionResult> GetAll([FromQuery] GetAllParkingMembershipQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToPricingActionResult(cancellationToken);
        }

        [Permission("ReadMemberships")]
        [HttpGet(nameof(GetCardSummary))]
        public async Task<IActionResult> GetCardSummary([FromQuery] GetCardSummaryByIdQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToFinanceActionResult();
        }

        [Permission("ReadMemberships")]
        [HttpGet(nameof(GetActiveMembership))]
        public async Task<IActionResult> GetActiveMembership([FromQuery] GetActiveMembershipQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToPricingActionResult(cancellationToken);
        }

        [Permission("ReadMemberships")]
        [HttpGet(nameof(GetInactiveMembership))]
        public async Task<IActionResult> GetInactiveMembership([FromQuery] GetInactiveMembershipQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToPricingActionResult(cancellationToken);
        }

        [Permission("ReadMemberships")]
        [HttpGet(nameof(GetMembershipExpireNextSevenDays))]
        public async Task<IActionResult> GetMembershipExpireNextSevenDays([FromQuery] GetMembershipExpireNextSevenDaysQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToPricingActionResult(cancellationToken);
        }

        [Permission("UpdateMemberships")]
        [HttpPut]
        public async Task<IActionResult> Update([FromForm] UpdateParkingMembershipCommand command, CancellationToken cancellationToken)
        {
            var result = await sender.Send(command, cancellationToken);
            return result.ToFinanceActionResult();
        }

        [HttpGet(nameof(IsMemberShip))]
        public async Task<IActionResult> IsMemberShip([FromQuery] MemberShipExistByVehicleNumberQuery query, CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToFinanceActionResult();
        }

        [HttpGet("check-by-card-number")]
        public async Task<IActionResult> CheckByCardNumber(
          [FromQuery] string cardNumber,
          CancellationToken cancellationToken)
        {
            var result = await sender.Send(
                new CheckMembershipByCardNumberQuery(cardNumber),
                cancellationToken);

            return result.ToFinanceActionResult(cancellationToken);
        }

        [HttpGet("membership-exists")]
        public async Task<IActionResult> MemberShipExist(
    [FromQuery] MemberShipExistQuery query,
    CancellationToken cancellationToken)
        {
            var result = await sender.Send(query, cancellationToken);
            return result.ToFinanceActionResult(cancellationToken);
        }
    }
}