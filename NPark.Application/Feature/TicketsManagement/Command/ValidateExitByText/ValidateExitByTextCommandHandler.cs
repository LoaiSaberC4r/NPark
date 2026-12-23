using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.TicketsManagement.Command.ValidateExitByText
{
    internal sealed class ValidateExitByTextCommandHandler(ITicketQrResolver resolver, IUnitOfWork db,
        ITicketExitEligibilityService eligibility, OperationalGateAccess access)
        : ICommandHandler<ValidateExitByTextCommand, ValidateExitByTextCommandResponse>
    {
        public async Task<Result<ValidateExitByTextCommandResponse>> Handle(ValidateExitByTextCommand request, CancellationToken ct)
        {
            var gate = request.MqttGateId is Guid trustedGate
                ? await db.Repository<ParkingGate>().GetByIdAsync(trustedGate, ct)
                : (await access.CurrentAsync(GatePurpose.Exit, ct))?.Gate;
            if (gate?.GateType != NPark.Domain.Enums.GateType.Exit)
                return Result<ValidateExitByTextCommandResponse>.Fail(OperationalGateAccess.Denied);
            var parking = gate.ParkingSystemConfigurationId;
            var text = NormalizeInputText(request.Text);
            if (string.IsNullOrWhiteSpace(text))
                return Result<ValidateExitByTextCommandResponse>.Fail(new Error("ExitValidation.TextRequired",
                    ErrorMessage.QrCode_Require, ErrorType.Validation));

            var response = new ValidateExitByTextCommandResponse { InputText = text };
            Ticket? ticket = null;
            var match = "QrCode";
            var input = request.Text.Trim().Trim('"');
            var bytes = TryReadQr(input, text, out var hex);
            if (bytes != null)
            {
                if (!hex)
                    response = response with { InputText = input };
                var resolved = await resolver.ResolveAsync(bytes, parking, ct);
                ticket = resolved.Ticket;
                match = hex ? "QrCodeHex" : "QrCode";
                if (resolved.Archive is { } archive)
                    return Result<ValidateExitByTextCommandResponse>.Ok(response with
                        { ReasonCode = "TicketArchived", TicketId = archive.Id, EndDate = archive.EndDate });
                if (resolved.Failure is { } failure && (bytes.Length == DispenserV2QrCodec.Length ||
                    request.MqttGateId.HasValue || failure == "AmbiguousTicket"))
                    return Result<ValidateExitByTextCommandResponse>.Ok(response with { ReasonCode = failure });
            }

            if (ticket is null && !request.MqttGateId.HasValue)
            {
                var cardText = request.Text.Trim().Trim('"');
                var candidates = await db.ListWithSpecAsync(new TicketByCardNumberSpecification(parking, cardText, text), ct);
                match = "CardNumber";
                if (candidates.Count == 0)
                {
                    candidates = await db.ListWithSpecAsync(new TicketByVehicleNumberSpecification(parking, request.Text), ct);
                    match = "VehicleNumber";
                }
                if (candidates.Count > 1)
                    return Result<ValidateExitByTextCommandResponse>.Ok(response with { ReasonCode = "AmbiguousTicket" });
                ticket = candidates.SingleOrDefault();
            }
            if (ticket is null)
                return Result<ValidateExitByTextCommandResponse>.Ok(response);

            var assessment = await eligibility.EvaluateAsync(ticket, gate.Id, ct);
            return Result<ValidateExitByTextCommandResponse>.Ok(response with
            {
                MatchType = match,
                TicketId = ticket.Id,
                TicketNumber = ticket.UniqueCode,
                CardNumber = ticket.CardNumber,
                VehicleNumber = ticket.VehicleNumber,
                StartDate = ticket.StartDate,
                EndDate = ticket.EndDate,
                IsValidForExit = assessment.IsValidForExit,
                ReasonCode = assessment.ReasonCode,
                Eligibility = assessment
            });
        }

        private static byte[]? TryReadQr(string input, string normalized, out bool hex)
        {
            hex = true;
            if (input.Length == 26 && input.AsSpan(10, 2).SequenceEqual("02") && input.All(char.IsAsciiHexDigitUpper))
                return Convert.FromHexString(input);
            if (normalized.Length == 10 && normalized.All(char.IsAsciiHexDigit))
                return Convert.FromHexString(normalized);

            // Base64 is case-sensitive. Do not run it through the plate/hex normalizer.
            hex = false;
            Span<byte> buffer = stackalloc byte[DispenserV2QrCodec.Length];
            if (input.Length is not (8 or 16 or 20) || !Convert.TryFromBase64String(input, buffer, out var length))
                return null;
            if (length == 5 || length == DispenserV2QrCodec.Length && buffer[5] == 2)
                return buffer[..length].ToArray();
            // Historical reader wrapper, with exactly one legacy QR inside.
            if (length == 12 && buffer[..2].SequenceEqual(new byte[] { 0, 0xB7 }) &&
                buffer[7..12].SequenceEqual(new byte[] { 0x85, 0xBB, 0xE5, 0xEB, 0 }))
                return buffer[2..7].ToArray();
            return null;
        }

        private static string NormalizeInputText(string? input)
        {
            return (input ?? string.Empty)
                .Trim()
                .Trim('"')
                .Replace("{", string.Empty)
                .Replace("}", string.Empty)
                .Replace(" ", string.Empty)
                .Replace("-", string.Empty)
                .Replace(":", string.Empty)
                .Replace("\r", string.Empty)
                .Replace("\n", string.Empty)
                .Replace("0x", string.Empty, StringComparison.OrdinalIgnoreCase)
                .ToUpperInvariant();
        }
    }
}
