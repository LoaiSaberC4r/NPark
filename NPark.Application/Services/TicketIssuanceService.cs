using BuildingBlock.Application.Abstraction.QrCode;
using NPark.Application.Abstraction.Security;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Application.Shared.Dto;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Services;

public sealed class TicketIssuanceService(IQRCodeService qr, IByteVerificationService verification)
{
    internal AddTicketCommandResponse AddPrintableTicket(AddTicketCommandResponse response, PendingEntryRequest entry)
    {
        var subscriber = entry.SubscriberId.HasValue;
        var code = subscriber ? Convert.ToHexString(entry.UniqueGuidPart) : Convert.ToHexString(
            [.. entry.UniqueGuidPart, verification.GenerateComplexByte5FromGuid(entry.UniqueGuidPart)]);
        return response with
        {
            TicketIssued = true,
            TicketId = entry.TicketId,
            CreatedAt = entry.StartDate,
            ValidExitDate = DateOnly.FromDateTime(entry.StartDate),
            EntryConfirmationStatus = nameof(EntryConfirmationStatus.Confirmed),
            Price = entry.BaseAmount,
            IsCashierCollected = subscriber || entry.PaymentConfirmedAtUtc.HasValue,
            TicketInfo = code,
            QrCode = subscriber ? [] : qr.GenerateQRCodeFromText(code)
        };
    }

    internal static TicketAddedNotification TicketAdded(Ticket ticket, ParkingGate gate, bool automatic, Guid? entryId) => new()
    {
        TicketId = ticket.Id,
        EntryRequestId = entryId,
        GateId = ticket.GateId,
        StartDate = ticket.StartDate,
        Price = ticket.Price,
        IsSubscriber = ticket.IsSubscriber,
        VehicleNumber = ticket.VehicleNumber,
        GateNumber = $"{ErrorMessage.EntranceGate} {gate.GateNumber}",
        IsAutomatic = automatic
    };
}
