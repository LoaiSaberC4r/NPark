using NPark.Application.Services;
using NPark.Application.Feature.ParkingMembershipsManagement;
using NPark.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Services
{
    public interface IDashboardService
    {
        Task<DashboardDto> GetDashboardAsync(
            DateOnly? from = null,
            DateOnly? to = null,
            CancellationToken cancellationToken = default);
    }

    public sealed class DashboardService : IDashboardService
    {
        private readonly NParkDBContext _context;

        private readonly ParkingBusinessClock _clock;

        public DashboardService(NParkDBContext context, ParkingBusinessClock clock)
        {
            _clock = clock;
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<DashboardDto> GetDashboardAsync(
            DateOnly? from = null,
            DateOnly? to = null,
            CancellationToken cancellationToken = default)
        {
            var today = _clock.BusinessDate;

            var fromDate = from ?? today;
            var toDate = to ?? fromDate;

            if (toDate < fromDate)
            {
                throw new ArgumentException("To date must be greater than or equal to From date.");
            }

            var start = fromDate.ToDateTime(TimeOnly.MinValue);
            var end = toDate.ToDateTime(TimeOnly.MinValue).AddDays(1);

            // =========================================================
            // 1) BASE QUERIES
            // =========================================================
            var liveTicketsQuery = _context.Set<Ticket>().AsNoTracking();
            var archivedTicketsQuery = _context.Set<TicketArchive>().AsNoTracking();
            var ticketExceedTransactionsQuery = _context.Set<TicketExceedTransaction>().AsNoTracking();

            var successfulExitsPendingArchive = _context.Set<GateOperation>().AsNoTracking()
                .Where(o => o.Type == GateOperationType.Exit && o.Status == GateOperationStatus.Acknowledged);
            var operationalInside = liveTicketsQuery.Where(t => t.EndDate == null &&
                t.EntryConfirmationStatus != EntryConfirmationStatus.Pending &&
                !successfulExitsPendingArchive.Any(o => o.TicketIdSnapshot == t.Id));
            var utcStart = _clock.StartOfDayUtc(fromDate);
            var utcEnd = _clock.StartOfDayUtc(toDate.AddDays(1));
            var liveEnteredInPeriodQuery = liveTicketsQuery.Where(t =>
                t.EntryConfirmedAtUtc != null ? t.EntryConfirmedAtUtc >= utcStart && t.EntryConfirmedAtUtc < utcEnd :
                t.EntryConfirmationStatus == EntryConfirmationStatus.Legacy && t.StartDate >= start && t.StartDate < end);

            var archivedEnteredInPeriodQuery = archivedTicketsQuery.Where(t =>
                t.EntryConfirmedAtUtc != null ? t.EntryConfirmedAtUtc >= utcStart && t.EntryConfirmedAtUtc < utcEnd :
                t.EntryConfirmationStatus == EntryConfirmationStatus.Legacy && t.StartDate >= start && t.StartDate < end);

            var archivedExitedInPeriodQuery = archivedTicketsQuery
                .Where(t => t.EndDate >= start && t.EndDate < end);

            var ticketsEnteredBeforePeriodAndStillInsideQuery = operationalInside
                .Where(t => t.EntryConfirmedAtUtc != null ? t.EntryConfirmedAtUtc < utcStart : t.StartDate < start);

            var exceedTransactionsInPeriodQuery = ticketExceedTransactionsQuery
                .Where(t => t.PaymentStatus != SanctionPaymentStatus.Assessed &&
                    (t.PaymentConfirmedAtUtc != null ? t.PaymentConfirmedAtUtc >= utcStart && t.PaymentConfirmedAtUtc < utcEnd :
                    t.CreatedAt >= start && t.CreatedAt < end));

            // =========================================================
            // 2) TICKETS COUNTS
            // =========================================================
            var liveEnteredInPeriodCount = await liveEnteredInPeriodQuery
                .CountAsync(cancellationToken);

            var archivedEnteredInPeriodCount = await archivedEnteredInPeriodQuery
                .CountAsync(cancellationToken);

            var ticketEnterInPeriod = liveEnteredInPeriodCount + archivedEnteredInPeriodCount;

            var ticketEnterBeforePeriodButNotExitYet = await ticketsEnteredBeforePeriodAndStillInsideQuery
                .CountAsync(cancellationToken);

            var exitTicketsCount = await archivedExitedInPeriodQuery
                .CountAsync(cancellationToken);

            // =========================================================
            // 3) CURRENT VEHICLES INSIDE + OCCUPANCY
            // =========================================================
            var currentVehiclesInside = await operationalInside
                .CountAsync(cancellationToken);

            var issuedInPeriod = await liveTicketsQuery.CountAsync(t => t.StartDate >= start && t.StartDate < end, cancellationToken)
                + await archivedTicketsQuery.CountAsync(t => t.StartDate >= start && t.StartDate < end, cancellationToken);
            var activeTicketsCount = await liveTicketsQuery.CountAsync(cancellationToken);
            var pendingEntryCount = await liveTicketsQuery.CountAsync(
                t => t.EntryConfirmationStatus == EntryConfirmationStatus.Pending, cancellationToken) +
                await _context.PendingEntryRequests.CountAsync(x => x.ResourcesReserved, cancellationToken);
            var unresolvedExitCount = await _context.Set<GateOperation>().CountAsync(o =>
                o.Type == GateOperationType.Exit && o.ReservedTicketId != null &&
                o.Status != GateOperationStatus.Acknowledged, cancellationToken);
            var awaitingArchiveCount = await successfulExitsPendingArchive.CountAsync(cancellationToken);

            var parkingConfig = await _context.Set<ParkingSystemConfiguration>()
                .AsNoTracking()
                .OrderByDescending(c => c.Id)
                .FirstOrDefaultAsync(cancellationToken);

            var totalParkingSlots = parkingConfig?.AllowedParkingSlots ?? 0;

            decimal occupancyPercentage = 0m;
            int estimatedFreeSlots = 0;

            if (totalParkingSlots > 0)
            {
                occupancyPercentage = (decimal)currentVehiclesInside / totalParkingSlots * 100m;
                estimatedFreeSlots = Math.Max(0, totalParkingSlots - currentVehiclesInside);
            }

            // =========================================================
            // 4) TICKET BASE REVENUE DATASET
            // =========================================================
            var pendingRevenueRows = await (from entry in _context.PendingEntryRequests.AsNoTracking()
                where entry.Status != EntryRequestStatus.Issued && entry.BaseAmount > 0 &&
                    entry.PaymentConfirmedAtUtc >= utcStart && entry.PaymentConfirmedAtUtc < utcEnd
                join collector in _context.Set<User>().AsNoTracking() on entry.SettledBy equals (Guid?)collector.Id into collectors
                from collector in collectors.DefaultIfEmpty()
                select new RevenueRow
                {
                    SourceId = entry.TicketId,
                    IsIssued = false,
                    IsCollected = entry.SettledBy != null,
                    TicketPrice = entry.BaseAmount,
                    CollectedBy = entry.SettledBy,
                    CollectorName = collector == null ? null : collector.Name,
                    CollectedDate = entry.SettledAt
                }).ToListAsync(cancellationToken);

            var revenueLiveRows = await liveTicketsQuery.Where(t => t.IsCashierCollected &&
                (t.BasePaymentConfirmedAtUtc != null ? t.BasePaymentConfirmedAtUtc >= utcStart && t.BasePaymentConfirmedAtUtc < utcEnd :
                t.StartDate >= start && t.StartDate < end))
                .Select(t => new RevenueRow
                {
                    SourceId = t.Id,
                    IsIssued = true,
                    IsCollected = t.IsCollected,
                    IsSubscriber = t.IsSubscriber,
                    TicketPrice = t.Price,
                    CollectedBy = t.CollectedBy,
                    CollectorName = t.UserCollector != null ? t.UserCollector.Name : null,
                    CollectedDate = t.CollectedDate
                })
                .ToListAsync(cancellationToken);

            var revenueArchiveRows = await archivedTicketsQuery.Where(t => t.IsCashierCollected &&
                (t.BasePaymentConfirmedAtUtc != null ? t.BasePaymentConfirmedAtUtc >= utcStart && t.BasePaymentConfirmedAtUtc < utcEnd :
                t.StartDate >= start && t.StartDate < end))
                .Select(t => new RevenueRow
                {
                    SourceId = t.Id,
                    IsIssued = true,
                    IsCollected = t.IsCollected,
                    IsSubscriber = t.IsSubscriber,
                    TicketPrice = t.Price,
                    CollectedBy = t.CollectedBy,
                    CollectorName = t.UserCollector != null ? t.UserCollector.Name : null,
                    CollectedDate = t.CollectedDate
                })
                .ToListAsync(cancellationToken);

            var revenueRows = revenueArchiveRows.Concat(revenueLiveRows).Concat(pendingRevenueRows)
                .DistinctBy(x => x.SourceId)
                .ToList();

            // =========================================================
            // 5) EXCEED TRANSACTIONS DATASET
            // =========================================================
            var exceedRows = await exceedTransactionsInPeriodQuery
                .Select(t => new ExceedTransactionRow
                {
                    Id = t.Id,
                    GateId = t.GateId,
                    ExceedAmount = t.ExceedAmount,
                    IsSubscriber = t.IsSubscriber,
                    IsSupervisorCollected = t.SuperVisorCollectorId.HasValue,
                    SupervisorCollectorId = t.SuperVisorCollectorId,
                    SupervisorCollectorName = t.SuperVisorCollector != null
                        ? t.SuperVisorCollector.Name
                        : null,
                    CreatedAt = t.CreatedAt,
                    SupervisorCollectedAt = t.SuperVisorCollectedAt
                })
                .ToListAsync(cancellationToken);

            // =========================================================
            // 6) REVENUE CALCULATION
            // =========================================================
            var ticketBaseRevenue = revenueRows
                .Sum(x => x.TicketPrice);

            var collectedTicketBaseRevenue = revenueRows
                .Where(x => x.IsCollected)
                .Sum(x => x.TicketPrice);

            var pendingTicketBaseRevenue = revenueRows
                .Where(x => !x.IsCollected)
                .Sum(x => x.TicketPrice);

            var totalExceedRevenue = exceedRows
                .Sum(x => x.ExceedAmount);

            var collectedExceedRevenue = exceedRows
                .Where(x => x.IsSupervisorCollected)
                .Sum(x => x.ExceedAmount);

            var pendingExceedRevenue = exceedRows
                .Where(x => !x.IsSupervisorCollected)
                .Sum(x => x.ExceedAmount);

            var fees = await MembershipTotals.CalculateAsync(_context.Set<MembershipTransaction>().AsNoTracking()
                .Where(x => x.BusinessDate >= fromDate && x.BusinessDate <= toDate), cancellationToken);
            var totalRevenue = ticketBaseRevenue + totalExceedRevenue + fees.TotalMembershipRevenue;

            var collectedRevenue = collectedTicketBaseRevenue + collectedExceedRevenue + fees.SettledMembershipRevenue;

            var pendingRevenue = pendingTicketBaseRevenue + pendingExceedRevenue + fees.UnsettledMembershipRevenue;

            // =========================================================
            // 7) MEMBERSHIP / WALK-IN
            // =========================================================
            var membershipTicketsCount = revenueRows
                .Count(x => x.IsIssued && x.IsSubscriber);

            var walkInTicketsCount = revenueRows
                .Count(x => x.IsIssued && !x.IsSubscriber);

            var membershipTicketBaseRevenue = revenueRows
                .Where(x => x.IsSubscriber)
                .Sum(x => x.TicketPrice);

            var walkInTicketBaseRevenue = revenueRows
                .Where(x => !x.IsSubscriber)
                .Sum(x => x.TicketPrice);

            var membershipExceedRevenue = exceedRows
                .Where(x => x.IsSubscriber)
                .Sum(x => x.ExceedAmount);

            var walkInExceedRevenue = exceedRows
                .Where(x => !x.IsSubscriber)
                .Sum(x => x.ExceedAmount);

            var membershipRelatedRevenue = membershipTicketBaseRevenue + membershipExceedRevenue;

            var walkInRevenue = walkInTicketBaseRevenue + walkInExceedRevenue;

            // =========================================================
            // 8) SUBSCRIPTIONS SNAPSHOT
            // =========================================================
            var now = _clock.LocalNow;

            var subscriptionCount = await _context.Set<ParkingMemberships>()
                .AsNoTracking()
                .CountAsync(cancellationToken);

            var activeSubscriptionCount = await _context.Set<ParkingMemberships>()
                .AsNoTracking()
                .Where(m => m.CreatedAt <= now && m.EndDate > now)
                .CountAsync(cancellationToken);

            var inactiveSubscriptionCount = await _context.Set<ParkingMemberships>()
                .AsNoTracking()
                .Where(m => m.EndDate <= now)
                .CountAsync(cancellationToken);

            var membershipsExpiringNext7Days = await _context.Set<ParkingMemberships>()
                .AsNoTracking()
                .CountAsync(
                    m => m.CreatedAt <= now && m.EndDate > now && m.EndDate <= now.AddDays(7),
                    cancellationToken);

            // =========================================================
            // 9) PARKING DURATION
            // =========================================================
            var exitedDurations = await archivedExitedInPeriodQuery
                .Select(t => EF.Functions.DateDiffMinute(t.StartDate, t.EndDate))
                .ToListAsync(cancellationToken);

            int averageDurationMinutes = 0;
            int maxDurationMinutes = 0;

            if (exitedDurations.Count > 0)
            {
                averageDurationMinutes = (int)Math.Round(exitedDurations.Average());
                maxDurationMinutes = exitedDurations.Max();
            }

            // =========================================================
            // 10) EXCEED METRICS
            // =========================================================
            var exceedTransactionsCount = exceedRows.Count;

            var collectedExceedTransactionsCount = exceedRows
                .Count(x => x.IsSupervisorCollected);

            var pendingExceedTransactionsCount = exceedRows
                .Count(x => !x.IsSupervisorCollected);

            var exceededTicketsCount = exceedTransactionsCount;

            var averageExceedPerTransaction = exceedTransactionsCount > 0
                ? totalExceedRevenue / exceedTransactionsCount
                : 0m;

            var averageExceedPerTicket = exceededTicketsCount > 0
                ? totalExceedRevenue / exceededTicketsCount
                : 0m;

            // =========================================================
            // 11) ENTRY GATES STATS
            // =========================================================
            var entryGateLiveRows = await liveEnteredInPeriodQuery
                .Select(t => new EntryGateRow
                {
                    GateId = t.GateId,
                    Price = t.Price,
                    IsCollected = t.IsCollected,
                    CollectedBy = t.CollectedBy,
                    CollectorName = t.UserCollector != null ? t.UserCollector.Name : null
                })
                .ToListAsync(cancellationToken);

            var entryGateArchiveRows = await archivedEnteredInPeriodQuery
                .Select(t => new EntryGateRow
                {
                    GateId = t.GateId,
                    Price = t.Price,
                    IsCollected = t.IsCollected,
                    CollectedBy = t.CollectedBy,
                    CollectorName = t.UserCollector != null ? t.UserCollector.Name : null
                })
                .ToListAsync(cancellationToken);

            var entryGateRows = entryGateLiveRows
                .Concat(entryGateArchiveRows)
                .ToList();

            var entryGateIds = entryGateRows
                .Select(x => x.GateId)
                .Distinct()
                .ToList();

            var entryGatesLookup = await _context.Set<ParkingGate>()
                .AsNoTracking()
                .Where(g => entryGateIds.Contains(g.Id))
                .ToDictionaryAsync(g => g.Id, cancellationToken);

            var entryGates = entryGateRows
                .GroupBy(x => x.GateId)
                .Select(g =>
                {
                    entryGatesLookup.TryGetValue(g.Key, out var gate);

                    var collectors = g
                        .Where(x =>
                            x.IsCollected &&
                            x.CollectedBy.HasValue &&
                            !string.IsNullOrWhiteSpace(x.CollectorName))
                        .GroupBy(x => new
                        {
                            CollectorId = x.CollectedBy!.Value,
                            x.CollectorName
                        })
                        .Select(cg => new GateCollectorSummaryDto
                        {
                            CollectorId = cg.Key.CollectorId,
                            CollectorName = cg.Key.CollectorName!,
                            TicketsCount = cg.Count(),
                            CollectedAmount = cg.Sum(x => x.Price)
                        })
                        .OrderByDescending(x => x.CollectedAmount)
                        .ThenByDescending(x => x.TicketsCount)
                        .ToList();

                    return new EntryGateSummaryDto
                    {
                        GateId = g.Key,
                        GateNumber = gate?.GateNumber ?? 0,
                        TicketsCount = g.Count(),
                        TotalPrice = g.Sum(x => x.Price),
                        CollectedPrice = g
                            .Where(x => x.IsCollected)
                            .Sum(x => x.Price),
                        PendingPrice = g
                            .Where(x => !x.IsCollected)
                            .Sum(x => x.Price),
                        Collectors = collectors
                    };
                })
                .OrderBy(x => x.GateNumber)
                .ToList();

            // =========================================================
            // 12) EXIT GATES STATS
            // =========================================================
            var exitTrafficRows = await archivedExitedInPeriodQuery
                .Where(t => t.ExitGateId != Guid.Empty)
                .Select(t => new ExitTrafficRow
                {
                    GateId = t.ExitGateId
                })
                .ToListAsync(cancellationToken);

            var exitGateIds = exitTrafficRows
                .Select(x => x.GateId)
                .Concat(exceedRows.Select(x => x.GateId))
                .Distinct()
                .ToList();

            var exitGatesLookup = await _context.Set<ParkingGate>()
                .AsNoTracking()
                .Where(g => exitGateIds.Contains(g.Id))
                .ToDictionaryAsync(g => g.Id, cancellationToken);

            var exitGates = exitGateIds
                .Select(gateId =>
                {
                    exitGatesLookup.TryGetValue(gateId, out var gate);

                    var gateTrafficRows = exitTrafficRows
                        .Where(x => x.GateId == gateId)
                        .ToList();

                    var gateExceedRows = exceedRows
                        .Where(x => x.GateId == gateId)
                        .ToList();

                    var supervisors = gateExceedRows
                        .Where(x =>
                            x.IsSupervisorCollected &&
                            x.SupervisorCollectorId.HasValue &&
                            !string.IsNullOrWhiteSpace(x.SupervisorCollectorName))
                        .GroupBy(x => new
                        {
                            SupervisorId = x.SupervisorCollectorId!.Value,
                            x.SupervisorCollectorName
                        })
                        .Select(sg => new GateSupervisorSummaryDto
                        {
                            SupervisorId = sg.Key.SupervisorId,
                            SupervisorName = sg.Key.SupervisorCollectorName!,
                            TransactionsCount = sg.Count(),
                            CollectedAmount = sg.Sum(x => x.ExceedAmount)
                        })
                        .OrderByDescending(x => x.CollectedAmount)
                        .ThenByDescending(x => x.TransactionsCount)
                        .ToList();

                    return new ExitGateSummaryDto
                    {
                        GateId = gateId,
                        GateNumber = gate?.GateNumber ?? 0,

                        ExitedTicketsCount = gateTrafficRows.Count,

                        ExceedTransactionsCount = gateExceedRows.Count,
                        CollectedExceedTransactionsCount = gateExceedRows
                            .Count(x => x.IsSupervisorCollected),
                        PendingExceedTransactionsCount = gateExceedRows
                            .Count(x => !x.IsSupervisorCollected),

                        TotalExceedAmount = gateExceedRows
                            .Sum(x => x.ExceedAmount),
                        CollectedExceedAmount = gateExceedRows
                            .Where(x => x.IsSupervisorCollected)
                            .Sum(x => x.ExceedAmount),
                        PendingExceedAmount = gateExceedRows
                            .Where(x => !x.IsSupervisorCollected)
                            .Sum(x => x.ExceedAmount),

                        Supervisors = supervisors
                    };
                })
                .OrderBy(x => x.GateNumber)
                .ToList();

            // =========================================================
            // 13) BUSIEST GATE
            // =========================================================
            var busiestGate = entryGates
                .Select(x => new
                {
                    x.GateNumber,
                    TrafficCount = x.TicketsCount
                })
                .Concat(exitGates.Select(x => new
                {
                    x.GateNumber,
                    TrafficCount = x.ExitedTicketsCount
                }))
                .OrderByDescending(x => x.TrafficCount)
                .ThenBy(x => x.GateNumber)
                .FirstOrDefault();

            var busiestGateNumber = busiestGate?.GateNumber ?? 0;
            var busiestGateTicketsCount = busiestGate?.TrafficCount ?? 0;

            // =========================================================
            // 14) TOP TICKET COLLECTOR
            // =========================================================
            var topCollector = revenueRows
                .Where(x =>
                    x.IsCollected &&
                    x.CollectedBy.HasValue &&
                    !string.IsNullOrWhiteSpace(x.CollectorName))
                .GroupBy(x => new
                {
                    x.CollectedBy,
                    x.CollectorName
                })
                .Select(g => new
                {
                    CollectorName = g.Key.CollectorName!,
                    TicketsCount = g.Count(),
                    TotalAmount = g.Sum(x => x.TicketPrice)
                })
                .OrderByDescending(x => x.TotalAmount)
                .ThenByDescending(x => x.TicketsCount)
                .FirstOrDefault();

            var topCollectorName = topCollector?.CollectorName;
            var topCollectorAmount = topCollector?.TotalAmount ?? 0m;
            var topCollectorTicketsCount = topCollector?.TicketsCount ?? 0;

            // =========================================================
            // 15) TOP EXCEED COLLECTOR
            // =========================================================
            var topExceedCollector = exceedRows
                .Where(x =>
                    x.IsSupervisorCollected &&
                    x.SupervisorCollectorId.HasValue &&
                    !string.IsNullOrWhiteSpace(x.SupervisorCollectorName))
                .GroupBy(x => new
                {
                    x.SupervisorCollectorId,
                    x.SupervisorCollectorName
                })
                .Select(g => new
                {
                    CollectorName = g.Key.SupervisorCollectorName!,
                    TransactionsCount = g.Count(),
                    TotalAmount = g.Sum(x => x.ExceedAmount)
                })
                .OrderByDescending(x => x.TotalAmount)
                .ThenByDescending(x => x.TransactionsCount)
                .FirstOrDefault();

            var topExceedCollectorName = topExceedCollector?.CollectorName;
            var topExceedCollectorAmount = topExceedCollector?.TotalAmount ?? 0m;
            var topExceedCollectorTransactionsCount = topExceedCollector?.TransactionsCount ?? 0;

            // =========================================================
            // 16) BUILD DTO
            // =========================================================
            return new DashboardDto
            {
                // Backward compatibility
                Date = fromDate,

                FromDate = fromDate,
                ToDate = toDate,

                // Subscriptions
                SubscriptionCount = subscriptionCount,
                ActiveSubscriptionCount = activeSubscriptionCount,
                InactiveSubscriptionCount = inactiveSubscriptionCount,
                MembershipsExpiringNext7Days = membershipsExpiringNext7Days,

                // Tickets
                TicketEnterToday = ticketEnterInPeriod,
                TicketEnterNotTodayButNotExitYet = ticketEnterBeforePeriodButNotExitYet,
                ExitTicketsCount = exitTicketsCount,

                CurrentVehiclesInside = currentVehiclesInside,
                ActiveTicketsCount = activeTicketsCount,
                TicketsIssuedInPeriod = issuedInPeriod,
                PendingEntryCount = pendingEntryCount,
                UnresolvedExitCount = unresolvedExitCount,
                AcknowledgedExitAwaitingArchiveCount = awaitingArchiveCount,
                OccupancyPercentage = occupancyPercentage,
                EstimatedFreeSlots = estimatedFreeSlots,

                // Revenue
                TotalRevenue = totalRevenue,
                CollectedRevenue = collectedRevenue,
                PendingRevenue = pendingRevenue,

                TicketBaseRevenue = ticketBaseRevenue,
                CollectedTicketBaseRevenue = collectedTicketBaseRevenue,
                PendingTicketBaseRevenue = pendingTicketBaseRevenue,

                // Membership / Walk-in
                MembershipTicketsCount = membershipTicketsCount,
                WalkInTicketsCount = walkInTicketsCount,
                MembershipRelatedRevenue = membershipRelatedRevenue,
                TotalMembershipRevenue = fees.TotalMembershipRevenue,
                NewMembershipRevenue = fees.NewMembershipRevenue,
                MembershipRenewalRevenue = fees.MembershipRenewalRevenue,
                SettledMembershipRevenue = fees.SettledMembershipRevenue,
                UnsettledMembershipRevenue = fees.UnsettledMembershipRevenue,
                NewMembershipTransactionsCount = fees.NewMembershipTransactionsCount,
                RenewalTransactionsCount = fees.RenewalTransactionsCount,
                SettledMembershipTransactionsCount = fees.SettledMembershipTransactionsCount,
                UnsettledMembershipTransactionsCount = fees.UnsettledMembershipTransactionsCount,
                WalkInRevenue = walkInRevenue,

                // Duration
                AverageDurationMinutes = averageDurationMinutes,
                MaxDurationMinutes = maxDurationMinutes,

                // Exceed
                ExceededTicketsCount = exceededTicketsCount,
                ExceedTransactionsCount = exceedTransactionsCount,
                CollectedExceedTransactionsCount = collectedExceedTransactionsCount,
                PendingExceedTransactionsCount = pendingExceedTransactionsCount,

                TotalExceedRevenue = totalExceedRevenue,
                CollectedExceedRevenue = collectedExceedRevenue,
                PendingExceedRevenue = pendingExceedRevenue,

                AverageExceedPerTicket = averageExceedPerTicket,
                AverageExceedPerTransaction = averageExceedPerTransaction,

                // Gates
                BusiestGateNumber = busiestGateNumber,
                BusiestGateTicketsCount = busiestGateTicketsCount,

                EntryGates = entryGates,
                ExitGates = exitGates,

                // Collectors
                TopCollectorName = topCollectorName,
                TopCollectorAmount = topCollectorAmount,
                TopCollectorTicketsCount = topCollectorTicketsCount,

                TopExceedCollectorName = topExceedCollectorName,
                TopExceedCollectorAmount = topExceedCollectorAmount,
                TopExceedCollectorTransactionsCount = topExceedCollectorTransactionsCount
            };
        }

        private sealed class RevenueRow
        {
            public Guid SourceId { get; init; }

            public bool IsIssued { get; init; }

            public bool IsCollected { get; init; }

            public bool IsSubscriber { get; init; }

            public decimal TicketPrice { get; init; }

            public Guid? CollectedBy { get; init; }

            public string? CollectorName { get; init; }

            public DateTime? CollectedDate { get; init; }
        }

        private sealed class EntryGateRow
        {
            public Guid GateId { get; init; }

            public decimal Price { get; init; }

            public bool IsCollected { get; init; }

            public Guid? CollectedBy { get; init; }

            public string? CollectorName { get; init; }
        }

        private sealed class ExitTrafficRow
        {
            public Guid GateId { get; init; }
        }

        private sealed class ExceedTransactionRow
        {
            public Guid Id { get; init; }

            public Guid GateId { get; init; }

            public decimal ExceedAmount { get; init; }

            public bool IsSubscriber { get; init; }

            public bool IsSupervisorCollected { get; init; }

            public Guid? SupervisorCollectorId { get; init; }

            public string? SupervisorCollectorName { get; init; }

            public DateTime CreatedAt { get; init; }

            public DateTime? SupervisorCollectedAt { get; init; }
        }
    }

    public sealed class DashboardDto
    {
        // Backward compatibility with old frontend
        public DateOnly Date { get; init; }

        public DateOnly FromDate { get; init; }

        public DateOnly ToDate { get; init; }

        // -----------------------------
        // Subscriptions
        // -----------------------------
        public int SubscriptionCount { get; init; }

        public int ActiveSubscriptionCount { get; init; }

        public int InactiveSubscriptionCount { get; init; }

        public int MembershipsExpiringNext7Days { get; init; }

        // -----------------------------
        // Tickets
        // -----------------------------
        public int TicketEnterToday { get; init; }

        public int TicketEnterNotTodayButNotExitYet { get; init; }

        public int ExitTicketsCount { get; init; }

        public int CurrentVehiclesInside { get; init; }

        public int ActiveTicketsCount { get; init; }
        public int TicketsIssuedInPeriod { get; init; }
        public int PendingEntryCount { get; init; }
        public int UnresolvedExitCount { get; init; }
        public int AcknowledgedExitAwaitingArchiveCount { get; init; }

        public decimal OccupancyPercentage { get; init; }

        public int EstimatedFreeSlots { get; init; }

        // -----------------------------
        // Revenue
        // -----------------------------
        public decimal TotalRevenue { get; init; }

        public decimal CollectedRevenue { get; init; }

        public decimal PendingRevenue { get; init; }

        public decimal TicketBaseRevenue { get; init; }

        public decimal CollectedTicketBaseRevenue { get; init; }

        public decimal PendingTicketBaseRevenue { get; init; }

        // -----------------------------
        // Membership / Walk-in
        // -----------------------------
        public int MembershipTicketsCount { get; init; }

        public int WalkInTicketsCount { get; init; }

        public decimal MembershipRelatedRevenue { get; init; }

        public decimal TotalMembershipRevenue { get; init; }
        public decimal NewMembershipRevenue { get; init; }
        public decimal MembershipRenewalRevenue { get; init; }
        public decimal SettledMembershipRevenue { get; init; }
        public decimal UnsettledMembershipRevenue { get; init; }
        public int NewMembershipTransactionsCount { get; init; }
        public int RenewalTransactionsCount { get; init; }
        public int SettledMembershipTransactionsCount { get; init; }
        public int UnsettledMembershipTransactionsCount { get; init; }

        public decimal WalkInRevenue { get; init; }

        // -----------------------------
        // Duration
        // -----------------------------
        public int AverageDurationMinutes { get; init; }

        public int MaxDurationMinutes { get; init; }

        // -----------------------------
        // Exceed
        // -----------------------------
        public int ExceededTicketsCount { get; init; }

        public int ExceedTransactionsCount { get; init; }

        public int CollectedExceedTransactionsCount { get; init; }

        public int PendingExceedTransactionsCount { get; init; }

        public decimal TotalExceedRevenue { get; init; }

        public decimal CollectedExceedRevenue { get; init; }

        public decimal PendingExceedRevenue { get; init; }

        public decimal AverageExceedPerTicket { get; init; }

        public decimal AverageExceedPerTransaction { get; init; }

        // -----------------------------
        // Gates
        // -----------------------------
        public int BusiestGateNumber { get; init; }

        public int BusiestGateTicketsCount { get; init; }

        public List<EntryGateSummaryDto> EntryGates { get; init; } = new();

        public List<ExitGateSummaryDto> ExitGates { get; init; } = new();

        // -----------------------------
        // Collectors
        // -----------------------------
        public string? TopCollectorName { get; init; }

        public decimal TopCollectorAmount { get; init; }

        public int TopCollectorTicketsCount { get; init; }

        public string? TopExceedCollectorName { get; init; }

        public decimal TopExceedCollectorAmount { get; init; }

        public int TopExceedCollectorTransactionsCount { get; init; }
    }

    public sealed class EntryGateSummaryDto
    {
        public Guid GateId { get; init; }

        public int GateNumber { get; init; }

        public int TicketsCount { get; init; }

        public decimal TotalPrice { get; init; }

        public decimal CollectedPrice { get; init; }

        public decimal PendingPrice { get; init; }

        public List<GateCollectorSummaryDto> Collectors { get; init; } = new();
    }

    public sealed class GateCollectorSummaryDto
    {
        public Guid CollectorId { get; init; }

        public string CollectorName { get; init; } = string.Empty;

        public int TicketsCount { get; init; }

        public decimal CollectedAmount { get; init; }
    }

    public sealed class ExitGateSummaryDto
    {
        public Guid GateId { get; init; }

        public int GateNumber { get; init; }

        // From TicketArchive
        public int ExitedTicketsCount { get; init; }

        // From TicketExceedTransaction
        public int ExceedTransactionsCount { get; init; }

        public int CollectedExceedTransactionsCount { get; init; }

        public int PendingExceedTransactionsCount { get; init; }

        public decimal TotalExceedAmount { get; init; }

        public decimal CollectedExceedAmount { get; init; }

        public decimal PendingExceedAmount { get; init; }

        public List<GateSupervisorSummaryDto> Supervisors { get; init; } = new();
    }

    public sealed class GateSupervisorSummaryDto
    {
        public Guid SupervisorId { get; init; }

        public string SupervisorName { get; init; } = string.Empty;

        public int TransactionsCount { get; init; }

        public decimal CollectedAmount { get; init; }
    }
}
