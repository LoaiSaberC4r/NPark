-- Read only. Run in the target NPark database at AddPricingSchemeHierarchy or later.
-- Inventory only opaque IDs and flags. Restrict output to authorized administrators.
SET NOCOUNT ON;

;WITH Occupied AS
(
    SELECT OccupiedBy, COUNT_BIG(*) AS Gates
    FROM dbo.ParkingGate WHERE IsOccupied = 1 AND OccupiedBy IS NOT NULL
    GROUP BY OccupiedBy
)
SELECT g.Id AS GateId, g.GateNumber, g.GateType, g.IsOccupied, g.OccupiedBy,
       o.Gates AS OccupiedGateCount,
       CASE WHEN g.IsOccupied = 1 AND o.Gates > 1 THEN 'BLOCK duplicate owner'
            WHEN g.IsOccupied = 1 AND u.Id IS NULL THEN 'BLOCK missing owner'
            WHEN ISNULL(g.IsOccupied, 0) = 0 AND g.OccupiedBy IS NOT NULL THEN 'BLOCK inconsistent owner'
            WHEN g.IsOccupied = 1 AND NOT (
                 (g.GateType = 1 AND u.RoleId = '11111111-1111-1111-1111-111111111111') OR
                 (g.GateType = 2 AND u.RoleId = '22222222-2222-2222-2222-222222222222'))
              THEN 'REVIEW role or gate type'
            WHEN g.IsOccupied = 1 AND g.IsAssigned = 1 AND g.AssignedTo <> g.OccupiedBy THEN 'REVIEW assignment'
            WHEN g.IsOccupied = 1 AND g.OccupiedTime IS NULL THEN 'REVIEW missing time'
            ELSE 'Occupied' END AS Finding
FROM dbo.ParkingGate AS g
LEFT JOIN dbo.Users AS u ON u.Id = g.OccupiedBy
LEFT JOIN Occupied AS o ON o.OccupiedBy = g.OccupiedBy
WHERE g.IsOccupied = 1 OR g.OccupiedBy IS NOT NULL
ORDER BY g.GateType, g.GateNumber;

-- Match VehicleNumberNormalizer and the existing Latin1_General_100_BIN2 EF translation.
DECLARE @spaces nvarchar(25) =
    NCHAR(9)+NCHAR(10)+NCHAR(11)+NCHAR(12)+NCHAR(13)+NCHAR(32)+NCHAR(133)+NCHAR(160)+NCHAR(5760)+
    NCHAR(8192)+NCHAR(8193)+NCHAR(8194)+NCHAR(8195)+NCHAR(8196)+NCHAR(8197)+NCHAR(8198)+NCHAR(8199)+
    NCHAR(8200)+NCHAR(8201)+NCHAR(8202)+NCHAR(8232)+NCHAR(8233)+NCHAR(8239)+NCHAR(8287)+NCHAR(12288);
;WITH Candidates AS
(
    SELECT Id AS RecordId, GateId, VehicleNumber, 'ActiveTicket' AS Kind
    FROM dbo.Tickets WHERE EndDate IS NULL
    UNION ALL
    SELECT Id, GateId, VehicleNumber, CASE WHEN ResourcesReserved = 1 THEN 'ReservedEntry' ELSE 'PaidUnissued' END
    FROM dbo.PendingEntryRequests
    WHERE ResourcesReserved = 1 OR (Status <> 4 AND PaymentConfirmedAtUtc IS NOT NULL AND BaseAmount > 0)
), Normalized AS
(
    SELECT RecordId, GateId, Kind,
        REPLACE(TRANSLATE(VehicleNumber COLLATE Latin1_General_100_BIN2,
            N'abcdefghijklmnopqrstuvwxyz' + @spaces,
            N'ABCDEFGHIJKLMNOPQRSTUVWXYZ' + REPLICATE(N' ', 25)), N' ', N'')
            COLLATE Latin1_General_100_BIN2 AS PlateKey
    FROM Candidates
), Conflicts AS
(
    SELECT RecordId, GateId, Kind,
        COUNT_BIG(*) OVER (PARTITION BY PlateKey) AS MatchingRecords,
        MIN(CONVERT(char(36),RecordId)) OVER (PARTITION BY PlateKey) AS DiagnosticGroup
    FROM Normalized WHERE DATALENGTH(PlateKey) > 0
)
SELECT DiagnosticGroup, Kind, RecordId, GateId, MatchingRecords
FROM Conflicts WHERE MatchingRecords > 1 ORDER BY DiagnosticGroup, Kind, RecordId;

-- Review legacy positive confirmations missing payment attribution. This is an inventory,
-- including historical records. Use Finance V2 for authoritative suppression and settlement.
SELECT 'Ticket' AS SourceTable, Id AS TicketId, BasePaymentGateId, BasePaymentCashierId
FROM dbo.Tickets WHERE Price > 0 AND (BasePaymentStatus = 2 OR (BasePaymentStatus = 0 AND IsCashierCollected = 1))
  AND (BasePaymentGateId IS NULL OR BasePaymentCashierId IS NULL)
UNION ALL
SELECT 'Archive', Id, BasePaymentGateId, BasePaymentCashierId
FROM dbo.TicketArchive WHERE Price > 0 AND (BasePaymentStatus = 2 OR (BasePaymentStatus = 0 AND IsCashierCollected = 1))
  AND (BasePaymentGateId IS NULL OR BasePaymentCashierId IS NULL);
