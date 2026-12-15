using NPark.Application.Feature.Finance;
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

        private readonly FinancialSources _sources;

        public DashboardService(NParkDBContext context, ParkingBusinessClock clock, FinancialSources sources)
        {
            _sources = sources;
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
            // Payment date and payment gate are independent of the vehicle traffic window.
            // Aggregate the canonical sources in SQL before loading collector and gate breakdowns.
            await using var financialRead = _context.Database.CurrentTransaction == null
                ? await _context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
                : null;
            var payments = _sources.Period(_sources.Query(membership: false), fromDate, toDate);
            var groups = await payments.GroupBy(x => new
                { x.Category, x.GateId, x.SupervisorId, x.Settled, x.Subscriber }).Select(g => new
                {
                    g.Key.Category, g.Key.GateId, g.Key.SupervisorId, g.Key.Settled, g.Key.Subscriber,
                    Amount = g.Sum(x => x.Amount), Count = g.Count()
                }).ToListAsync(cancellationToken);
            var exceededTicketsCount = await _sources.Period(_sources.Query(membership: false, baseIds: []), fromDate, toDate)
                .Select(x => x.ReferenceId).Distinct().CountAsync(cancellationToken);
            var fees = await MembershipTotals.CalculateAsync(_context.Set<MembershipTransaction>().AsNoTracking()
                .Where(x => x.BusinessDate >= fromDate && x.BusinessDate <= toDate), cancellationToken);
            if (financialRead != null) await financialRead.CommitAsync(cancellationToken);

            var supervisors = groups.Select(g => g.SupervisorId).OfType<Guid>().Distinct().ToArray();
            var names = await _context.Set<User>().Where(x => supervisors.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
            var revenueRows = groups.Where(g => g.Category == PaymentCategory.Base).Select(g => new
            {
                g.GateId, g.Count, TicketPrice = g.Amount, IsCollected = g.Settled, IsSubscriber = g.Subscriber,
                CollectedBy = g.SupervisorId, CollectorName = g.SupervisorId is Guid id ? names.GetValueOrDefault(id) : null
            }).ToList();
            var exceedRows = groups.Where(g => g.Category == PaymentCategory.Sanction).Select(g => new
            {
                GateId = g.GateId!.Value, g.Count, ExceedAmount = g.Amount, IsSubscriber = g.Subscriber,
                IsSupervisorCollected = g.Settled, SupervisorCollectorId = g.SupervisorId,
                SupervisorCollectorName = g.SupervisorId is Guid id ? names.GetValueOrDefault(id) : null
            }).ToList();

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

            var totalRevenue = ticketBaseRevenue + totalExceedRevenue + fees.TotalMembershipRevenue;

            var collectedRevenue = collectedTicketBaseRevenue + collectedExceedRevenue + fees.SettledMembershipRevenue;

            var pendingRevenue = pendingTicketBaseRevenue + pendingExceedRevenue + fees.UnsettledMembershipRevenue;

            // =========================================================
            // 7) MEMBERSHIP / WALK-IN
            // =========================================================
            var membershipTicketsCount = await liveEnteredInPeriodQuery.CountAsync(x => x.IsSubscriber, cancellationToken)
                + await archivedEnteredInPeriodQuery.CountAsync(x => x.IsSubscriber, cancellationToken);
            var walkInTicketsCount = ticketEnterInPeriod - membershipTicketsCount;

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
            var durations = await archivedExitedInPeriodQuery
                .GroupBy(t => 1).Select(g => new
                {
                    Average = g.Average(t => (double)EF.Functions.DateDiffMinute(t.StartDate, t.EndDate)),
                    Maximum = g.Max(t => EF.Functions.DateDiffMinute(t.StartDate, t.EndDate))
                }).SingleOrDefaultAsync(cancellationToken);
            var averageDurationMinutes = (int)Math.Round(durations?.Average ?? 0);
            var maxDurationMinutes = durations?.Maximum ?? 0;

            // =========================================================
            // 10) EXCEED METRICS
            // =========================================================
            var exceedTransactionsCount = exceedRows.Sum(x => x.Count);

            var collectedExceedTransactionsCount = exceedRows
                .Where(x => x.IsSupervisorCollected).Sum(x => x.Count);

            var pendingExceedTransactionsCount = exceedRows
                .Where(x => !x.IsSupervisorCollected).Sum(x => x.Count);

            var averageExceedPerTransaction = exceedTransactionsCount > 0
                ? totalExceedRevenue / exceedTransactionsCount
                : 0m;

            var averageExceedPerTicket = exceededTicketsCount > 0
                ? totalExceedRevenue / exceededTicketsCount
                : 0m;

            // =========================================================
            // 11) ENTRY GATES STATS
            // =========================================================
            var entryCounts = await liveEnteredInPeriodQuery.Select(x => x.GateId)
                .Concat(archivedEnteredInPeriodQuery.Select(x => x.GateId))
                .GroupBy(x => x).Select(g => new { Id = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Id, x => x.Count, cancellationToken);
            var baseByGate = revenueRows.ToLookup(x => x.GateId);
            var paymentGates = revenueRows.Select(x => x.GateId).OfType<Guid>().Distinct().ToArray();
            var entered = entryCounts.Keys.ToArray();
            var gateNumbers = await _context.Set<ParkingGate>()
                .Where(g => entered.Contains(g.Id) || g.GateType == GateType.Entrance && paymentGates.Contains(g.Id))
                .ToDictionaryAsync(g => g.Id, g => g.GateNumber, cancellationToken);
            var entryGateIds = gateNumbers.Keys;
            var entryGates = entryGateIds.Select(gateId =>
                {
                    var g = baseByGate[gateId];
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
                            TicketsCount = cg.Sum(x => x.Count),
                            CollectedAmount = cg.Sum(x => x.TicketPrice)
                        })
                        .OrderByDescending(x => x.CollectedAmount)
                        .ThenByDescending(x => x.TicketsCount)
                        .ToList();

                    return new EntryGateSummaryDto
                    {
                        GateId = gateId,
                        GateNumber = gateNumbers.GetValueOrDefault(gateId),
                        TicketsCount = entryCounts.GetValueOrDefault(gateId),
                        TotalPrice = g.Sum(x => x.TicketPrice),
                        CollectedPrice = g
                            .Where(x => x.IsCollected)
                            .Sum(x => x.TicketPrice),
                        PendingPrice = g
                            .Where(x => !x.IsCollected)
                            .Sum(x => x.TicketPrice),
                        Collectors = collectors
                    };
                })
                .OrderBy(x => x.GateNumber)
                .ToList();

            // =========================================================
            // 12) EXIT GATES STATS
            // =========================================================
            var exitCounts = await archivedExitedInPeriodQuery
                .Where(t => t.ExitGateId != Guid.Empty)
                .GroupBy(t => t.ExitGateId).Select(g => new { Id = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Id, x => x.Count, cancellationToken);

            var exitGateIds = exitCounts.Keys
                .Concat(exceedRows.Select(x => x.GateId))
                .Concat(paymentGates.Except(entryGateIds))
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
                            TransactionsCount = sg.Sum(x => x.Count),
                            CollectedAmount = sg.Sum(x => x.ExceedAmount)
                        })
                        .OrderByDescending(x => x.CollectedAmount)
                        .ThenByDescending(x => x.TransactionsCount)
                        .ToList();

                    return new ExitGateSummaryDto
                    {
                        GateId = gateId,
                        GateNumber = gate?.GateNumber ?? 0,

                        ExitedTicketsCount = exitCounts.GetValueOrDefault(gateId),
                        TotalBaseAmount = baseByGate[gateId].Sum(x => x.TicketPrice),
                        CollectedBaseAmount = baseByGate[gateId].Where(x => x.IsCollected).Sum(x => x.TicketPrice),
                        PendingBaseAmount = baseByGate[gateId].Where(x => !x.IsCollected).Sum(x => x.TicketPrice),

                        ExceedTransactionsCount = gateExceedRows.Sum(x => x.Count),
                        CollectedExceedTransactionsCount = gateExceedRows
                            .Where(x => x.IsSupervisorCollected).Sum(x => x.Count),
                        PendingExceedTransactionsCount = gateExceedRows
                            .Where(x => !x.IsSupervisorCollected).Sum(x => x.Count),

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
                    TicketsCount = g.Sum(x => x.Count),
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
                    TransactionsCount = g.Sum(x => x.Count),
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
        public decimal TotalBaseAmount { get; init; }
        public decimal CollectedBaseAmount { get; init; }
        public decimal PendingBaseAmount { get; init; }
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
