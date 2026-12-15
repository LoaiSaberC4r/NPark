BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214200240_ParkingFinancialSettlementV2'
)
BEGIN
    ALTER TABLE [TicketExceedTransactions] ADD [ExpectedValidExitDate] date NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214200240_ParkingFinancialSettlementV2'
)
BEGIN
    ALTER TABLE [TicketCollectionTransactionTickets] ADD [PaymentConfirmedAtUtc] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214200240_ParkingFinancialSettlementV2'
)
BEGIN
    ALTER TABLE [TicketCollectionTransactionTickets] ADD [PricingModeSnapshot] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214200240_ParkingFinancialSettlementV2'
)
BEGIN
    ALTER TABLE [TicketCollectionTransactions] ADD [RequestFingerprint] varchar(64) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214200240_ParkingFinancialSettlementV2'
)
BEGIN
    ALTER TABLE [TicketCollectionTransactions] ADD [RequestId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214200240_ParkingFinancialSettlementV2'
)
BEGIN
    ALTER TABLE [TicketCollectionTransactions] ADD [SettledAtUtc] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214200240_ParkingFinancialSettlementV2'
)
BEGIN
    CREATE INDEX [IX_TicketCollectionTransactions_GateId_CollectedBy_CollectedAt] ON [TicketCollectionTransactions] ([GateId], [CollectedBy], [CollectedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214200240_ParkingFinancialSettlementV2'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_TicketCollectionTransactions_RequestId] ON [TicketCollectionTransactions] ([RequestId]) WHERE [RequestId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214200240_ParkingFinancialSettlementV2'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_TicketCollectionTransactions_Immutable] ON [dbo].[TicketCollectionTransactions]
    AFTER UPDATE, DELETE AS
    BEGIN
        IF EXISTS (SELECT 1 FROM deleted)
            THROW 51002, ''Parking settlement history is immutable.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214200240_ParkingFinancialSettlementV2'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_TicketCollectionTransactionLines_Immutable] ON [dbo].[TicketCollectionTransactionLines]
    AFTER UPDATE, DELETE AS
    BEGIN
        IF EXISTS (SELECT 1 FROM deleted)
            THROW 51002, ''Parking settlement history is immutable.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214200240_ParkingFinancialSettlementV2'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_TicketCollectionTransactionTickets_Immutable] ON [dbo].[TicketCollectionTransactionTickets]
    AFTER UPDATE, DELETE AS
    BEGIN
        IF EXISTS (SELECT 1 FROM deleted)
            THROW 51002, ''Parking settlement history is immutable.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214200240_ParkingFinancialSettlementV2'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261214200240_ParkingFinancialSettlementV2', N'9.0.10');
END;

COMMIT;
GO
