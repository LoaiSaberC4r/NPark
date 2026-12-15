using NPark.Application.Feature.Finance;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Services;
using NPark.Application.Shared.Dto;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using NPark.Domain.Resource;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NPark.Application.Feature.Reports.Query.GetSupervisorCollectionsReport
{
    internal sealed class GetSupervisorCollectionsReportQueryHandler
        : IQueryHandler<GetSupervisorCollectionsReportQuery, SupervisorCollectionsReportResponse>
    {
        private readonly FinanceAccess _access;
        private readonly IGenericRepository<User> _userRepository;
        private readonly IGenericRepository<Ticket> _ticketRepository;
        private readonly IGenericRepository<TicketArchive> _ticketArchiveRepository;
        private readonly IGenericRepository<TicketExceedTransaction> _ticketExceedTransactionRepository;
        private readonly IUnitOfWork _db;
        private readonly ParkingBusinessClock _clock;

        public GetSupervisorCollectionsReportQueryHandler(
            FinanceAccess access,
            IGenericRepository<User> userRepository,
            IGenericRepository<Ticket> ticketRepository,
            IGenericRepository<TicketArchive> ticketArchiveRepository,
            IGenericRepository<TicketExceedTransaction> ticketExceedTransactionRepository, IUnitOfWork db, ParkingBusinessClock clock)
        {
            _db = db;
            _clock = clock;
            _access = access;
            _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
            _ticketRepository = ticketRepository ?? throw new ArgumentNullException(nameof(ticketRepository));
            _ticketArchiveRepository = ticketArchiveRepository ?? throw new ArgumentNullException(nameof(ticketArchiveRepository));
            _ticketExceedTransactionRepository = ticketExceedTransactionRepository ?? throw new ArgumentNullException(nameof(ticketExceedTransactionRepository));
        }

        public async Task<Result<SupervisorCollectionsReportResponse>> Handle(
            GetSupervisorCollectionsReportQuery request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var actor = await _access.ReadAsync(cancellationToken);
            if (actor is not { Parking: true } || !actor.Global && actor.Id != request.SupervisorId)
                return Result<SupervisorCollectionsReportResponse>.Fail(FinanceAccess.Denied);
            var gate = actor.GateId;

            var supervisor = await _userRepository.FirstOrDefaultWithSpecAsync(
                new GetSupervisorReportInfoSpec(request.SupervisorId),
                cancellationToken);

            if (supervisor is null)
            {
                return Result<SupervisorCollectionsReportResponse>.Fail(
                    new Error(
                        Code: "SupervisorCollectionsReport.SupervisorNotFound",
                        Message: ErrorMessage.Supervisor_NotFound,
                        Type: ErrorType.NotFound));
            }

            if (supervisor.RoleId != AppRoleIds.Supervisor)
            {
                return Result<SupervisorCollectionsReportResponse>.Fail(
                    new Error(
                        Code: "SupervisorCollectionsReport.UserMustBeSupervisor",
                        Message: ErrorMessage.User_MustBeSupervisor,
                        Type: ErrorType.Validation));
            }

            var fromDate = request.From.Date;
            var toDate = request.To.Date;
            var toDateExclusive = toDate.AddDays(1);
            var utcStart = _clock.StartOfDayUtc(DateOnly.FromDateTime(fromDate));
            var utcEnd = _clock.StartOfDayUtc(DateOnly.FromDateTime(toDateExclusive));
            await using var read = await _db.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
            var unissuedPayments = await _db.ListWithSpecAsync(new Matching<PendingEntryRequest>(x => x.Status != EntryRequestStatus.Issued &&
                (!gate.HasValue || x.GateId == gate) &&
                x.BaseAmount > 0 && (x.SettledBy == null && x.PaymentConfirmedAtUtc >= utcStart && x.PaymentConfirmedAtUtc < utcEnd ||
                x.SettledBy == request.SupervisorId && x.SettledAt >= fromDate && x.SettledAt < toDateExclusive)), cancellationToken);

            var activeTicketCollections = await _ticketRepository.ListWithSpecAsync(
                new GetActiveTicketCollectionsSpec(request.SupervisorId, fromDate, toDateExclusive, gate),
                cancellationToken);

            var archivedTicketCollections = await _ticketArchiveRepository.ListWithSpecAsync(
                new GetArchivedTicketCollectionsSpec(request.SupervisorId, fromDate, toDateExclusive, gate),
                cancellationToken);

            var supervisorExceedCollections = await _ticketExceedTransactionRepository.ListWithSpecAsync(
                new GetSupervisorExceedCollectionsSpec(
                    request.SupervisorId,
                    fromDate,
                    toDateExclusive, gate),
                cancellationToken);

            var pendingExceedCollections = await _ticketExceedTransactionRepository.ListWithSpecAsync(
                new GetPendingExceedCollectionsSpec(fromDate, toDateExclusive, gate, utcStart, utcEnd),
                cancellationToken);

            // A stored settlement detail remains decisive when historical flags drift.
            var pendingIds = pendingExceedCollections.Select(x => x.TransactionId).ToArray();
            var entryIds = unissuedPayments.Where(x => x.SettledBy == null).Select(x => x.TicketId).ToArray();
            var details = await _db.ListWithSpecAsync(new Matching<TicketCollectionTransactionTicket>(x =>
                x.FinancialItemType == FinancialItemType.ExceedPayment && pendingIds.Contains(x.SourceRecordId) ||
                x.FinancialItemType == FinancialItemType.BaseTicketPayment && entryIds.Contains(x.SourceRecordId)),
                cancellationToken);
            await read.CommitAsync(cancellationToken);
            var settledIds = details.Select(x => (x.FinancialItemType, x.SourceRecordId)).ToHashSet();

            var activeTickets = activeTicketCollections?.ToList()
                ?? new List<ActiveTicketCollectionResponse>();

            var archivedTickets = archivedTicketCollections?.ToList()
                ?? new List<ArchivedTicketCollectionResponse>();

            var archivedIds = archivedTickets.Select(x => x.TicketId).ToHashSet();
            activeTickets.RemoveAll(x => archivedIds.Contains(x.TicketId));
            var reportedTicketIds = activeTickets.Select(x => x.TicketId).Concat(archivedIds).ToHashSet();
            var pendingPayments = unissuedPayments.Where(x => !reportedTicketIds.Contains(x.TicketId) &&
                x.SettledBy == null && !settledIds.Contains((FinancialItemType.BaseTicketPayment, x.TicketId)))
                .Select(EntryPaymentSummary.From).ToArray();
            var settledPayments = unissuedPayments.Where(x => !reportedTicketIds.Contains(x.TicketId) && x.SettledBy != null)
                .Select(EntryPaymentSummary.From).ToArray();

            var collectedExceeds = supervisorExceedCollections?.ToList()
                ?? new List<SupervisorExceedCollectionResponse>();

            var pendingExceeds = pendingExceedCollections
                .Where(x => !settledIds.Contains((FinancialItemType.ExceedPayment, x.TransactionId))).ToList();

            var activeTicketCollectionsAmount = activeTickets.Sum(x => x.CollectionAmount);
            var archivedTicketCollectionsAmount = archivedTickets.Sum(x => x.CollectionAmount);

            var ticketCollectionsAmount =
                activeTicketCollectionsAmount + archivedTicketCollectionsAmount;

            var supervisorExceedCollectionsAmount =
                collectedExceeds.Sum(x => x.ExceedAmount);

            var pendingExceedCollectionsAmount =
                pendingExceeds.Sum(x => x.ExceedAmount);

            var grandTotalCollectionsAmount =
                ticketCollectionsAmount + supervisorExceedCollectionsAmount + settledPayments.Sum(x => x.Amount);

            var collectorsSummary = BuildTicketCollectorsSummary(
                activeTickets,
                archivedTickets);

            var response = new SupervisorCollectionsReportResponse
            {
                OutstandingScope = actor.Global ? "Global" : "Gate",
                OutstandingGateId = gate,
                Supervisor = supervisor,

                Period = new SupervisorCollectionsPeriodResponse
                {
                    From = fromDate,
                    To = toDate
                },

                Summary = new SupervisorCollectionsSummaryResponse
                {
                    TicketCollectionsCount = activeTickets.Count + archivedTickets.Count,

                    ActiveTicketCollectionsCount = activeTickets.Count,
                    ArchivedTicketCollectionsCount = archivedTickets.Count,

                    ActiveTicketCollectionsAmount = activeTicketCollectionsAmount,
                    ArchivedTicketCollectionsAmount = archivedTicketCollectionsAmount,
                    TicketCollectionsAmount = ticketCollectionsAmount,

                    SupervisorExceedCollectionsCount = collectedExceeds.Count,
                    SupervisorExceedCollectionsAmount = supervisorExceedCollectionsAmount,

                    PendingExceedCollectionsCount = pendingExceeds.Count,
                    PendingExceedCollectionsAmount = pendingExceedCollectionsAmount,

                    GrandTotalCollectionsAmount = grandTotalCollectionsAmount,
                    PendingEntryPaymentsCount = pendingPayments.Length,
                    PendingEntryPaymentsAmount = pendingPayments.Sum(x => x.Amount),
                    SettledPendingEntryPaymentsCount = settledPayments.Length,
                    SettledPendingEntryPaymentsAmount = settledPayments.Sum(x => x.Amount)
                },

                TicketCollectorsSummary = collectorsSummary,

                ActiveTicketCollections = activeTickets,
                ArchivedTicketCollections = archivedTickets,

                SupervisorExceedCollections = collectedExceeds,
                PendingExceedCollections = pendingExceeds,
                PendingEntryPayments = pendingPayments,
                SettledPendingEntryPayments = settledPayments
            };

            return Result<SupervisorCollectionsReportResponse>.Ok(response);
        }

        private static IReadOnlyList<TicketCollectorSummaryResponse> BuildTicketCollectorsSummary(
            IReadOnlyCollection<ActiveTicketCollectionResponse> activeTickets,
            IReadOnlyCollection<ArchivedTicketCollectionResponse> archivedTickets)
        {
            var activeSummary = activeTickets
                .Where(x => x.CollectedBy.HasValue)
                .GroupBy(x => new
                {
                    CollectorId = x.CollectedBy!.Value,
                    CollectorName = x.CollectorName ?? string.Empty
                })
                .Select(x => new
                {
                    x.Key.CollectorId,
                    x.Key.CollectorName,
                    ActiveTicketsCount = x.Count(),
                    ArchivedTicketsCount = 0,
                    ActiveTicketsAmount = x.Sum(t => t.CollectionAmount),
                    ArchivedTicketsAmount = 0m
                });

            var archivedSummary = archivedTickets
                .Where(x => x.CollectedBy.HasValue)
                .GroupBy(x => new
                {
                    CollectorId = x.CollectedBy!.Value,
                    CollectorName = x.CollectorName ?? string.Empty
                })
                .Select(x => new
                {
                    x.Key.CollectorId,
                    x.Key.CollectorName,
                    ActiveTicketsCount = 0,
                    ArchivedTicketsCount = x.Count(),
                    ActiveTicketsAmount = 0m,
                    ArchivedTicketsAmount = x.Sum(t => t.CollectionAmount)
                });

            return activeSummary
                .Concat(archivedSummary)
                .GroupBy(x => new
                {
                    x.CollectorId,
                    x.CollectorName
                })
                .Select(x => new TicketCollectorSummaryResponse
                {
                    CollectorId = x.Key.CollectorId,
                    CollectorName = x.Key.CollectorName,

                    ActiveTicketsCount = x.Sum(t => t.ActiveTicketsCount),
                    ArchivedTicketsCount = x.Sum(t => t.ArchivedTicketsCount),
                    TotalTicketsCount = x.Sum(t => t.ActiveTicketsCount + t.ArchivedTicketsCount),

                    ActiveTicketsAmount = x.Sum(t => t.ActiveTicketsAmount),
                    ArchivedTicketsAmount = x.Sum(t => t.ArchivedTicketsAmount),
                    TotalAmount = x.Sum(t => t.ActiveTicketsAmount + t.ArchivedTicketsAmount)
                })
                .OrderByDescending(x => x.TotalAmount)
                .ToList();
        }
    }
}
