BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216111533_AddPricingSchemeHierarchy'
)
BEGIN
    ALTER TABLE [PricingSchemes] ADD [CategoryId] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216111533_AddPricingSchemeHierarchy'
)
BEGIN
    CREATE TABLE [PricingSchemeCategories] (
        [Id] uniqueidentifier NOT NULL,
        [Name] nvarchar(100) NOT NULL,
        [PricingSchemeType] int NOT NULL,
        [CreatedOnUtc] datetime2 NOT NULL,
        [ModifiedOnUtc] datetime2 NULL,
        CONSTRAINT [PK_PricingSchemeCategories] PRIMARY KEY ([Id]),
        CONSTRAINT [AK_PricingSchemeCategories_Id_PricingSchemeType] UNIQUE ([Id], [PricingSchemeType]),
        CONSTRAINT [CK_PricingSchemeCategories_Type] CHECK ([PricingSchemeType] IN (1, 2, 3))
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216111533_AddPricingSchemeHierarchy'
)
BEGIN
    CREATE INDEX [IX_PricingSchemes_CategoryId_PricingSchemeType] ON [PricingSchemes] ([CategoryId], [PricingSchemeType]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216111533_AddPricingSchemeHierarchy'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [UX_PricingSchemes_CategoryId_Name] ON [PricingSchemes] ([CategoryId], [Name]) WHERE [CategoryId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216111533_AddPricingSchemeHierarchy'
)
BEGIN
    CREATE UNIQUE INDEX [UX_PricingSchemeCategories_Type_Name] ON [PricingSchemeCategories] ([PricingSchemeType], [Name]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216111533_AddPricingSchemeHierarchy'
)
BEGIN
    ALTER TABLE [PricingSchemes] ADD CONSTRAINT [FK_PricingSchemes_Category_Type] FOREIGN KEY ([CategoryId], [PricingSchemeType]) REFERENCES [PricingSchemeCategories] ([Id], [PricingSchemeType]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261216111533_AddPricingSchemeHierarchy'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261216111533_AddPricingSchemeHierarchy', N'9.0.10');
END;

COMMIT;
GO
