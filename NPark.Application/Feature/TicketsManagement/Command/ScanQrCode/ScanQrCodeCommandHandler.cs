using NPark.Application.Services;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using NPark.Application.Feature.TicketsManagement.Query.GetExitTicketForAdmin;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.TicketsManagement.Command.ScanQrCode
{
    internal sealed class ScanQrCodeCommandHandler
        (ITicketQrResolver resolver, OperationalGateAccess access, ITicketExitEligibilityService eligibility)
        : ICommandHandler<ScanQrCodeCommand, GetExitTicketForAdminQueryResponse>
    {
        public async Task<Result<GetExitTicketForAdminQueryResponse>> Handle(ScanQrCodeCommand request, CancellationToken cancellationToken)
        {
            if (await access.CurrentAsync(GatePurpose.Exit, cancellationToken) is not { Gate: var gate })
                return Result<GetExitTicketForAdminQueryResponse>.Fail(OperationalGateAccess.Denied);
            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(request.QrCode);
            }
            catch (FormatException)
            {
                return Result<GetExitTicketForAdminQueryResponse>.Fail(
                    new Error("QrCode.InvalidFormat", ErrorMessage.QrInvalid, ErrorType.Validation));
            }

            var match = await resolver.ResolveAsync(bytes, gate.ParkingSystemConfigurationId, cancellationToken);
            if (match.Ticket is not { } ticketEntity)
            {
                var error = match.Failure switch
                {
                    "TicketNotFound" or "TicketArchived" when bytes.Length == 5 =>
                        new Error("Ticket.NotFound", ErrorMessage.Ticket_NotFound, ErrorType.NotFound),
                    "TicketNotFound" => TicketExitEligibilityService.AsError("TicketNotFound"),
                    "QrCode.InvalidBytes" or "QrCode.InvalidChecksum" =>
                        new Error(match.Failure, ErrorMessage.QrInvalid, ErrorType.Validation),
                    _ => TicketExitEligibilityService.AsError(match.Failure!)
                };
                return Result<GetExitTicketForAdminQueryResponse>.Fail(error);
            }
            var response = new GetExitTicketForAdminQueryResponse
            {
                Id = ticketEntity.Id,
                Eligibility = await eligibility.EvaluateAsync(ticketEntity, gate.Id, cancellationToken),
                Price = ticketEntity.Price,
                StartDate = ticketEntity.StartDate,
                isCollectedByCashier = ticketEntity.IsCashierCollected,
                TicketNumber = BitConverter.ToString(ticketEntity.UniqueGuidPart).Replace("-", ""),
                TicketInfo = ticketEntity.VehicleNumber
            };
            return Result<GetExitTicketForAdminQueryResponse>.Ok(response);
        }
    }
}
