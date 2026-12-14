BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE TABLE [MembershipHistory] (
        [Id] uniqueidentifier NOT NULL,
        [MembershipId] uniqueidentifier NOT NULL,
        [MemberName] nvarchar(100) NOT NULL,
        [Action] int NOT NULL,
        [RequestId] uniqueidentifier NOT NULL,
        [Fingerprint] varchar(64) NOT NULL,
        [PreviousPricingSchemeId] uniqueidentifier NULL,
        [PreviousPricingSchemeName] nvarchar(100) NULL,
        [PricingSchemeId] uniqueidentifier NOT NULL,
        [PricingSchemeName] nvarchar(100) NOT NULL,
        [PricingSchemePrice] decimal(18,2) NOT NULL,
        [DurationType] int NOT NULL,
        [DurationValue] int NOT NULL,
        [StartTime] time NULL,
        [EndTime] time NULL,
        [PreviousEndDate] datetime2 NULL,
        [PeriodStartDate] datetime2 NOT NULL,
        [NewEndDate] datetime2 NOT NULL,
        [PerformedByUserId] uniqueidentifier NOT NULL,
        [PerformedByName] nvarchar(200) NOT NULL,
        [PerformedAtUtc] datetime2 NOT NULL,
        [BusinessDate] date NOT NULL,
        CONSTRAINT [PK_MembershipHistory] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_MembershipHistory_Period] CHECK ([NewEndDate] > [PeriodStartDate] AND [PricingSchemePrice] >= 0 AND [DurationValue] > 0 AND [DurationType] IN (1,2,3) AND (([Action] = 1 AND [PreviousEndDate] IS NULL AND [PreviousPricingSchemeId] IS NULL) OR ([Action] = 2 AND [PreviousEndDate] IS NOT NULL AND [PreviousPricingSchemeId] IS NOT NULL AND [PeriodStartDate] >= [PreviousEndDate]))),
        CONSTRAINT [FK_MembershipHistory_ParkingMemberships_MembershipId] FOREIGN KEY ([MembershipId]) REFERENCES [ParkingMemberships] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_MembershipHistory_PricingSchemes_PreviousPricingSchemeId] FOREIGN KEY ([PreviousPricingSchemeId]) REFERENCES [PricingSchemes] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_MembershipHistory_PricingSchemes_PricingSchemeId] FOREIGN KEY ([PricingSchemeId]) REFERENCES [PricingSchemes] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_MembershipHistory_Users_PerformedByUserId] FOREIGN KEY ([PerformedByUserId]) REFERENCES [Users] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE TABLE [MembershipSettlements] (
        [Id] uniqueidentifier NOT NULL,
        [RequestId] uniqueidentifier NOT NULL,
        [Fingerprint] varchar(64) NOT NULL,
        [SupervisorUserId] uniqueidentifier NOT NULL,
        [SupervisorName] nvarchar(200) NOT NULL,
        [EmployeeUserId] uniqueidentifier NOT NULL,
        [EmployeeName] nvarchar(200) NOT NULL,
        [GateId] uniqueidentifier NULL,
        [TotalAmount] decimal(21,2) NOT NULL,
        [TransactionCount] int NOT NULL,
        [SettledAtUtc] datetime2 NOT NULL,
        [BusinessDate] date NOT NULL,
        CONSTRAINT [PK_MembershipSettlements] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_MembershipSettlements_Total] CHECK ([TotalAmount] > 0 AND [TransactionCount] > 0),
        CONSTRAINT [FK_MembershipSettlements_ParkingGate_GateId] FOREIGN KEY ([GateId]) REFERENCES [ParkingGate] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_MembershipSettlements_Users_EmployeeUserId] FOREIGN KEY ([EmployeeUserId]) REFERENCES [Users] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_MembershipSettlements_Users_SupervisorUserId] FOREIGN KEY ([SupervisorUserId]) REFERENCES [Users] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE TABLE [MembershipTransactions] (
        [Id] uniqueidentifier NOT NULL,
        [MembershipHistoryId] uniqueidentifier NOT NULL,
        [MembershipId] uniqueidentifier NOT NULL,
        [RequestId] uniqueidentifier NOT NULL,
        [TransactionType] int NOT NULL,
        [Amount] decimal(18,2) NOT NULL,
        [ReceivedByUserId] uniqueidentifier NOT NULL,
        [GateId] uniqueidentifier NULL,
        [PaymentConfirmedAtUtc] datetime2 NOT NULL,
        [BusinessDate] date NOT NULL,
        [SettlementId] uniqueidentifier NULL,
        [SettledAtUtc] datetime2 NULL,
        CONSTRAINT [PK_MembershipTransactions] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_MembershipTransactions_Payment] CHECK ([Amount] > 0 AND [TransactionType] IN (1,2) AND (([SettlementId] IS NULL AND [SettledAtUtc] IS NULL) OR ([SettlementId] IS NOT NULL AND [SettledAtUtc] IS NOT NULL))),
        CONSTRAINT [FK_MembershipTransactions_MembershipHistory_MembershipHistoryId] FOREIGN KEY ([MembershipHistoryId]) REFERENCES [MembershipHistory] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_MembershipTransactions_MembershipSettlements_SettlementId] FOREIGN KEY ([SettlementId]) REFERENCES [MembershipSettlements] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_MembershipTransactions_ParkingGate_GateId] FOREIGN KEY ([GateId]) REFERENCES [ParkingGate] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_MembershipTransactions_ParkingMemberships_MembershipId] FOREIGN KEY ([MembershipId]) REFERENCES [ParkingMemberships] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_MembershipTransactions_Users_ReceivedByUserId] FOREIGN KEY ([ReceivedByUserId]) REFERENCES [Users] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipHistory_BusinessDate_PerformedAtUtc] ON [MembershipHistory] ([BusinessDate], [PerformedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_MembershipHistory_MembershipId] ON [MembershipHistory] ([MembershipId]) WHERE [Action] = 1');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipHistory_MembershipId_PerformedAtUtc] ON [MembershipHistory] ([MembershipId], [PerformedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipHistory_PerformedByUserId] ON [MembershipHistory] ([PerformedByUserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipHistory_PreviousPricingSchemeId] ON [MembershipHistory] ([PreviousPricingSchemeId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipHistory_PricingSchemeId] ON [MembershipHistory] ([PricingSchemeId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE UNIQUE INDEX [IX_MembershipHistory_RequestId] ON [MembershipHistory] ([RequestId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipSettlements_BusinessDate] ON [MembershipSettlements] ([BusinessDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipSettlements_EmployeeUserId_SettledAtUtc] ON [MembershipSettlements] ([EmployeeUserId], [SettledAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipSettlements_GateId_BusinessDate] ON [MembershipSettlements] ([GateId], [BusinessDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE UNIQUE INDEX [IX_MembershipSettlements_RequestId] ON [MembershipSettlements] ([RequestId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipSettlements_SupervisorUserId_SettledAtUtc] ON [MembershipSettlements] ([SupervisorUserId], [SettledAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipTransactions_BusinessDate_TransactionType] ON [MembershipTransactions] ([BusinessDate], [TransactionType]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipTransactions_GateId_SettlementId_BusinessDate] ON [MembershipTransactions] ([GateId], [SettlementId], [BusinessDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE UNIQUE INDEX [IX_MembershipTransactions_MembershipHistoryId] ON [MembershipTransactions] ([MembershipHistoryId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipTransactions_MembershipId] ON [MembershipTransactions] ([MembershipId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipTransactions_PaymentConfirmedAtUtc] ON [MembershipTransactions] ([PaymentConfirmedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipTransactions_ReceivedByUserId_SettlementId_BusinessDate] ON [MembershipTransactions] ([ReceivedByUserId], [SettlementId], [BusinessDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE UNIQUE INDEX [IX_MembershipTransactions_RequestId] ON [MembershipTransactions] ([RequestId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    CREATE INDEX [IX_MembershipTransactions_SettlementId] ON [MembershipTransactions] ([SettlementId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_MembershipHistory_Immutable] ON [dbo].[MembershipHistory]
    AFTER UPDATE, DELETE AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (SELECT 1 FROM deleted)
            THROW 51161, ''Membership records are immutable.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_MembershipSettlements_Immutable] ON [dbo].[MembershipSettlements]
    AFTER UPDATE, DELETE AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (SELECT 1 FROM deleted)
            THROW 51161, ''Membership records are immutable.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    EXEC(N'CREATE TRIGGER [dbo].[TR_MembershipTransactions_Protect] ON [dbo].[MembershipTransactions]
    AFTER INSERT, UPDATE, DELETE AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (
            SELECT 1 FROM deleted d LEFT JOIN inserted i ON i.Id = d.Id
            LEFT JOIN dbo.MembershipSettlements s ON s.Id = i.SettlementId
            WHERE i.Id IS NULL OR d.SettlementId IS NOT NULL OR i.SettlementId IS NULL
               OR i.ReceivedByUserId <> s.EmployeeUserId OR i.SettledAtUtc <> s.SettledAtUtc
               OR EXISTS (SELECT i.GateId EXCEPT SELECT s.GateId)
               OR EXISTS (SELECT i.MembershipHistoryId, i.MembershipId, i.RequestId, i.TransactionType,
                                 i.Amount, i.ReceivedByUserId, i.GateId, i.PaymentConfirmedAtUtc, i.BusinessDate
                          EXCEPT
                          SELECT d.MembershipHistoryId, d.MembershipId, d.RequestId, d.TransactionType,
                                 d.Amount, d.ReceivedByUserId, d.GateId, d.PaymentConfirmedAtUtc, d.BusinessDate))
            THROW 51162, ''Only first settlement of an intact payment is allowed.'', 1;
        IF EXISTS (
            SELECT 1 FROM inserted i JOIN dbo.MembershipHistory h ON h.Id = i.MembershipHistoryId
            LEFT JOIN deleted d ON d.Id = i.Id
            WHERE d.Id IS NULL AND (i.SettlementId IS NOT NULL OR i.MembershipId <> h.MembershipId
                OR i.RequestId <> h.RequestId OR i.TransactionType <> h.[Action] OR i.Amount <> h.PricingSchemePrice
                OR i.ReceivedByUserId <> h.PerformedByUserId OR i.PaymentConfirmedAtUtc <> h.PerformedAtUtc
                OR i.BusinessDate <> h.BusinessDate))
            THROW 51163, ''Membership payment does not match its history.'', 1;
    END');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261214161522_AddMembershipLifecycleFinancialIntegration'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261214161522_AddMembershipLifecycleFinancialIntegration', N'9.0.10');
END;

COMMIT;
GO
