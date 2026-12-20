using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;
using NPark.Application.Specifications;
using NPark.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{

    // Composable, keyless projection. SQL constants below are persisted enum values
    // from TicketLifecycle and EntryRequestStatus. User filters are parameterized by EF.
    private sealed class Session
    {
        public Guid TicketId { get; init; }
        public string RecordType { get; init; } = "";
        public string? TicketCode { get; init; }
        public Guid? EntryRequestId { get; init; }
        public string? VehicleNumber { get; init; }
        [JsonIgnore] public string? CardNumber { get; init; }
        public CustomerKind CustomerType { get; init; }
        public Guid? MembershipId { get; init; }
        public Guid EntryGateId { get; init; }
        public Guid? ExitGateId { get; init; }
        public Guid EntryEmployeeId { get; init; }
        public Guid? ExitEmployeeId { get; init; }
        public Guid? EntryOperationId { get; init; }
        public Guid? ExitOperationId { get; init; }
        public DateTimeOffset StartDate { get; init; }
        [JsonIgnore] public DateTime? EntryLocal { get; init; }
        [JsonIgnore] public DateTime? ExitLocal { get; init; }
        [JsonIgnore] public DateTime? IssueLocal { get; init; }
        public DateTime? EntryConfirmedAtUtc { get; init; }
        public DateTime? IssuedAtUtc { get; init; }
        public DateTime? ExitConfirmedAtUtc { get; init; }
        public DateTime? ArchivedAtUtc { get; init; }
        public bool LegacyEntry { get; init; }
        public bool LegacyExit { get; init; }
        public DateOnly? ValidExitDate { get; init; }
        public PriceType? PricingMode { get; init; }
        public decimal BasePrice { get; init; }
        public BasePaymentStatus BasePaymentStatus { get; init; }
        public Guid? BasePaymentCashierId { get; init; }
        public Guid? BasePaymentGateId { get; init; }
        public DateTime? BasePaymentConfirmedAtUtc { get; init; }
        public decimal ConfirmedBaseAmount { get; init; }
        public decimal ConfirmedSanctionAmount { get; init; }
        public decimal TotalCustomerPayments => ConfirmedBaseAmount + ConfirmedSanctionAmount;
        public SettlementState? SettlementStatus { get; init; }
        public Guid? BaseSettlementId { get; init; }
        public string LifecycleStatus { get; init; } = "";
        public bool Inside { get; init; }
        public double? DurationMinutes { get; init; }
        public DrillDown DrillDown => EntryRequestId is Guid id && RecordType == "PendingEntryRequest"
            ? Detail("EntryRequest", id) : Detail("Ticket", TicketId);
    }

    private const string SessionSql = """
        SELECT t.TicketId,t.RecordType,t.TicketCode,r.Id EntryRequestId,t.VehicleNumber,t.CardNumber,
          CASE WHEN t.IsSubscriber=1 THEN 1 WHEN t.IsSubscriber=0 THEN 0 ELSE 2 END CustomerType,
          r.SubscriberId MembershipId,t.GateId EntryGateId,COALESCE(t.ExitGateId,x.GateId) ExitGateId,
          t.UserId EntryEmployeeId,x.UserId ExitEmployeeId,e.Id EntryOperationId,x.Id ExitOperationId,
          t.StartDate AT TIME ZONE 'Egypt Standard Time' StartDate,
          CAST(v.Entered AT TIME ZONE 'UTC' AT TIME ZONE 'Egypt Standard Time' AS datetime2) EntryLocal,
          CAST(v.Exited AT TIME ZONE 'UTC' AT TIME ZONE 'Egypt Standard Time' AS datetime2) ExitLocal,
          CAST(r.CompletedAtUtc AT TIME ZONE 'UTC' AT TIME ZONE 'Egypt Standard Time' AS datetime2) IssueLocal,
          v.Entered EntryConfirmedAtUtc,CASE WHEN r.Status=4 THEN r.CompletedAtUtc END IssuedAtUtc,
          v.Exited ExitConfirmedAtUtc,CASE WHEN t.RecordType='ArchivedTicket' THEN x.CompletedAtUtc END ArchivedAtUtc,
          CAST(IIF(t.Confirmation=0 AND t.Entered IS NULL AND e.Id IS NULL,1,0) AS bit) LegacyEntry,
          CAST(IIF(t.EndDate IS NOT NULL AND x.Id IS NULL,1,0) AS bit) LegacyExit,t.ValidExitDate,
          t.PricingMode,t.Price BasePrice,t.BasePaymentStatus,t.BasePaymentCashierId,t.BasePaymentGateId,
          t.BasePaymentConfirmedAtUtc,p.Paid ConfirmedBaseAmount,
          COALESCE((SELECT SUM(s.ExceedAmount) FROM TicketExceedTransactions s WHERE s.TicketIdSnapshot=t.TicketId
                    AND s.PaymentStatus<>1 AND s.ExceedAmount>0),0) ConfirmedSanctionAmount,
          CASE WHEN p.Paid<=0 THEN NULL WHEN d.TicketCollectionTransactionId IS NOT NULL THEN 0
               WHEN t.Settled=1 THEN 2 ELSE 1 END SettlementStatus,d.TicketCollectionTransactionId BaseSettlementId,
          CASE WHEN t.RecordType='ArchivedTicket' THEN 'Archived'
               WHEN v.Exited IS NOT NULL THEN 'ExitAwaitingArchive'
               WHEN t.RecordType='PendingEntryRequest' THEN 'AwaitingIssuance'
               WHEN v.Entered IS NULL THEN 'Unconfirmed'
               WHEN x.Status IN (1,2) THEN 'PendingExit' ELSE 'Inside' END LifecycleStatus,
          CAST(IIF(v.Entered IS NOT NULL AND
            ((v.Exited IS NULL AND t.RecordType<>'ArchivedTicket') OR
              (@historical=1 AND v.Entered<=@reference AND v.Exited>@reference)),1,0) AS bit) Inside,
          CASE WHEN COALESCE(v.Exited,@reference)>=v.Entered THEN
            DATEDIFF_BIG(millisecond,v.Entered,CASE WHEN @historical=1 AND v.Exited>@reference THEN @reference
              ELSE COALESCE(v.Exited,@reference) END)/CAST(60000 AS float) END DurationMinutes
        FROM (
          SELECT a.Id TicketId,'Ticket' RecordType,a.UniqueCode TicketCode,a.VehicleNumber,a.CardNumber,a.IsSubscriber,
            a.GateId,a.ExitGateId,a.UserId,a.StartDate,a.EndDate,a.EntryConfirmationStatus Confirmation,
            a.EntryConfirmedAtUtc Entered,a.ValidExitDate,a.PricingModeSnapshot PricingMode,a.Price,
            a.BasePaymentStatus,a.BasePaymentCashierId,a.BasePaymentGateId,a.BasePaymentConfirmedAtUtc,
            a.IsCashierCollected,IIF(a.IsCollected=1 OR a.CollectedBy IS NOT NULL,1,0) Settled,NULL ExitOperationId
          FROM Tickets a WHERE NOT EXISTS(SELECT 1 FROM TicketArchive h WHERE h.Id=a.Id)
          UNION ALL
          SELECT h.Id,'ArchivedTicket',h.UniqueCode,h.VehicleNumber,h.CardNumber,h.IsSubscriber,h.GateId,h.ExitGateId,
            h.UserId,h.StartDate,h.EndDate,h.EntryConfirmationStatus,h.EntryConfirmedAtUtc,h.ValidExitDate,
            h.PricingModeSnapshot,h.Price,h.BasePaymentStatus,h.BasePaymentCashierId,h.BasePaymentGateId,
            h.BasePaymentConfirmedAtUtc,h.IsCashierCollected,IIF(h.IsCollected=1 OR h.CollectedBy IS NOT NULL,1,0),h.ExitOperationId
          FROM TicketArchive h
          UNION ALL
          SELECT b.TicketId,'PendingEntryRequest',NULL,b.VehicleNumber,b.CardNumber,IIF(b.SubscriberId IS NULL,0,1),
            b.GateId,NULL,b.UserId,b.StartDate,NULL,2,o.AcknowledgedAtUtc,NULL,b.PricingMode,b.BaseAmount,
            CASE WHEN b.PaymentConfirmedAtUtc IS NOT NULL THEN 2 WHEN b.BaseAmount=0 THEN 3 ELSE 1 END,
            IIF(b.PaymentConfirmedAtUtc IS NULL,NULL,b.UserId),IIF(b.PaymentConfirmedAtUtc IS NULL,NULL,b.GateId),
            b.PaymentConfirmedAtUtc,IIF(b.PaymentConfirmedAtUtc IS NULL,0,1),IIF(b.SettledBy IS NULL,0,1),NULL
          FROM PendingEntryRequests b JOIN GateOperations o ON o.Id=b.CurrentOperationId AND o.EntryRequestId=b.Id
            AND o.TicketIdSnapshot=b.TicketId AND o.Type=1 AND o.CompletionMode=0 AND o.Status=3
            AND o.AckStatusCode=0 AND o.AcknowledgedAtUtc IS NOT NULL
          WHERE b.Status=2 AND NOT EXISTS(SELECT 1 FROM Tickets a WHERE a.Id=b.TicketId)
            AND NOT EXISTS(SELECT 1 FROM TicketArchive h WHERE h.Id=b.TicketId)
        ) t
        LEFT JOIN PendingEntryRequests r ON r.TicketId=t.TicketId
        LEFT JOIN TicketCollectionTransactionTickets d ON d.FinancialItemType=1 AND d.SourceRecordId=t.TicketId
        OUTER APPLY (SELECT TOP(1) g.Id,g.AcknowledgedAtUtc FROM GateOperations g
          WHERE g.TicketIdSnapshot=t.TicketId AND g.Type=1 AND g.CompletionMode=0 AND g.Status IN (3,4)
            AND g.AckStatusCode=0 AND g.AcknowledgedAtUtc IS NOT NULL ORDER BY g.AcknowledgedAtUtc,g.Id) e
        OUTER APPLY (SELECT TOP(1) g.Id,g.GateId,g.UserId,g.Status,g.CompletedAtUtc,
            CASE WHEN g.CompletionMode=0 THEN g.AcknowledgedAtUtc ELSE g.CompletedAtUtc END Confirmed
          FROM GateOperations g WHERE g.TicketIdSnapshot=t.TicketId AND g.Type=2
            AND (g.Id=t.ExitOperationId OR t.ExitOperationId IS NULL AND g.Status IN (1,2,3,4))
            AND (g.Status IN (1,2) OR g.CompletionMode=0 AND g.AckStatusCode=0 AND g.AcknowledgedAtUtc IS NOT NULL
                 OR g.CompletionMode=1 AND g.Status=4 AND g.CompletedAtUtc IS NOT NULL)
          ORDER BY g.Status DESC,g.CreatedAtUtc DESC,g.Id) x
        CROSS APPLY (SELECT COALESCE(CASE WHEN t.Confirmation<>1 THEN t.Entered END,e.AcknowledgedAtUtc,CASE WHEN t.Confirmation=0 THEN
            CAST(t.StartDate AT TIME ZONE 'Egypt Standard Time' AT TIME ZONE 'UTC' AS datetime2) END) Entered,
          COALESCE(x.Confirmed,CAST(t.EndDate AT TIME ZONE 'Egypt Standard Time' AT TIME ZONE 'UTC' AS datetime2)) Exited) v
        CROSS APPLY (SELECT IIF(t.Price>0 AND (t.BasePaymentStatus=2 OR t.BasePaymentStatus=0 AND t.IsCashierCollected=1),
          t.Price,0) Paid) p
        """;

    private IQueryable<Session> Sessions(DateTime? at = null) =>
        db.Database.SqlQueryRaw<Session>(SessionSql, new SqlParameter("@reference", System.Data.SqlDbType.DateTime2)
        { Value = at ?? now }, new SqlParameter("@historical", at.HasValue));

    private IQueryable<Session> SessionView(string view, DateTime? at = null)
    {
        var q = Sessions(at);
        // A literal type restriction lets SQL Server discard the archive branch
        // before the two correlated operation lookups on every live read.
        if (at == null && view is "Inside" or "Overnight" or "ExpiredExitValidity" or "LongStay"
            or "PendingExit" or "ExitAwaitingArchive")
            q = q.Where(x => x.RecordType != "ArchivedTicket");
        var midnight = clock.StartOfDayUtc(today);
        return view switch
        {
            "All" => q.Where(x => x.RecordType != "PendingEntryRequest"),
            "Inside" when at.HasValue => q.Where(x => x.EntryConfirmedAtUtc <= at &&
                (x.ExitConfirmedAtUtc == null || x.ExitConfirmedAtUtc > at)),
            "Inside" => q.Where(x => x.Inside),
            "Active" => q.Where(x => x.RecordType == "Ticket"),
            "Issued" => q.Where(x => x.IssuedAtUtc != null),
            "ConfirmedEntries" => q.Where(x => x.EntryConfirmedAtUtc != null),
            "CompletedExits" => q.Where(x => x.RecordType == "ArchivedTicket" && x.ExitConfirmedAtUtc != null),
            "Overnight" => q.Where(x => x.Inside && x.EntryConfirmedAtUtc < midnight),
            "ExpiredExitValidity" => q.Where(x => x.Inside && x.ValidExitDate < today),
            "LongStay" => q.Where(x => x.Inside && x.DurationMinutes >= settings.LongStayMinutes),
            "PendingExit" or "ExitAwaitingArchive" => q.Where(x => x.LifecycleStatus == view),
            _ => throw new InvalidDashboardFilter("Unknown ticket view.")
        };
    }

    private IQueryable<Session> TrafficRows(string view, DateTime a, DateTime b)
    {
        var q = SessionView(view);
        if (f.CustomerType.HasValue) q = q.Where(x => x.CustomerType == f.CustomerType);
        if (f.GateId.HasValue) q = view == "CompletedExits" ? q.Where(x => x.ExitGateId == f.GateId)
            : q.Where(x => x.EntryGateId == f.GateId);
        return view switch
        {
            "Issued" => q.Where(x => x.IssuedAtUtc >= a && x.IssuedAtUtc < b),
            "CompletedExits" => q.Where(x => x.ExitConfirmedAtUtc >= a && x.ExitConfirmedAtUtc < b),
            _ => q.Where(x => x.EntryConfirmedAtUtc >= a && x.EntryConfirmedAtUtc < b)
        };
    }

    private IQueryable<Session> FilteredSessions()
    {
        var view = f.View ?? "All";
        var eventView = view is "ConfirmedEntries" or "CompletedExits" or "Issued";
        Check((!Dated && f.HourOfDay == null && f.Weekday == null || eventView) &&
            (f.GateId == null ? f.GateRole == null : eventView ? f.GateRole == null : f.GateRole != null) &&
            (f.AsOfUtc == null || view == "Inside" && f.AsOfUtc <= now && !Dated && f.AsOfUtc.Value.Year >= 1901),
            "Use a movement view for dates, an explicit gateRole for other gate filters and Inside for asOfUtc.");
        var q = eventView ? TrafficRows(view, start, end) : SessionView(view, f.AsOfUtc?.UtcDateTime);
        if (eventView) scope = "Period";
        if (f.MissingIssuance.HasValue)
        {
            Check(view == "ConfirmedEntries", "Missing issuance evidence applies to confirmed entries.");
            q = q.Where(x => x.RecordType != "PendingEntryRequest" && (x.IssuedAtUtc == null) == f.MissingIssuance);
        }
        if (f.AsOfUtc != null)
        {
            scope = "AsOf";
            Check(f.BasePaymentStatus == null && f.SettlementStatus == null && f.CashierId == null &&
                f.GateRole is null or GateRole.Entry, "Historical occupancy supports entry evidence only.");
        }
        if (f.TicketId != null) q = q.Where(x => x.TicketId == f.TicketId);
        if (f.MembershipId != null) q = q.Where(x => x.MembershipId == f.MembershipId);
        if (f.CustomerType != null) q = q.Where(x => x.CustomerType == f.CustomerType);
        if (f.GateRole == GateRole.Entry) q = q.Where(x => x.EntryGateId == f.GateId);
        if (f.GateRole == GateRole.Exit) q = q.Where(x => x.ExitGateId == f.GateId);
        if (f.GateRole == GateRole.Payment) q = q.Where(x => x.BasePaymentGateId == f.GateId);
        if (f.CashierId != null) q = q.Where(x => x.BasePaymentCashierId == f.CashierId);
        if (f.BasePaymentStatus != null) q = q.Where(x => x.BasePaymentStatus == f.BasePaymentStatus);
        if (f.SettlementStatus != null) q = q.Where(x => x.SettlementStatus == f.SettlementStatus);
        if (f.MinimumDurationMinutes != null) q = q.Where(x => x.DurationMinutes >= f.MinimumDurationMinutes);
        if (f.MaximumDurationMinutes != null) q = q.Where(x => x.DurationMinutes < f.MaximumDurationMinutes);
        if (f.HourOfDay != null || f.Weekday != null)
        {
            var sunday = new DateTime(1900, 1, 7);
            var timed = q.Select(x => new
            {
                Row = x,
                Local =
                (view == "Issued" ? x.IssueLocal : view == "CompletedExits" ? x.ExitLocal : x.EntryLocal)!.Value
            });
            if (f.HourOfDay != null) timed = timed.Where(x => x.Local.Hour == f.HourOfDay);
            if (f.Weekday != null) timed = timed.Where(x => EF.Functions.DateDiffDay(sunday, x.Local) % 7 == (int)f.Weekday);
            q = timed.Select(x => x.Row);
        }
        if (f.Search?.Trim() is { Length: > 0 } term)
        {
            Guid.TryParse(term, out var key);
            var plate = VehicleNumberNormalizer.NormalizeForComparison(term);
            q = q.Where(x => x.TicketId == key || x.TicketCode == term || x.CardNumber == term ||
                VehicleNumberComparison.NormalizeStoredValue(x.VehicleNumber)!.Contains(plate));
        }
        return q;
    }
}
