BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216150105_EntryPageIntegrity'
)
BEGIN
    IF EXISTS (SELECT 1 FROM [ParkingGate] WHERE [IsOccupied] = 1
               GROUP BY [OccupiedBy] HAVING COUNT(*) > 1)
        THROW 51110, 'Duplicate gate occupancy. Run ENTRY_PREFLIGHT.sql and obtain administrator review.', 1;
    IF EXISTS (SELECT 1 FROM [ParkingGate] g LEFT JOIN [Users] u ON u.[Id] = g.[OccupiedBy]
               WHERE (g.[IsOccupied] = 1 AND u.[Id] IS NULL)
                  OR (ISNULL(g.[IsOccupied], 0) = 0 AND g.[OccupiedBy] IS NOT NULL))
        THROW 51111, 'Inconsistent gate owner. Run ENTRY_PREFLIGHT.sql and obtain administrator review.', 1;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216150105_EntryPageIntegrity'
)
BEGIN
    ALTER TABLE [ParkingGate] ADD [OccupancyId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216150105_EntryPageIntegrity'
)
BEGIN
    ALTER TABLE [ParkingGate] ADD [OccupancySessionId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216150105_EntryPageIntegrity'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_Tickets_BasePaymentGateId_BasePaymentConfirmedAtUtc] ON [Tickets] ([BasePaymentGateId], [BasePaymentConfirmedAtUtc]) WHERE [BasePaymentGateId] IS NOT NULL AND [Price] > 0');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216150105_EntryPageIntegrity'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_TicketArchive_BasePaymentGateId_BasePaymentConfirmedAtUtc] ON [TicketArchive] ([BasePaymentGateId], [BasePaymentConfirmedAtUtc]) WHERE [BasePaymentGateId] IS NOT NULL AND [Price] > 0');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216150105_EntryPageIntegrity'
)
BEGIN
    EXEC(N'CREATE INDEX [IX_PendingEntryRequests_Status] ON [PendingEntryRequests] ([Status]) INCLUDE ([VehicleNumber], [PaymentConfirmedAtUtc], [GateId], [UserId]) WHERE [Status] <> 4 AND [ResourcesReserved] = 0 AND [BaseAmount] > 0');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216150105_EntryPageIntegrity'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_ParkingGate_OccupiedBy] ON [ParkingGate] ([OccupiedBy]) WHERE [IsOccupied] = 1 AND [OccupiedBy] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216150105_EntryPageIntegrity'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261216150105_EntryPageIntegrity', N'9.0.10');
END;

COMMIT;
GO
