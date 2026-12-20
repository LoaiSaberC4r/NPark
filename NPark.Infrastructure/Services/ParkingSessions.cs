using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;

namespace NPark.Infrastructure.Services;

internal static class ParkingSessions
{
    public static IQueryable<TicketSession> Inside(NParkDBContext db, DateTime now) =>
        Query(db, now).Where(x => x.RecordType != "ArchivedTicket" && x.Inside);

    internal const string SessionSql = """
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
          t.BasePaymentConfirmedAtUtc,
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
            NULL ExitOperationId
          FROM Tickets a WHERE NOT EXISTS(SELECT 1 FROM TicketArchive h WHERE h.Id=a.Id)
          UNION ALL
          SELECT h.Id,'ArchivedTicket',h.UniqueCode,h.VehicleNumber,h.CardNumber,h.IsSubscriber,h.GateId,h.ExitGateId,
            h.UserId,h.StartDate,h.EndDate,h.EntryConfirmationStatus,h.EntryConfirmedAtUtc,h.ValidExitDate,
            h.PricingModeSnapshot,h.Price,h.BasePaymentStatus,h.BasePaymentCashierId,h.BasePaymentGateId,
            h.BasePaymentConfirmedAtUtc,h.ExitOperationId
          FROM TicketArchive h
          UNION ALL
          SELECT b.TicketId,'PendingEntryRequest',NULL,b.VehicleNumber,b.CardNumber,IIF(b.SubscriberId IS NULL,0,1),
            b.GateId,NULL,b.UserId,b.StartDate,NULL,2,o.AcknowledgedAtUtc,NULL,b.PricingMode,b.BaseAmount,
            CASE WHEN b.PaymentConfirmedAtUtc IS NOT NULL THEN 2 WHEN b.BaseAmount=0 THEN 3 ELSE 1 END,
            IIF(b.PaymentConfirmedAtUtc IS NULL,NULL,b.UserId),IIF(b.PaymentConfirmedAtUtc IS NULL,NULL,b.GateId),
            b.PaymentConfirmedAtUtc,NULL
          FROM PendingEntryRequests b JOIN GateOperations o ON o.Id=b.CurrentOperationId AND o.EntryRequestId=b.Id
            AND o.TicketIdSnapshot=b.TicketId AND o.Type=1 AND o.CompletionMode=0 AND o.Status=3
            AND o.AckStatusCode=0 AND o.AcknowledgedAtUtc IS NOT NULL
          WHERE b.Status=2 AND NOT EXISTS(SELECT 1 FROM Tickets a WHERE a.Id=b.TicketId)
            AND NOT EXISTS(SELECT 1 FROM TicketArchive h WHERE h.Id=b.TicketId)
        ) t
        LEFT JOIN PendingEntryRequests r ON r.TicketId=t.TicketId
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
          COALESCE(x.Confirmed,CASE WHEN t.RecordType='ArchivedTicket' THEN CAST(t.EndDate AT TIME ZONE 'Egypt Standard Time' AT TIME ZONE 'UTC' AS datetime2) END) Exited) v
        """;

    public static IQueryable<TicketSession> Query(NParkDBContext db, DateTime now, DateTime? at = null) =>
        db.Database.SqlQueryRaw<TicketSession>(SessionSql, new SqlParameter("@reference", System.Data.SqlDbType.DateTime2)
        { Value = at ?? now }, new SqlParameter("@historical", at.HasValue));
}
