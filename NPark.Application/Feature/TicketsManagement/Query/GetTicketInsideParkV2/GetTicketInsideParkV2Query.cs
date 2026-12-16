using System.Data;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.SharedDto;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Services;
using NPark.Application.Specifications;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Shared;

namespace NPark.Application.Feature.TicketsManagement.Query.GetTicketInsideParkV2;

public sealed record GetTicketInsideParkV2Query : IQuery<Pagination<ActiveTicketDto>>
{
    public string? SearchText { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 25;
}

public sealed record ActiveTicketDto(Guid TicketId, string TicketNumber, string? VehicleNumber, string? CardNumber,
    DateTime StartDate, DateTime? EntryConfirmedAtUtc, DateOnly ValidExitDate, Guid EntryGateId, int EntryGateNumber,
    bool IsSubscriber, string? PricingMode, decimal BasePrice, bool BasePriceCalculated, string BasePaymentStatus,
    decimal SanctionAmount, decimal PaidSanctionAmount, string LifecycleStatus);

internal sealed class GetTicketInsideParkV2QueryHandler(IDbContextProvider provider, IUnitOfWork unit,
    OperationalGateAccess access) : IQueryHandler<GetTicketInsideParkV2Query, Pagination<ActiveTicketDto>>
{
    public async Task<Result<Pagination<ActiveTicketDto>>> Handle(GetTicketInsideParkV2Query request, CancellationToken ct)
    {
        var search = request.SearchText?.Trim();
        var offset = (request.PageNumber - 1L) * request.PageSize;
        if (search?.Length > 200 || request.PageNumber < 1 || request.PageSize is < 1 or > 100 || offset > int.MaxValue)
            return Result<Pagination<ActiveTicketDto>>.Fail(Error.Validation("ActiveTickets.Invalid",
                "Supply a valid page, page size from 1 to 100 and up to 200 search characters."));

        await using var read = await unit.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await access.CurrentAsync(GatePurpose.Exit, ct) is not { Gate: var gate })
            return Result<Pagination<ActiveTicketDto>>.Fail(OperationalGateAccess.Denied);

        var db = provider.Context;
        var query = db.Set<Ticket>().AsNoTracking().Where(t =>
            t.ParkingGate.ParkingSystemConfigurationId == gate.ParkingSystemConfigurationId &&
            t.EndDate == null && t.EntryConfirmationStatus != EntryConfirmationStatus.Pending &&
            !db.Set<TicketArchive>().Any(a => a.Id == t.Id) &&
            !db.Set<GateOperation>().Any(o => o.Type == GateOperationType.Exit &&
                o.Status == GateOperationStatus.Acknowledged && o.TicketIdSnapshot == t.Id));
        if (!string.IsNullOrEmpty(search))
        {
            var key = VehicleNumberNormalizer.NormalizeForComparison(search);
            query = query.Where(t => key != "" && VehicleNumberComparison.NormalizeStoredValue(t.VehicleNumber)!.Contains(key) ||
                t.IsSubscriber && t.CardNumber != null && t.CardNumber.Contains(search));
        }

        var total = await query.CountAsync(ct);
        var page = await query.OrderByDescending(t => t.StartDate).ThenBy(t => t.Id)
            .Skip((int)offset).Take(request.PageSize).Select(t => new
            {
                t.Id, t.UniqueCode, t.VehicleNumber, t.CardNumber, t.StartDate, t.EntryConfirmedAtUtc, t.ValidExitDate,
                t.GateId, t.ParkingGate.GateNumber, t.IsSubscriber, t.PricingModeSnapshot, t.Price, t.BasePriceCalculated,
                t.BasePaymentStatus, t.ExceedPrice,
                Paid = db.Set<TicketExceedTransaction>().Where(s => s.TicketIdSnapshot == t.Id &&
                    s.PaymentStatus != SanctionPaymentStatus.Assessed && s.ExceedAmount > 0).Sum(s => s.ExceedAmount)
            }).ToListAsync(ct);
        await read.CommitAsync(ct);
        var data = page.Select(t => new ActiveTicketDto(t.Id, t.UniqueCode, t.VehicleNumber, t.CardNumber, t.StartDate,
            t.EntryConfirmedAtUtc is DateTime utc ? DateTime.SpecifyKind(utc, DateTimeKind.Utc) : null,
            t.ValidExitDate, t.GateId, t.GateNumber, t.IsSubscriber, t.PricingModeSnapshot?.ToString(), t.Price,
            t.BasePriceCalculated, t.BasePaymentStatus.ToString(), t.ExceedPrice, Math.Min(t.Paid, t.ExceedPrice), "Active")).ToArray();
        return Result<Pagination<ActiveTicketDto>>.Ok(new(request.PageNumber, request.PageSize, total, data));
    }
}
