-- EF upgrade from 20261216192346_ExitCaptureReceipts. Run MEMBERSHIP_GATE_PREFLIGHT.sql first.
-- Set the required filtered-index session options explicitly for sqlcmd and other SQL clients.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    DECLARE @ws nvarchar(32) = NCHAR(9)+NCHAR(10)+NCHAR(11)+NCHAR(12)+NCHAR(13)+NCHAR(32)+NCHAR(133)+NCHAR(160)+NCHAR(5760)+NCHAR(8192)+NCHAR(8193)+NCHAR(8194)+NCHAR(8195)+NCHAR(8196)+NCHAR(8197)+NCHAR(8198)+NCHAR(8199)+NCHAR(8200)+NCHAR(8201)+NCHAR(8202)+NCHAR(8232)+NCHAR(8233)+NCHAR(8239)+NCHAR(8287)+NCHAR(12288);
    IF EXISTS (SELECT 1 FROM dbo.ParkingMemberships WITH (TABLOCKX, HOLDLOCK)
        WHERE CardNumber IS NOT NULL AND (DATALENGTH(CardNumber) NOT BETWEEN 2 AND 200
            OR DATALENGTH(CardNumber) <> DATALENGTH(TRIM(@ws FROM CardNumber COLLATE Latin1_General_100_BIN2))))
        THROW 51205, 'Blank, padded or overlength membership card. Run docs/MEMBERSHIP_GATE_PREFLIGHT.sql.', 1;
    IF EXISTS (SELECT 1 FROM dbo.ParkingMemberships WHERE CardNumber IS NOT NULL
        GROUP BY CardNumber COLLATE Latin1_General_100_CI_AS_KS_WS HAVING COUNT_BIG(*) > 1)
        THROW 51206, 'Duplicate membership card. Run docs/MEMBERSHIP_GATE_PREFLIGHT.sql.', 1;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    DECLARE @var sysname;
    SELECT @var = [d].[name]
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[TicketExceedTransactions]') AND [c].[name] = N'CardNumber');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [TicketExceedTransactions] DROP CONSTRAINT [' + @var + '];');
    ALTER TABLE [TicketExceedTransactions] ALTER COLUMN [CardNumber] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    ALTER TABLE [TicketCollectionTransactions] ADD [GateSettlementId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    DECLARE @var1 sysname;
    SELECT @var1 = [d].[name]
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[ParkingMemberships]') AND [c].[name] = N'CardNumber');
    IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [ParkingMemberships] DROP CONSTRAINT [' + @var1 + '];');
    ALTER TABLE [ParkingMemberships] ALTER COLUMN [CardNumber] nvarchar(100) COLLATE Latin1_General_100_CI_AS_KS_WS NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    ALTER TABLE [MembershipSettlements] ADD [GateSettlementId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    CREATE TABLE [GateSettlements] (
        [Id] uniqueidentifier NOT NULL,
        [RequestId] uniqueidentifier NOT NULL,
        [RequestFingerprint] varchar(64) NOT NULL,
        [GateId] uniqueidentifier NOT NULL,
        [SupervisorUserId] uniqueidentifier NOT NULL,
        [SettledAtUtc] datetime2 NOT NULL,
        [BusinessDate] date NOT NULL,
        [TotalAmount] decimal(21,2) NOT NULL,
        [TransactionCount] int NOT NULL,
        [ReceiptJson] nvarchar(max) NOT NULL,
        CONSTRAINT [PK_GateSettlements] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_GateSettlements_Receipt] CHECK ([TotalAmount] > 0 AND [TransactionCount] > 0 AND ISJSON([ReceiptJson]) = 1),
        CONSTRAINT [FK_GateSettlements_ParkingGate_GateId] FOREIGN KEY ([GateId]) REFERENCES [ParkingGate] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_GateSettlements_Users_SupervisorUserId] FOREIGN KEY ([SupervisorUserId]) REFERENCES [Users] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    CREATE INDEX [IX_TicketCollectionTransactions_GateSettlementId] ON [TicketCollectionTransactions] ([GateSettlementId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    EXEC(N'ALTER TABLE [ParkingMemberships] ADD CONSTRAINT [CK_ParkingMemberships_Card] CHECK ([CardNumber] IS NULL OR (DATALENGTH([CardNumber]) > 0 AND UNICODE(LEFT([CardNumber],1)) NOT IN (9,10,11,12,13,32,133,160,5760,8192,8193,8194,8195,8196,8197,8198,8199,8200,8201,8202,8232,8233,8239,8287,12288) AND UNICODE(RIGHT([CardNumber],1)) NOT IN (9,10,11,12,13,32,133,160,5760,8192,8193,8194,8195,8196,8197,8198,8199,8200,8201,8202,8232,8233,8239,8287,12288)))');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_ParkingMemberships_CardNumber] ON [ParkingMemberships] ([CardNumber]) WHERE [CardNumber] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    CREATE INDEX [IX_MembershipSettlements_GateSettlementId] ON [MembershipSettlements] ([GateSettlementId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    CREATE INDEX [IX_GateSettlements_GateId_SupervisorUserId_SettledAtUtc] ON [GateSettlements] ([GateId], [SupervisorUserId], [SettledAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    CREATE UNIQUE INDEX [IX_GateSettlements_RequestId] ON [GateSettlements] ([RequestId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    CREATE INDEX [IX_GateSettlements_SupervisorUserId] ON [GateSettlements] ([SupervisorUserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    ALTER TABLE [MembershipSettlements] ADD CONSTRAINT [FK_MembershipSettlements_GateSettlements_GateSettlementId] FOREIGN KEY ([GateSettlementId]) REFERENCES [GateSettlements] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    ALTER TABLE [TicketCollectionTransactions] ADD CONSTRAINT [FK_TicketCollectionTransactions_GateSettlements_GateSettlementId] FOREIGN KEY ([GateSettlementId]) REFERENCES [GateSettlements] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    EXEC(N'CREATE TRIGGER dbo.TR_GateSettlements_Immutable ON dbo.GateSettlements
    AFTER UPDATE, DELETE AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (SELECT 1 FROM deleted)
            THROW 51207, ''A gate handover is immutable.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223105219_MembershipGateSettlement'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223105219_MembershipGateSettlement', N'9.0.10');
END;

COMMIT;
GO

