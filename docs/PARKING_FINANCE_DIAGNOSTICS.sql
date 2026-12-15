-- Read only. Run only on an authorized isolated, consistent test copy at membership baseline or later.
-- Every row carries its classification. Validate the host's Egyptian time-zone rules before relying on cutoffs.
SET NOCOUNT ON;
DECLARE @today date = CONVERT(date, SYSUTCDATETIME() AT TIME ZONE 'UTC' AT TIME ZONE 'Egypt Standard Time');

-- One row per finding. Preserve all conflicting representations here for investigation.
WITH raw AS (
    SELECT 'Active' AS StateName, 1 AS Kind, Id AS SourceId, Id AS TicketId, Price AS Amount,
        BasePaymentCashierId AS Cashier, BasePaymentGateId AS GateId, BasePaymentConfirmedAtUtc AS PaidUtc,
        StartDate AS FallbackLocal, PricingModeSnapshot AS Mode, BasePaymentStatus AS PaymentState,
        IsCashierCollected AS Confirmed, IsCollected AS Settled, CollectedBy AS Collector, CollectedDate AS CollectedLocal
    FROM dbo.Tickets
    UNION ALL
    SELECT 'Archive', 1, Id, Id, Price, BasePaymentCashierId, BasePaymentGateId, BasePaymentConfirmedAtUtc,
        CASE WHEN PricingModeSnapshot=1 THEN EndDate ELSE StartDate END, PricingModeSnapshot, BasePaymentStatus,
        IsCashierCollected, IsCollected, CollectedBy, CollectedDate FROM dbo.TicketArchive
    UNION ALL
    SELECT 'Pending', 1, TicketId, TicketId, BaseAmount, UserId, GateId, PaymentConfirmedAtUtc, NULL, PricingMode, 2,
        IIF(PaymentConfirmedAtUtc IS NULL,0,1), IIF(SettledBy IS NULL,0,1), SettledBy, SettledAt
    FROM dbo.PendingEntryRequests WHERE Status<>4 AND BaseAmount<>0
    UNION ALL
    SELECT 'Sanction', 2, Id, TicketIdSnapshot, ExceedAmount, COALESCE(PaymentCashierId,UserCollectId),
        COALESCE(PaymentGateId,GateId), PaymentConfirmedAtUtc, CreatedAt, NULL, PaymentStatus,
        IIF(PaymentStatus=1,0,1), IIF(SuperVisorCollectorId IS NULL,0,1), SuperVisorCollectorId, SuperVisorCollectedAt
    FROM dbo.TicketExceedTransactions
), inspected AS (
    SELECT r.*, d.Id AS DetailId, d.AmountCollected, d.ResponsibleUserId, h.CollectedBy AS HeaderCollector, h.GateId AS HeaderGate,
        g.GateType, c.PriceType AS CurrentMode, u.Id AS Employee, COUNT(*) OVER(PARTITION BY Kind,SourceId) AS Copies,
        COALESCE(CONVERT(date, PaidUtc AT TIME ZONE 'UTC' AT TIME ZONE 'Egypt Standard Time'), CONVERT(date,FallbackLocal)) AS PaymentDay
    FROM raw r
    LEFT JOIN dbo.TicketCollectionTransactionTickets d ON d.FinancialItemType=r.Kind AND d.SourceRecordId=r.SourceId
    LEFT JOIN dbo.TicketCollectionTransactions h ON h.Id=d.TicketCollectionTransactionId
    LEFT JOIN dbo.ParkingGate g ON g.Id=r.GateId
    LEFT JOIN dbo.ParkingSystemConfigurations c ON c.Id=g.ParkingSystemConfigurationId
    LEFT JOIN dbo.Users u ON u.Id=r.Cashier
)
SELECT f.Classification, f.Finding, i.StateName, i.SourceId, i.TicketId, i.Amount, i.Cashier, i.GateId, i.PaidUtc,
    i.PaymentDay, i.Mode, i.CurrentMode, i.Collector, i.DetailId
FROM inspected i
CROSS APPLY (VALUES
    ('Confirmed inconsistency','Conflicting financial representations',IIF(Copies>1,1,0)),
    ('Confirmed inconsistency','Invalid amount',IIF(Amount<0 OR (PaymentState=2 AND Amount<=0) OR
        (Kind=2 AND Confirmed=1 AND Amount<=0) OR (Kind=1 AND PaymentState=3 AND Amount<>0),1,0)),
    ('Confirmed inconsistency','Confirmation flag disagrees with status',IIF((PaymentState=2 AND Confirmed=0) OR
        (PaymentState=1 AND Confirmed=1) OR (Confirmed=0 AND PaidUtc IS NOT NULL),1,0)),
    ('Confirmed inconsistency','Unsettled flag with settlement evidence',IIF(Settled=0 AND
        (Collector IS NOT NULL OR CollectedLocal IS NOT NULL OR DetailId IS NOT NULL),1,0)),
    ('Confirmed inconsistency','Settlement differs from payment',IIF(DetailId IS NOT NULL AND
        (AmountCollected<>Amount OR HeaderCollector<>Collector OR HeaderGate<>GateId OR ResponsibleUserId<>Cashier OR
         (ResponsibleUserId IS NULL AND Cashier IS NOT NULL) OR (ResponsibleUserId IS NOT NULL AND Cashier IS NULL)),1,0)),
    ('Confirmed inconsistency','Cash evidence on unpaid or free ticket',IIF(Kind=1 AND PaymentState IN (1,3) AND
        (Cashier IS NOT NULL OR GateId IS NOT NULL OR PaidUtc IS NOT NULL OR DetailId IS NOT NULL),1,0)),
    ('Manual review','Payment status outside known states',IIF(PaymentState NOT IN (0,1,2,3) OR (Kind=2 AND PaymentState=3),1,0)),
    ('Manual review','Settlement missing collector, date or detail',IIF(Settled=1 AND
        (Collector IS NULL OR CollectedLocal IS NULL OR DetailId IS NULL),1,0)),
    ('Manual review','Missing cashier or employee record',IIF(Confirmed=1 AND Amount>0 AND Employee IS NULL,1,0)),
    ('Manual review','Missing payment gate',IIF(Confirmed=1 AND Amount>0 AND GateType IS NULL,1,0)),
    ('Manual review','Confirmed funds excluded from employee selection',IIF(Confirmed=1 AND Amount>0 AND DetailId IS NULL AND
        (Settled=1 OR Collector IS NOT NULL OR Employee IS NULL OR GateType IS NULL OR Copies>1 OR PaymentState NOT IN(0,2)),1,0)),
    ('Manual review','Missing confirmation timestamp on nonlegacy payment',IIF(PaymentState=2 AND PaidUtc IS NULL,1,0)),
    ('Manual review','Settlement precedes payment date',IIF(CONVERT(date,CollectedLocal)<PaymentDay,1,0)),
    ('Manual review','Missing mode or incompatible gate type',IIF(Kind=1 AND Confirmed=1 AND Amount>0 AND
        (Mode IS NULL OR Mode+1<>GateType),1,0)),
    ('Valid legacy state','Different current pricing configuration',IIF(Kind=1 AND Confirmed=1 AND Amount>0 AND Mode<>CurrentMode,1,0)),
    ('Valid legacy state','Legacy date uses local fallback',IIF(PaymentState=0 AND Confirmed=1 AND Amount>0 AND PaidUtc IS NULL,1,0)),
    ('Valid legacy state','Pending entry payment',IIF(StateName='Pending' AND Confirmed=1,1,0)),
    ('Valid legacy state','Previous-day outstanding payment',IIF(Confirmed=1 AND Amount>0 AND Settled=0 AND
        DetailId IS NULL AND Collector IS NULL AND PaymentDay<@today,1,0))
) f(Classification,Finding,Flag)
WHERE Flag=1 ORDER BY i.SourceId, f.Finding;

SELECT 'Confirmed inconsistency' Classification, 'Active and archived ticket' Finding, t.Id
FROM dbo.Tickets t JOIN dbo.TicketArchive a ON a.Id=t.Id;

-- An issued request normally mirrors one paid successor. A later supervisor settlement need
-- not be present on the request, but a settlement made before issuance must survive it.
WITH successor AS (
    SELECT Id, Price, IsCashierCollected, BasePaymentStatus, BasePaymentCashierId, BasePaymentGateId,
           BasePaymentConfirmedAtUtc, PricingModeSnapshot, IsCollected, CollectedBy, CollectedDate FROM dbo.Tickets
    UNION ALL
    SELECT Id, Price, IsCashierCollected, BasePaymentStatus, BasePaymentCashierId, BasePaymentGateId,
           BasePaymentConfirmedAtUtc, PricingModeSnapshot, IsCollected, CollectedBy, CollectedDate FROM dbo.TicketArchive
)
SELECT 'Confirmed inconsistency' Classification,
    CASE WHEN s.Id IS NULL THEN 'Issued payment without successor' ELSE 'Issued payment differs from successor' END Finding,
    p.TicketId, p.Id EntryRequestId, p.BaseAmount, s.Price, p.PaymentConfirmedAtUtc, s.BasePaymentConfirmedAtUtc
FROM dbo.PendingEntryRequests p LEFT JOIN successor s ON s.Id=p.TicketId
WHERE p.Status=4 AND p.PaymentConfirmedAtUtc IS NOT NULL AND p.BaseAmount>0 AND
    (s.Id IS NULL OR s.BasePaymentStatus<>2 OR s.IsCashierCollected=0 OR EXISTS (
        SELECT p.BaseAmount, p.UserId, p.GateId, p.PaymentConfirmedAtUtc, p.PricingMode
        EXCEPT SELECT s.Price, s.BasePaymentCashierId, s.BasePaymentGateId, s.BasePaymentConfirmedAtUtc, s.PricingModeSnapshot)
     OR p.SettledBy IS NOT NULL AND (s.IsCollected=0 OR EXISTS (
        SELECT p.SettledBy, p.SettledAt EXCEPT SELECT s.CollectedBy, s.CollectedDate)));

WITH attribution AS (
    SELECT Id, GateId EntryGate, BasePaymentGateId PaymentGate, PricingModeSnapshot Mode FROM dbo.Tickets
        WHERE Price>0 AND (IsCashierCollected=1 OR BasePaymentStatus=2)
    UNION ALL SELECT Id, GateId, BasePaymentGateId, PricingModeSnapshot FROM dbo.TicketArchive
        WHERE Price>0 AND (IsCashierCollected=1 OR BasePaymentStatus=2)
    UNION ALL SELECT Id, TicketGateId, COALESCE(PaymentGateId,GateId), 1 FROM dbo.TicketExceedTransactions
        WHERE ExceedAmount>0 AND PaymentStatus<>1
)
SELECT 'Manual review' Classification, 'Inconsistent payment gate or parking system' Finding, a.*
FROM attribution a LEFT JOIN dbo.ParkingGate e ON e.Id=a.EntryGate LEFT JOIN dbo.ParkingGate g ON g.Id=a.PaymentGate
WHERE a.PaymentGate IS NOT NULL AND (e.Id IS NULL OR g.Id IS NULL OR
    e.ParkingSystemConfigurationId<>g.ParkingSystemConfigurationId OR a.Mode+1<>g.GateType OR
    (a.Mode=0 AND a.EntryGate<>a.PaymentGate));

SELECT 'Confirmed inconsistency' Classification, 'Sanction payment attribution differs from transaction' Finding, Id
FROM dbo.TicketExceedTransactions
WHERE PaymentStatus=2 AND (PaymentCashierId IS NULL OR PaymentCashierId<>UserCollectId OR
                           PaymentGateId IS NULL OR PaymentGateId<>GateId);

SELECT 'Manual review' Classification, 'Detail missing its payment or referencing another ticket' Finding,
       d.Id, d.FinancialItemType, d.SourceRecordId, d.TicketIdSnapshot
FROM dbo.TicketCollectionTransactionTickets d
WHERE d.FinancialItemType NOT IN (1,2) OR
    (d.FinancialItemType=1 AND (d.TicketIdSnapshot<>d.SourceRecordId OR
      (NOT EXISTS (SELECT 1 FROM dbo.Tickets t WHERE t.Id=d.SourceRecordId) AND
       NOT EXISTS (SELECT 1 FROM dbo.TicketArchive a WHERE a.Id=d.SourceRecordId) AND
       NOT EXISTS (SELECT 1 FROM dbo.PendingEntryRequests p WHERE p.TicketId=d.SourceRecordId AND p.BaseAmount>0)))) OR
    (d.FinancialItemType=2 AND NOT EXISTS (SELECT 1 FROM dbo.TicketExceedTransactions t
        WHERE t.Id=d.SourceRecordId AND t.TicketIdSnapshot=d.TicketIdSnapshot));

-- Defer compilation of the two optional snapshot columns on the membership baseline.
IF COL_LENGTH('dbo.TicketCollectionTransactionTickets','PaymentConfirmedAtUtc') IS NOT NULL AND
   COL_LENGTH('dbo.TicketCollectionTransactionTickets','PricingModeSnapshot') IS NOT NULL
EXEC sys.sp_executesql N'
WITH payment AS (
    SELECT 1 Kind, Id, BasePaymentConfirmedAtUtc Paid, PricingModeSnapshot Mode FROM dbo.Tickets
    UNION ALL SELECT 1, Id, BasePaymentConfirmedAtUtc, PricingModeSnapshot FROM dbo.TicketArchive
    UNION ALL SELECT 1, TicketId, PaymentConfirmedAtUtc, PricingMode FROM dbo.PendingEntryRequests WHERE Status<>4
    UNION ALL SELECT 2, Id, PaymentConfirmedAtUtc, NULL FROM dbo.TicketExceedTransactions
)
SELECT ''Confirmed inconsistency'' Classification, ''Settlement timestamp or mode differs from payment'' Finding,
       d.Id, d.SourceRecordId, d.PaymentConfirmedAtUtc, p.Paid, d.PricingModeSnapshot, p.Mode
FROM dbo.TicketCollectionTransactionTickets d JOIN payment p ON p.Kind=d.FinancialItemType AND p.Id=d.SourceRecordId
WHERE (d.PaymentConfirmedAtUtc IS NOT NULL AND (p.Paid IS NULL OR d.PaymentConfirmedAtUtc<>p.Paid))
   OR (d.PricingModeSnapshot IS NOT NULL AND (p.Mode IS NULL OR d.PricingModeSnapshot<>p.Mode));';

WITH grouped AS (
    SELECT TicketCollectionTransactionId, ResponsibleUserId, COUNT(*) ItemCount, SUM(AmountCollected) Amount
    FROM dbo.TicketCollectionTransactionTickets GROUP BY TicketCollectionTransactionId, ResponsibleUserId
)
SELECT 'Confirmed inconsistency' Classification, 'Parking employee line differs from detail' Finding,
    COALESCE(d.TicketCollectionTransactionId,l.TicketCollectionTransactionId) SettlementId,
    COALESCE(d.ResponsibleUserId,l.ResponsibleUserId) Employee, d.ItemCount, l.ItemsCount, d.Amount, l.TotalAmount
FROM grouped d FULL JOIN dbo.TicketCollectionTransactionLines l
  ON d.TicketCollectionTransactionId=l.TicketCollectionTransactionId AND
    (d.ResponsibleUserId=l.ResponsibleUserId OR (d.ResponsibleUserId IS NULL AND l.ResponsibleUserId IS NULL))
WHERE d.TicketCollectionTransactionId IS NULL OR l.Id IS NULL OR d.ItemCount<>l.ItemsCount OR d.Amount<>l.TotalAmount;

SELECT 'Confirmed inconsistency' Classification, 'Duplicate settlement source' Finding,
    FinancialItemType, SourceRecordId, COUNT(*) AS Copies
FROM dbo.TicketCollectionTransactionTickets GROUP BY FinancialItemType, SourceRecordId HAVING COUNT(*)>1;

WITH items AS (
    SELECT TicketCollectionTransactionId Id, COUNT(*) N, SUM(AmountCollected) Amount,
        MIN(AmountCollected) Smallest FROM dbo.TicketCollectionTransactionTickets GROUP BY TicketCollectionTransactionId
), lines AS (
    SELECT TicketCollectionTransactionId Id, SUM(ItemsCount) N, SUM(TotalAmount) Amount
    FROM dbo.TicketCollectionTransactionLines GROUP BY TicketCollectionTransactionId
)
SELECT 'Confirmed inconsistency' Classification, 'Parking header, detail or line mismatch' Finding,
    h.Id, h.TotalAmountCollected, i.Amount AS Details, l.Amount AS Lines, h.TotalItemsCollected, i.N, l.N
FROM dbo.TicketCollectionTransactions h LEFT JOIN items i ON i.Id=h.Id LEFT JOIN lines l ON l.Id=h.Id
WHERE h.TotalAmountCollected<=0 OR h.TotalItemsCollected<=0 OR i.Smallest<=0 OR i.Id IS NULL OR l.Id IS NULL
    OR h.TotalItemsCollected<>i.N OR h.TotalItemsCollected<>l.N OR h.TotalAmountCollected<>i.Amount OR h.TotalAmountCollected<>l.Amount;

SELECT 'Confirmed inconsistency' Classification, 'Membership header mismatch' Finding, s.Id, s.TotalAmount,
    SUM(t.Amount) DetailAmount, s.TransactionCount, COUNT(t.Id) DetailCount
FROM dbo.MembershipSettlements s LEFT JOIN dbo.MembershipTransactions t ON t.SettlementId=s.Id
GROUP BY s.Id, s.TotalAmount, s.TransactionCount
HAVING COUNT(t.Id)<>s.TransactionCount OR SUM(t.Amount)<>s.TotalAmount OR MIN(t.Amount)<=0;

SELECT 'Valid legacy state' Classification, 'Prior membership funds (NULL gate is office)' Finding,
    ReceivedByUserId, GateId, COUNT(*) Payments, SUM(Amount) Amount
FROM dbo.MembershipTransactions WHERE SettlementId IS NULL AND BusinessDate<@today GROUP BY ReceivedByUserId,GateId;
