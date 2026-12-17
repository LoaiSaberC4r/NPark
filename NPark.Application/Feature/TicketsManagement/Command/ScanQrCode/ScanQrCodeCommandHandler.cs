using NPark.Application.Services;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Abstraction.Security;
using NPark.Application.Feature.TicketsManagement.Query.GetExitTicketForAdmin;
using NPark.Domain.Entities;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.TicketsManagement.Command.ScanQrCode
{
    internal sealed class ScanQrCodeCommandHandler
        (IByteVerificationService _byteVerificationService,
            IUnitOfWork db, OperationalGateAccess access, ITicketExitEligibilityService eligibility)
        : ICommandHandler<ScanQrCodeCommand, GetExitTicketForAdminQueryResponse>
    {
        public async Task<Result<GetExitTicketForAdminQueryResponse>> Handle(ScanQrCodeCommand request, CancellationToken cancellationToken)
        {
            if (await access.CurrentAsync(GatePurpose.Exit, cancellationToken) is not { Gate: var gate })
                return Result<GetExitTicketForAdminQueryResponse>.Fail(OperationalGateAccess.Denied);
            // ---------------------------
            // 1) Decode & validate QR code
            // ---------------------------
            byte[] bytes;
            try
            {
                bytes = _byteVerificationService.DecodeBase64ToBytes(request.QrCode);
            }
            catch (FormatException)
            {
                return Result<GetExitTicketForAdminQueryResponse>.Fail(
                    new Error(
                        Code: "QrCode.InvalidFormat",
                        Message: ErrorMessage.QrInvalid,
                        Type: ErrorType.Validation));
            }

            if (bytes is null || bytes.Length < 5)
            {
                return Result<GetExitTicketForAdminQueryResponse>.Fail(
                    new Error(
                        Code: "QrCode.InvalidBytes",
                        Message: ErrorMessage.QrInvalid,
                        Type: ErrorType.Validation));
            }

            if (!_byteVerificationService.VerifyByte5(bytes))
            {
                return Result<GetExitTicketForAdminQueryResponse>.Fail(
                    new Error(
                        Code: "QrCode.InvalidChecksum",
                        Message: ErrorMessage.QrInvalid,
                        Type: ErrorType.Validation));
            }
            // ---------------------------
            // 2) Retrieve Ticket
            // Unique part = first 4 bytes of QR
            // ---------------------------
            var code = Convert.ToHexString(bytes.AsSpan(0, 4));
            var matches = await db.ListWithSpecAsync(new Matching<Ticket>(t => t.UniqueCode == code &&
                t.ParkingGate.ParkingSystemConfigurationId == gate.ParkingSystemConfigurationId, 2), cancellationToken);
            if (matches.Count > 1)
                return Result<GetExitTicketForAdminQueryResponse>.Fail(TicketExitEligibilityService.AsError("AmbiguousTicket"));
            var ticketEntity = matches.SingleOrDefault();
            if (ticketEntity is null)
            {
                return Result<GetExitTicketForAdminQueryResponse>.Fail(
                    new Error(
                        Code: "Ticket.NotFound",
                        Message: ErrorMessage.Ticket_NotFound,
                        Type: ErrorType.NotFound));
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
