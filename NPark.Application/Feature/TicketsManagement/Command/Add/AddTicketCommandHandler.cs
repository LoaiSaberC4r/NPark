using System.Security.Cryptography;
using System.Text.Json;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Media;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.FileNames;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.TicketsManagement.Command.Add;

internal sealed class AddTicketCommandHandler(EntryRequestReader entries, ISender sender, IMediaService media,
    IServiceScopeFactory scopes, ParkingBusinessClock clock, ILogger<AddTicketCommandHandler> logger)
    : ICommandHandler<AddTicketCommand, AddTicketCommandResponse>
{
    public async Task<Result<AddTicketCommandResponse>> Handle(AddTicketCommand request, CancellationToken ct)
    {
        if (entries.Actor() is not { } actor)
            return Result<AddTicketCommandResponse>.Fail(EntryRequestReader.Error("EntryActorRequired", ErrorType.Security));

        var startedAt = clock.UtcNow;
        var uploads = (request.TicketsImages ?? []).Select(file => (File: file, Scanner: false)).ToList();
        if (request.ScannerPhoto is { } scan)
            uploads.Add((scan, true));
        var identities = new List<string>(uploads.Count);
        foreach (var (file, _) in uploads)
        {
            await using var content = file.OpenReadStream();
            var header = new byte[12];
            if (file.Length < header.Length || await content.ReadAtLeastAsync(header, header.Length, false, ct) != header.Length ||
                !ValidImage(Path.GetExtension(file.FileName), header))
                return Result<AddTicketCommandResponse>.Fail(EntryRequestReader.Error("EntryInvalidImage", ErrorType.Validation));
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(header);
            var buffer = new byte[81920];
            int read;
            while ((read = await content.ReadAsync(buffer, ct)) > 0)
                hash.AppendData(buffer, 0, read);
            identities.Add(Convert.ToHexString(hash.GetHashAndReset()));
        }

        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            request.IsSubscriber, request.VehicleNumber, request.CardNumber, request.PricingSchemaId,
            HasScannerPhoto = request.ScannerPhoto != null,
            Files = uploads.Select((upload, index) => new { upload.File.FileName, Digest = identities[index] })
        })));
        // Keep the original hash byte-for-byte for in-flight legacy requests.
        if (request.RequireExpectedAmount || request.ExpectedBasePrice.HasValue)
            fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                fingerprint, request.RequireExpectedAmount,
                Amount = request.ExpectedBasePrice?.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)
            })));
        if (await entries.FindReplayAsync(request.ClientRequestId, ct) is { } replay)
            return await ReplayAsync(replay);

        var paths = new List<StagedEntryImage>(uploads.Count);
        var preserveUncertainFiles = false;
        try
        {
            foreach (var (file, scanner) in uploads)
            {
                ct.ThrowIfCancellationRequested();
                paths.Add(new(await media.SaveAsync(file, FileNames.TicketAttachments), scanner));
            }

            preserveUncertainFiles = true;
            var result = await sender.Send(new PrepareManualEntry(request.ClientRequestId, actor, fingerprint, startedAt,
                request.IsSubscriber, request.VehicleNumber, request.CardNumber, request.PricingSchemaId, paths,
                request.RequireExpectedAmount, request.ExpectedBasePrice), ct);
            preserveUncertainFiles = result.IsFailure && result.Errors.Any(e => e.Type is ErrorType.Infrastructure or ErrorType.Unknown);
            if (result.IsSuccess)
                return await entries.ReadAsync(result.Value, actor, ct);
            if (await entries.FindReplayAsync(request.ClientRequestId, ct) is { } winner)
                return await ReplayAsync(winner);
            return Result<AddTicketCommandResponse>.Fail(result.Errors);
        }
        finally
        {
            if (!preserveUncertainFiles && paths.Count != 0)
                await CleanupFilesAsync(paths);
        }

        Task<Result<AddTicketCommandResponse>> ReplayAsync(PendingEntryRequest entry) =>
            EntryRequestReader.IsReplay(entry, actor, fingerprint) ? entries.ReadAsync(entry.Id, actor, ct) :
            Task.FromResult(Result<AddTicketCommandResponse>.Fail(EntryRequestReader.Error("EntryClientRequestConflict")));
    }

    private async Task CleanupFilesAsync(List<StagedEntryImage> paths)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            foreach (var file in paths)
            {
                if (!await db.AnyWithSpecAsync(new Matching<PendingEntryAttachment>(x => x.Path == file.Path), timeout.Token) &&
                    !await db.AnyWithSpecAsync(new Matching<TicketAttachment>(x => x.FilePath == file.Path), timeout.Token) &&
                    !await db.AnyWithSpecAsync(new Matching<TicketArchiveAttachment>(x => x.FilePath == file.Path), timeout.Token))
                    media.RemoveFromFolder(file.Path, FileNames.TicketAttachments);
            }
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "Could not verify entry attachment ownership or remove unclaimed files");
        }
    }

    private static bool ValidImage(string extension, ReadOnlySpan<byte> header) => extension.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => header.StartsWith<byte>([0xff, 0xd8, 0xff]),
        ".png" => header.StartsWith<byte>([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
        ".webp" => header.StartsWith("RIFF"u8) && header[8..].SequenceEqual("WEBP"u8),
        ".gif" => header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8),
        ".bmp" => header.StartsWith("BM"u8),
        ".tif" or ".tiff" => header.StartsWith<byte>([0x49, 0x49, 0x2a, 0]) || header.StartsWith<byte>([0x4d, 0x4d, 0, 0x2a]),
        _ => false
    };
}

internal sealed record StagedEntryImage(string Path, bool IsScanner);
