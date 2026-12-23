-- Read only. Verify the target and inspect all rows, including inactive profiles.
SELECT DB_NAME() DatabaseName, SERVERPROPERTY('ProductVersion') SqlVersion,
       DATABASEPROPERTYEX(DB_NAME(), 'Collation') DatabaseCollation, c.collation_name CurrentCardCollation,
       'Latin1_General_100_CI_AS_KS_WS' ProposedCardCollation
FROM sys.columns c WHERE c.object_id = OBJECT_ID('dbo.ParkingMemberships') AND c.name = 'CardNumber';
DECLARE @ws nvarchar(32) = NCHAR(9)+NCHAR(10)+NCHAR(11)+NCHAR(12)+NCHAR(13)+NCHAR(32)+NCHAR(133)+NCHAR(160)+NCHAR(5760)+NCHAR(8192)+NCHAR(8193)+NCHAR(8194)+NCHAR(8195)+NCHAR(8196)+NCHAR(8197)+NCHAR(8198)+NCHAR(8199)+NCHAR(8200)+NCHAR(8201)+NCHAR(8202)+NCHAR(8232)+NCHAR(8233)+NCHAR(8239)+NCHAR(8287)+NCHAR(12288);
SELECT COUNT_BIG(*) Profiles, COUNT_BIG(CardNumber) Cards, MAX(DATALENGTH(CardNumber)/2) MaxUtf16Length
FROM dbo.ParkingMemberships;
SELECT Id, DATALENGTH(CardNumber)/2 Utf16Length,
       IIF(DATALENGTH(TRIM(@ws FROM CardNumber COLLATE Latin1_General_100_BIN2)) = 0, 1, 0) Blank,
       IIF(DATALENGTH(CardNumber) <> DATALENGTH(TRIM(@ws FROM CardNumber COLLATE Latin1_General_100_BIN2)), 1, 0) Padded
FROM dbo.ParkingMemberships WHERE CardNumber IS NOT NULL AND
    (DATALENGTH(CardNumber) NOT BETWEEN 2 AND 200 OR DATALENGTH(CardNumber) <> DATALENGTH(TRIM(@ws FROM CardNumber COLLATE Latin1_General_100_BIN2)));
-- Return affected primary keys without printing identifiers.
WITH Cards AS (
    SELECT Id, COUNT_BIG(*) OVER (PARTITION BY CardNumber) CurrentMatches,
           COUNT_BIG(*) OVER (PARTITION BY TRIM(@ws FROM CardNumber COLLATE Latin1_General_100_BIN2) COLLATE Latin1_General_100_CI_AS_KS_WS) NormalizedMatches
    FROM dbo.ParkingMemberships WHERE CardNumber IS NOT NULL
)
SELECT * FROM Cards WHERE CurrentMatches > 1 OR NormalizedMatches > 1;
