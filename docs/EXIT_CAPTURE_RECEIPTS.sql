BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216192346_ExitCaptureReceipts'
)
BEGIN
    ALTER TABLE [GateOperations] ADD [Source] nvarchar(24) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216192346_ExitCaptureReceipts'
)
BEGIN
    CREATE TABLE [LprCaptureReceipts] (
        [CaptureId] uniqueidentifier NOT NULL,
        [DeviceId] nvarchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
        [ExternalId] uniqueidentifier NULL,
        [GateId] uniqueidentifier NOT NULL,
        [ParkingId] int NOT NULL,
        [ControllerId] int NULL,
        [PlateHash] varchar(64) NOT NULL,
        [ReceivedAtUtc] datetime2 NOT NULL,
        [Mode] nvarchar(16) NOT NULL,
        [Disposition] nvarchar(32) NOT NULL,
        [ReasonCode] nvarchar(100) NULL,
        [TicketId] uniqueidentifier NULL,
        [OperationId] uniqueidentifier NULL,
        [DuplicateOf] uniqueidentifier NULL,
        [LastReplayAtUtc] datetime2 NULL,
        CONSTRAINT [PK_LprCaptureReceipts] PRIMARY KEY ([CaptureId]),
        CONSTRAINT [FK_LprCaptureReceipts_GateOperations_OperationId] FOREIGN KEY ([OperationId]) REFERENCES [GateOperations] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216192346_ExitCaptureReceipts'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_LprCaptureReceipts_DeviceId_ExternalId] ON [LprCaptureReceipts] ([DeviceId], [ExternalId]) WHERE [ExternalId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216192346_ExitCaptureReceipts'
)
BEGIN
    CREATE INDEX [IX_LprCaptureReceipts_DeviceId_GateId_PlateHash_ReceivedAtUtc] ON [LprCaptureReceipts] ([DeviceId], [GateId], [PlateHash], [ReceivedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216192346_ExitCaptureReceipts'
)
BEGIN
    CREATE INDEX [IX_LprCaptureReceipts_OperationId] ON [LprCaptureReceipts] ([OperationId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216192346_ExitCaptureReceipts'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261216192346_ExitCaptureReceipts', N'9.0.10');
END;

COMMIT;
GO
