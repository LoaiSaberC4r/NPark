using BuildingBlock.Api;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NPark.Api.Attribute;
using NPark.Application.Feature.ParkingMembershipsManagement;
using NPark.Application.Feature.Reports.Query.GetEntranceCashierTicketsReport;
using NPark.Application.Feature.Reports.Query.GetSupervisorCollectionReport;
using NPark.Application.Feature.Reports.Query.GetSupervisorCollectionsReport;

namespace NPark.Api.Controllers
{
    [ApiController]
    [Route("api/reports")]
    [Authorize]
    public sealed class ReportsController : ControllerBase
    {
        private readonly ISender _sender;

        public ReportsController(ISender sender)
        {
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        }

        [Permission("ViewMembershipFinance")]
        [HttpGet("membership-revenue")]
        public async Task<IActionResult> MembershipRevenue([FromQuery] PaymentFilter filter, CancellationToken ct) =>
            (await _sender.Send(new GetMembershipPayments(filter), ct)).ToIActionResult(ct);

        [Permission("ViewMembershipFinance")]
        [HttpGet("membership-employees/{id:guid}/collections")]
        public async Task<IActionResult> MembershipCollections(Guid id, [FromQuery] PaymentFilter filter, CancellationToken ct) =>
            (await _sender.Send(new GetMembershipPayments(filter with { EmployeeUserId = id }), ct)).ToIActionResult(ct);

        [Permission("ViewMembershipFinance")]
        [HttpGet("membership-supervisors/{id:guid}/settlements")]
        public async Task<IActionResult> MembershipSettlements(Guid id, [FromQuery] SettlementFilter filter, CancellationToken ct) =>
            (await _sender.Send(new GetMembershipSettlements(filter with { SupervisorUserId = id }, FinancialReport: true), ct))
                .ToIActionResult(ct);

        [Permission("ViewMembershipFinance")]
        [HttpGet("membership-history")]
        public async Task<IActionResult> MembershipHistory([FromQuery] MembershipPeriod filter, CancellationToken ct) =>
            (await _sender.Send(new GetMembershipHistory(null, filter), ct)).ToIActionResult(ct);

        [HttpGet("entrance-cashiers/{userId:guid}/tickets")]
        public async Task<IActionResult> GetEntranceCashierTicketsReport(
            [FromRoute] Guid userId,
            [FromQuery] DateTime from,
            [FromQuery] DateTime to,
            CancellationToken cancellationToken)
        {
            var query = new GetEntranceCashierTicketsReportQuery
            {
                UserId = userId,
                From = from,
                To = to
            };

            var result = await _sender.Send(query, cancellationToken);

            return result.ToIActionResult(cancellationToken);
        }

        [HttpGet("supervisors/{supervisorId:guid}/collections")]
        public async Task<IActionResult> GetSupervisorCollectionsReport(
           [FromRoute] Guid supervisorId,
           [FromQuery] DateTime from,
           [FromQuery] DateTime to,
           CancellationToken cancellationToken)
        {
            var query = new GetSupervisorCollectionsReportQuery
            {
                SupervisorId = supervisorId,
                From = from,
                To = to
            };

            var result = await _sender.Send(query, cancellationToken);

            return result.ToIActionResult(cancellationToken);
        }

        [HttpGet("supervisors/{supervisorId:guid}/collection-report")]
        public async Task<IActionResult> GetSupervisorCollectionReport(
          [FromRoute] Guid supervisorId,
          [FromQuery] DateTime fromDate,
          [FromQuery] DateTime toDate,
          CancellationToken cancellationToken)
        {
            var query = new GetSupervisorCollectionReportQuery
            {
                SupervisorId = supervisorId,
                FromDate = fromDate,
                ToDate = toDate
            };

            var result = await _sender.Send(query, cancellationToken);

            return result.ToIActionResult(cancellationToken);
        }
    }
}