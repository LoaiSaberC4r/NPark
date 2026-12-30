# SQL Server migration

## Entry page integrity

Migration `20261216150105_EntryPageIntegrity` follows `20261216111533_AddPricingSchemeHierarchy`. The [idempotent delta](ENTRY_PAGE_INTEGRITY.sql) requires that baseline. The EF design-time factory accepts `NPARK_EF_CONNECTION`. The existing `Database:ApplyMigrationsOnStartup` behavior is unchanged. Use one coordinated upgrade and keep old writers offline until all application instances use the new code.

### Review before upgrade

1. Back up and rehearse on a restored copy. With an authorized read-only account, run [ENTRY_PREFLIGHT.sql](ENTRY_PREFLIGHT.sql) against the target database. Restrict the ID results to the operations and finance reviewers. Repeat with writers paused immediately before the upgrade.
2. The first result set inventories occupancy. A repeated owner blocks migration with SQL error `51110`. An occupied gate without a resolvable owner, or an owner on a free gate, blocks with `51111`. Missing times remain nullable. Check roles and assignments too, particularly legacy Admin or Supervisor occupancies. Free gates with old logout timestamps are allowed.
3. For each conflict, preserve a copy of the original IDs, state, time and audit evidence. Verify each physical station and cashier with the shift supervisor. Have the administrator approve a per-gate plan in writing. Use an authorized owner logout where ownership is established. If the legacy data prevents logout, escalate for a separately reviewed, audited correction with explicit expected original values and a rollback record. Never choose a winner by age. Verify the post-state against the approved plan and rerun the diagnostics.
4. The second result set groups active tickets, reserved entries and positive paid unissued requests by normalized plate. The group ID is an opaque record ID for correlation only. Investigate collisions before enabling entry writes. Validate physical presence, completion and exit evidence. Recover the original request, or finish the legitimate exit through the normal workflow. Escalate unresolved or duplicate charges to finance for an approved case-specific decision. Do not delete, archive, charge again or change settlement history as a cleanup step.
5. The third result set flags missing payment attribution, including historical rows. Finance V2 determines settlement and precedence. A payment with no recorded gate cannot safely be included in a gate read. A missing employee on an attributable payment is included as requiring review.
6. After approval and a clear preflight, run the reviewed delta once using a SQL Server client that stops on errors. Verify the history row and indexes. Have cashiers with an existing occupancy select the same gate again to receive a session grant. A pre-upgrade JWT cannot release a gate. Verify authorized read, same-gate replay and logout before reopening traffic.

### Schema and locking

| Object | Impact |
|---|---|
| `ParkingGate.OccupancyId`, `ParkingGate.OccupancySessionId` | Nullable uniqueidentifiers without backfill. The first is an EF concurrency token. The second keeps replays within a login idempotent. New grants are issued on acquisition and when the same cashier resumes from another login. |
| `IX_ParkingGate_OccupiedBy` | Unique on `OccupiedBy` where `IsOccupied = 1 AND OccupiedBy IS NOT NULL`. Existing assignment and gate type/number indexes remain. |
| `IX_Tickets_BasePaymentGateId_BasePaymentConfirmedAtUtc`, `IX_TicketArchive_BasePaymentGateId_BasePaymentConfirmedAtUtc` | Nonunique payment gate and confirmation time indexes for positive prices with a recorded payment gate. Allow index build time, storage and SQL Server schema locks. |
| `IX_PendingEntryRequests_Status` | Nonunique partial index for positive unreserved requests with status other than Issued (4). Includes vehicle, confirmation timestamp, gate and user. |
| Existing `IX_PendingEntryRequests_SubscriberVehicleKey` | The same filtered unique key protects every newly reserved known plate. Old keys stay intact. SQL Server uses the existing binary comparison for legacy reservations and active tickets. |

SQL Server must allow transaction-owned `sys.sp_getapplock` for the application account. Occupancy locks are taken in user-then-gate order. Entry locks use a digest of the normalized UTF-16 vehicle identity. Serializable preparation checks live tickets with null end dates, pending reservations and unresolved payments. The existing request and ticket row versions, controller and ticket reservations, foreign keys, unique client and attempt keys, QR indexes and unique settlement detail key remain in place. No new active-ticket uniqueness constraint is imposed on legacy data. All supported entry writers use preparation and atomic issuance. Direct database writes bypass that workflow.

### Verification and rollback

```powershell
dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --configuration Release --no-build
dotnet ef migrations script 20261216111533_AddPricingSchemeHierarchy 20261216150105_EntryPageIntegrity --idempotent --project NPark.Infrastructure --startup-project NPark.Api --configuration Release --no-build --output docs/ENTRY_PAGE_INTEGRITY.sql
```

For an approved rollback, pause writers, resolve active occupancies by authorized logout, invalidate outstanding gate sessions through the operational process and retain evidence. Review a reverse EF script to the previous migration on a restored copy. Down drops only the four new indexes and two nullable columns. It discards session grants and removes the unique owner guarantee. Existing occupancy fields, vehicle keys, operational rows and payments remain. Old application versions lack the new duplicate and stale logout safeguards. Avoid mixed-version operation.

## NPARK-HPR-001 · Pricing hierarchy

Migration `20261216111533_AddPricingSchemeHierarchy` follows `20261214200240_ParkingFinancialSettlementV2`. Use the [idempotent SQL Server delta](PRICING_SCHEME_HIERARCHY.sql) on databases already at that baseline. It does not install missing prerequisites. The design-time factory supports `NPARK_EF_CONNECTION`. The existing `Database:ApplyMigrationsOnStartup` policy remains intact, including disabled-by-default production startup migrations.

### Schema and preservation

| Object | Change |
|---|---|
| `PricingSchemeCategories` | UUID primary key `Id`, required `Name nvarchar(100)` and `PricingSchemeType int`, required `CreatedOnUtc datetime2` and nullable `ModifiedOnUtc datetime2` |
| `CK_PricingSchemeCategories_Type` | Restricts values to 1, 2, 3 |
| `AK_PricingSchemeCategories_Id_PricingSchemeType` | Alternate principal key on ID and type |
| `UX_PricingSchemeCategories_Type_Name` | Unique parent name per type using database collation |
| `PricingSchemes.CategoryId` | Nullable uniqueidentifier without a default or backfill |
| `IX_PricingSchemes_CategoryId_PricingSchemeType` | Supports the composite relationship |
| `UX_PricingSchemes_CategoryId_Name` | Unique for `CategoryId IS NOT NULL` only |
| `FK_PricingSchemes_Category_Type` | (`CategoryId`, `PricingSchemeType`) references (`Id`, `PricingSchemeType`) with SQL Server NO ACTION |

The mapping uses existing assembly configuration discovery. Both entities use audit fields without soft-delete filtering. The EF model snapshot also reorders two existing index declarations without changing their SQL. The migration leaves type and financial checks in place. All existing leaves start standalone. It inserts no categories and rewrites no pricing IDs, prices, names, membership validity, orders, pending requests, tickets, archives, payments or settlements.

### Preflight and deployment

1. Confirm the target instance, database, current migration history and deployment window. Rehearse on a restored copy. Take a verified restorable backup with the database owner before applying schema changes. Record baseline counts, scheme IDs, names, amounts, membership references, order positions and payment totals for comparison.
2. Use a deployment identity with permission to create the table, constraints and indexes, alter `PricingSchemes` and update migration history. Check available space and allow for schema locks and index builds. Pause competing migrations and application writers during deployment.
3. Run these read-only checks. On first application the last migration should be ParkingFinancialSettlementV2, both new objects should be absent and the invalid type query should return no rows. Investigate any partial deployment or unexpected migration history before proceeding.

```sql
SELECT DB_NAME() AS TargetDatabase, SERVERPROPERTY('ServerName') AS TargetInstance;
SELECT TOP (3) MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId DESC;
SELECT OBJECT_ID(N'dbo.PricingSchemeCategories') AS CategoryTable,
       COL_LENGTH(N'dbo.PricingSchemes', N'CategoryId') AS AssignmentColumn;
SELECT Id, Name, Salary, PricingSchemeType FROM dbo.PricingSchemes ORDER BY Id;
SELECT Id FROM dbo.PricingSchemes WHERE PricingSchemeType NOT IN (1,2,3);
SELECT Id, PricingSchemeId, EndDate FROM dbo.ParkingMemberships ORDER BY Id;
SELECT Id, PricingSchemaId, [Count] FROM dbo.OrderPricingSchemas ORDER BY [Count];
SELECT COUNT_BIG(*) AS Payments, SUM(Amount) AS Total FROM dbo.MembershipTransactions;
```

4. Apply the reviewed SQL before starting the upgraded API, using a client that understands `GO` and stops on errors. Keep quoted identifiers enabled for the filtered index. Example for a disposable rehearsal database with integrated authentication follows.

```powershell
sqlcmd -S '(localdb)\NParkHPR001' -E -b -I -d NParkHPR001_Rehearsal -i docs/PRICING_SCHEME_HIERARCHY.sql
```

5. Confirm one history row, a trusted FK, enabled indexes and unchanged baseline data. Immediately after initial migration, both counts below should be zero. Re-execution on a migrated schema skips the recorded migration and preserves later category assignments.

```sql
SELECT COUNT(*) AS HistoryRows FROM dbo.__EFMigrationsHistory
WHERE MigrationId = N'20261216111533_AddPricingSchemeHierarchy';
SELECT COUNT(*) AS Parents FROM dbo.PricingSchemeCategories;
SELECT COUNT(*) AS Assigned FROM dbo.PricingSchemes WHERE CategoryId IS NOT NULL;
SELECT name, is_disabled, is_not_trusted, delete_referential_action_desc
FROM sys.foreign_keys WHERE name = N'FK_PricingSchemes_Category_Type';
SELECT name, is_disabled, is_unique, filter_definition FROM sys.indexes
WHERE name IN (N'UX_PricingSchemeCategories_Type_Name', N'UX_PricingSchemes_CategoryId_Name',
               N'IX_PricingSchemes_CategoryId_PricingSchemeType');
```

Regenerate from the repository root after a Release build.

```powershell
dotnet ef migrations script 20261214200240_ParkingFinancialSettlementV2 20261216111533_AddPricingSchemeHierarchy --idempotent --project NPark.Infrastructure --startup-project NPark.Api --configuration Release --no-build --output docs/PRICING_SCHEME_HIERARCHY.sql
```

### Rollback and recovery

**Destructive rollback requires explicit approval and a verified backup.** Down removes the relationship, parent table, indexes and assignment column. It permanently loses all categories and assignments created since deployment. Export them before rollback if needed. Reapplying the migration cannot reconstruct them. Duplicate leaf names may become ambiguous in older clients. Coordinate application compatibility, stop writes and review those names before any downgrade. Prefer a forward correction when possible. The down/up rehearsal used only an isolated test database. See [verification](TEST_RESULTS.md).

## Parking Finance V2

The 15 December hardening adds no schema migration, role, backfill or repair. Use the existing V2 delta. The [diagnostics](PARKING_FINANCE_DIAGNOSTICS.sql) accept the membership baseline and V2. They compile the optional V2 timestamp and mode checks only when both columns exist.

On an authorized isolated copy, compare issued confirmations with successor amounts, cashier, gate, mode, timestamp and any pre-issuance settlement. Review missing payments, status/flag conflicts, gate configuration mismatches, employee line discrepancies, orphan details and settlement snapshot drift. Previous-day funds and historical configuration changes are informational. A returned row does not authorize a correction. Preserve the original evidence and obtain a business decision on ambiguous attribution. Run large diagnostics separately from time-sensitive tests. The full scan, ordering and Cairo date conversion can compete for SQL memory.

Apply [PARKING_FINANCE_V2.sql](PARKING_FINANCE_V2.sql) from `20261214161522_AddMembershipLifecycleFinancialIntegration` to `20261214200240_ParkingFinancialSettlementV2`. Use that delta only on the stated baseline or a database already carrying this migration. Install earlier migrations in order first. The six nullable fields preserve existing rows. The new request index is filtered and unique. The gate/collector/date index supports history. Three SQL triggers reject updates and deletes of existing parking headers, lines and items. Existing detail uniqueness and row versions remain. EF writes an explicit archive collection flag and leaves the SQL default intact.

1. Verify backups, restore to an isolated environment, inspect migration history and run [read-only diagnostics](PARKING_FINANCE_DIAGNOSTICS.sql). Use a consistent snapshot. Review unknown scope, mismatched status and duplicate identities with the finance owner. Do not auto-repair. Validate Cairo timezone support on API and SQL hosts.
2. Review the SQL generated by the commands below. Test it twice on the restored copy. Check the history row, six columns, indexes, three triggers, unchanged legacy identities, foreign keys and values. Confirm the application identity can acquire SQL transaction application locks. Scope deployment DDL authority separately.
3. Coordinate writer cutover. Drain financial writes, apply the reviewed SQL with `sqlcmd -b -I` or the existing EF migration workflow, verify history, then start the updated API instances. Keep `Database:ApplyMigrationsOnStartup` unchanged. When disabled, apply migrations before starting the API. Never use database recreation for deployment.
4. Refresh authentication after role or permission changes. Verify payment and settlement totals for the same population, sample prior-date balances and receipt recovery before routing new clients to V2. Keep original collection endpoints available during migration.
5. Prefer roll-forward. Before V2 use, EF Down removes the additive fields, indexes and triggers. It refuses when a new request, observed sanction date or payment snapshot exists (SQL 51003). After use, retain the database and fix the API forward. A rollback that loses request evidence or restores old writer behavior can invalidate recovery. Preserve the original backups and reconcile any in-flight responses.

```powershell
dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build
dotnet ef migrations script 20261214161522_AddMembershipLifecycleFinancialIntegration 20261214200240_ParkingFinancialSettlementV2 --idempotent --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build --output docs/PARKING_FINANCE_V2.sql
```

## Membership lifecycle upgrade

Target SQL Server at `20261201143440_AddAcknowledgedEntryTicketIssuance`. Upgrade to `20261214161522_AddMembershipLifecycleFinancialIntegration` using [the reviewed idempotent script](MEMBERSHIP_LIFECYCLE_UPGRADE.sql). It is a delta from the ACK baseline. Establish earlier migrations separately if the target is older. EF tools use `NPark.Infrastructure`, `NPark.Api` and `NParkDBContext`. Generate the script after a Release build.

```powershell
dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build
dotnet ef migrations script 20261201143440_AddAcknowledgedEntryTicketIssuance 20261214161522_AddMembershipLifecycleFinancialIntegration --idempotent --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build --output docs/MEMBERSHIP_LIFECYCLE_UPGRADE.sql
```

The upgrade adds `MembershipHistory`, `MembershipTransactions` and `MembershipSettlements`. Only the new tables receive constraints, triggers and indexes. No old table, validity date, ticket, payment, settlement or attachment requires conversion. EndDate and ModifiedOnUtc are EF concurrency tokens on existing membership columns. The new nullable SettlementId is a concurrency token on payments. The script records the migration in EF history. Permission and role seeders run at application startup.

### Coordinated cutover

1. Confirm the target server and database, ACK migration, appropriate SQL Server compatibility and `Africa/Cairo` timezone data. Capture row counts, membership IDs and dates, ticket and sanction totals, settlement balances and pending commands. Take a full database backup and a matching media backup. Rehearse restore and migration on an isolated copy. Retain transaction log recovery points.
2. Validate the [new web client requirements](FRONTEND_INTEGRATION.md#membership-payments-and-settlement) in staging. Schedule a maintenance window. Drain active writers and prevent old API instances and old forms from accepting purchases or edits. Do not let mixed versions write memberships.
3. Use an authorized migration account with DDL rights. Inspect the delta. Use a SQL client that handles GO, stops on errors and enables QUOTED_IDENTIFIER for the filtered unique index. An example against an approved staging target is `sqlcmd -S "$env:STAGING_SERVER" -d "$env:STAGING_DATABASE" -E -b -I -i docs/MEMBERSHIP_LIFECYCLE_UPGRADE.sql`. The application account needs normal EF write access and transaction-owned `sys.sp_getapplock` support. Restrict DDL, direct ledger writes and trigger administration.
4. Confirm the new EF migration, 12 restrictive foreign keys, three enabled protection triggers and the unique request, creation and history-to-payment indexes. Check old data against the preflight. Before new writes all three tables should be empty. Never populate them from historic audit logs or current plan prices.
5. Start the upgraded API. Keep `Database:ApplyMigrationsOnStartup` under the existing deployment policy. Startup checks pending migrations before seeding and worker initialization. Disabled automatic migration blocks a stale database. Enabled migration applies and verifies the pending list. The usual non-destructive seeding adds Admin renewal, history and system finance access and Supervisor membership settlement. Review role mappings and permission IDs before rollout. Confirm employee Create, Update, Read, renewal and history assignments individually. Renew JWTs after seeding.
6. Activate the compatible client with the backend. Verify profile edits, new receipts, exact-expiration renewal, permission denials, employee vs supervisor scopes, dashboard totals and a complete handover in staging. At cutover reconcile the first authorized real operations. Monitor failed confirmations, retry conflicts, lock waits, retained uploads, mismatched batch totals and outstanding cash.

### Rollback and reconciliation

If acceptance fails, suspend membership writes and preserve the schema, evidence, application logs, media and all accepted receipts. Prefer a forward correction. Keep legacy edit and purchase paths disabled even when rolling back unrelated application traffic. Restore a pre-release backup only in an isolated recovery environment for comparison. Never discard transactions accepted after that backup. The migration refuses a downgrade when history or settlements exist. No destructive downgrade is part of the rollout procedure.

Run these read-only checks after activating writes. Both result sets should be empty. Use the original receipt IDs when investigating.

```sql
SELECT h.Id, h.RequestId, h.PricingSchemePrice, t.Amount
FROM dbo.MembershipHistory h
LEFT JOIN dbo.MembershipTransactions t ON t.MembershipHistoryId = h.Id
WHERE (h.PricingSchemePrice > 0 AND t.Id IS NULL)
   OR (h.PricingSchemePrice = 0 AND t.Id IS NOT NULL)
   OR h.PricingSchemePrice <> t.Amount OR h.RequestId <> t.RequestId;

SELECT s.Id, s.TotalAmount, SUM(t.Amount) AS PaymentSum,
       s.TransactionCount, COUNT(t.Id) AS PaymentCount
FROM dbo.MembershipSettlements s
LEFT JOIN dbo.MembershipTransactions t ON t.SettlementId = s.Id
GROUP BY s.Id, s.TotalAmount, s.TransactionCount
HAVING s.TransactionCount <> COUNT(t.Id) OR s.TotalAmount <> SUM(t.Amount);
```

## ACK-based ticket issuance

The pricing baseline is `20261201132947_SeparatePricingSchemeTypes`. Migration `20261201143440_AddAcknowledgedEntryTicketIssuance` adds `PendingEntryRequests`, `PendingEntryAttachments` and nullable entry request and retry identifiers on `GateOperations`. Historical tickets, operations, collections and the existing command sequence are preserved. The new schema includes row versions, unique request, ticket, QR, event and attempt identities, and filtered unique resource reservations. Foreign keys link requests to the gate, actor, settlement collector and hardware event and link attempts and attachments to the entry request. Capture IDs remain traceable across active and archived captures.

```powershell
dotnet ef migrations script 20261201132947_SeparatePricingSchemeTypes 20261201143440_AddAcknowledgedEntryTicketIssuance --idempotent --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build --output AddAcknowledgedEntryTicketIssuance.sql
```

1. Back up SQL Server and the ticket media folder. Rehearse on a restored copy with existing pricing data and legacy pending tickets.
2. Stop all application and MQTT workers during deployment. Earlier workers assume a ticket exists for every Entry operation. Freeze intake and record the operation state before the transition.
3. Run the generated script with `QUOTED_IDENTIFIER ON` and fail-on-error handling, for example `sqlcmd -b -I`. Verify the expected migration is last in `__EFMigrationsHistory`. The existing `Database:ApplyMigrationsOnStartup` setting keeps its behavior.
4. Roll out compatible Angular and backend versions together. Verify the registered entrance controller, persistent media volume, ACK subscription and status polling before resuming requests. Review old in-flight operations using the normal recovery rules.

Schema rollback is allowed while `PendingEntryRequests` is empty. The down migration throws SQL error `51000` once any entry request exists, including issued, unpaid or failed requests. Use a forward fix or an approved recovery plan that preserves gate, media and payment history. Keep older workers offline once the new workflow has created entry requests.

## Pricing category separation

The baseline is `20261126140423_AddGateOperationCompletionMode`. Migration `20261201132947_SeparatePricingSchemeTypes` adds a nullable `PricingSchemes.PricingSchemeType`, classifies historical rows, and then makes the column required. It has no default. Check constraints enforce the category values, legacy flags and pricing fields. The migration also indexes the category and enforces distinct positive Exit Order positions. Existing foreign keys and `decimal(18,2)` prices are retained.

### Preflight and approval

1. Run the [read-only pricing preflight](PRICING_SCHEME_TYPES_PREFLIGHT.sql) against the intended database. Save the result with the change record. It lists pricing scheme IDs, flags, durations, amounts and counts for membership, Exit Order and deprecated configuration references. A second result lists affected Exit Order rows with duplicate or non-positive positions.
2. Entrance backfills from the entrance flag, compatible fixed-price fields and zero membership or order references. Repeated valid hourly tiers backfill to Exit if they have no membership references. Compatible non-repeated pricing linked to memberships backfills to Subscription when there are no Exit Order references. A deprecated global configuration reference contributes only diagnostic evidence.
3. Resolve conflicts with the parking business owner. Review usage and supporting records, and obtain a specific approved data correction before a conflicting row or order can be migrated. The migration leaves conflicting tariffs, relationships, membership dates and amounts intact. If a compatible unused non-repeated scheme is confirmed as Subscription, record the approval and populate the session table below. An approval cannot override conflicting flags, durations or relationships.
4. Back up the database and rehearse the script on a restored copy. Stop writers and incompatible application instances for the schema transition. Rerun preflight before the actual migration.

Generate the guarded script from the backend repository:

```powershell
dotnet ef migrations script 20261126140423_AddGateOperationCompletionMode 20261201132947_SeparatePricingSchemeTypes --idempotent --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build --output SeparatePricingSchemeTypes.sql
```

For a reviewed unused Subscription candidate, use this template in one SQLCMD session with the generated script. Replace the sample GUID with the approved ID and add a row per approval. Run the wrapper with `sqlcmd -b`, or run the script with equivalent stop-on-error handling. Keep the session open from the approval insert through migration. A startup migration has its own session and cannot see this table.

```sql
:ON ERROR EXIT
CREATE TABLE #NParkApprovedPricingSubscriptions (PricingSchemeId uniqueidentifier NOT NULL PRIMARY KEY);
INSERT #NParkApprovedPricingSubscriptions VALUES ('00000000-0000-0000-0000-000000000000');
GO
:r SeparatePricingSchemeTypes.sql
```

`51120` identifies the first unresolved tariff and its relationship counts. `51121` identifies an invalid approval. `51122` identifies an invalid Exit Order position. EF applies the staged work in a transaction. When running the generated SQL with a fail-fast client, the failed session must end or roll back before retry. Confirm that the previous migration remains the last applied entry after failure. Run preflight for the complete list, then apply the reviewed remediation and rerun the generated script.

### Deployment and rollback

Verify that the latest migration appears in `__EFMigrationsHistory`, the model has no pending changes and all pricing selections and representative transactions work in the target environment. `Database:ApplyMigrationsOnStartup` keeps its existing behavior. Apply approved unused-plan mappings in a reviewed manual session before starting the application. Use matching backend binaries during the schema transition. Old clients can continue the valid legacy pricing payloads but need the configuration selector removed for the updated workflow. Confirm that Entrance pricing administrators have the `Create` permission.

The migration preserves stored global configuration references through schema upgrade and rollback. The upgraded API returns a null ID and an empty name, and the next successful configuration save clears the old association. Until that save, the retained foreign key may prevent deleting the previously selected tariff.

Prefer keeping the migrated schema and correcting a forward deployment issue. If schema rollback is required, stop writers, back up current data and generate a reverse script using the same EF command with the migration IDs reversed and without `--idempotent`. The down migration removes the category column and new constraints and indexes. It preserves all tariff, membership, order, ticket and financial rows. An application save that cleared a deprecated global reference is a data change outside the migration. If older binaries need that reference, recover it only from the reviewed backup or change record. Older binaries can again accept incompatible pricing operations and cannot safely serve pricing writes without operational controls.

## Startup configuration

`Database:ApplyMigrationsOnStartup` controls whether the API applies pending EF Core migrations at startup.

| Environment | Automatic startup migration |
|---|---|
| Default or missing setting | Disabled |
| Development | Enabled |
| Testing | Enabled |
| Production | Disabled |

Override the setting with the environment variable `Database__ApplyMigrationsOnStartup`. For IIS, place the variable under the ASP.NET Core Module's `<aspNetCore><environmentVariables>` section in `web.config`, then recycle the app to load the new configuration.

```xml
<environmentVariable name="Database__ApplyMigrationsOnStartup" value="true" />
```

The HTTP host starts independently of SQL Server. While [readiness](API_CONTRACT_CHANGES.md#database-startup-readiness) is pending, business requests receive 503 and database-dependent workers wait. Temporary SQL connectivity failures during the probe or read-only migration check are retried indefinitely until shutdown. Each delay starts after the failed attempt. The probe uses the configured credentials and transport settings without pooling. Normal application timeouts are unchanged.

| `Database:StartupRetry` key | Default seconds | Accepted seconds |
|---|---:|---:|
| `IntervalSeconds` | 5 | 1–3600 |
| `ConnectionTimeoutSeconds` | 5 | 1–60 |
| `LogWarningIntervalSeconds` | 30 | 1–86400 |

Missing values use the defaults. Invalid values log a warning and fall back individually. Use double underscores for environment overrides such as `Database__StartupRetry__IntervalSeconds`. The first connectivity failure logs immediately. Continued warnings are throttled.

After connectivity returns, the same process checks pending migrations and logs their names. When enabled, EF Core can provision the missing database, applies pending migrations and verifies none remain. An up-to-date database skips migration. Transactional historical gate reservation repair then precedes permission, role, role-permission and user seeding. Only successful completion releases workers and business requests. Shutdown cancels outstanding waits and database work.

Pending migrations with automatic migration disabled, authentication or configuration errors, unknown failures and failures during writes leave the host live with failed readiness. Inspect the critical log, resolve the cause and verify any partial writes before starting a new instance. No writes are replayed. Readiness is local to each IIS process. Coordinate upgrades and overlapping recycles to avoid concurrent writers.

MQTT consumers wait for readiness before subscribing. Events sent during startup can be missed if devices or the existing broker session do not retain or resend them. Existing ACK, session and delivery policies remain in force.

## Manual deployment

Production defaults to applying reviewed migrations separately. Review and back up the database, rehearse against representative data, and schedule a maintenance window. Drain incompatible API and worker instances before changing the schema. Use a single designated migrator for a multi-instance deployment. Run the preflight and upgrade below, then verify migration history, unique indexes, and report totals before starting the API instances.

## Financial integrity upgrade

Apply from the last committed migration, `20260505150257_AddingSuperVisorRecord`, using [preflight SQL](NPARK_FINANCIAL_INTEGRITY_V2_PREFLIGHT.sql) and the [idempotent upgrade](NPARK_FINANCIAL_INTEGRITY_V2.sql). Use SQLCMD with `-b` so an error stops the script. Run against a rehearsal database before rollout and review the database backup and migration history.

- Legacy `ValidExitDate` is backfilled from the calendar date of the original `StartDate`, which was stored as business-local time. Ticket IDs, QR values, original dates, and source relationships stay unchanged.
- Existing entries use `Legacy` confirmation status. Historical ACK and cash payment timestamps remain unknown. A valid legacy cashier-paid flag satisfies the base requirement. Historical exceed Create records retain their legacy paid interpretation. Overdue legacy records still need coverage under the configured policy.
- Base collection items backfill the original `TicketIdSnapshot` into `SourceRecordId`. Exceed items are backfilled only after the existing payment is verified to have the historical matching ID and ticket ID. The migration stops on unresolved references or duplicate financial identities and rolls back. The preflight identifies individual items and collection batches for investigation.
- Review duplicates with finance staff and compare receipts, supervisor batches, and historical sanction references. Preserve the evidence and agree on a reviewed data-repair script for the specific records before restarting migration. Review pre-existing active/archive overlaps and suspicious historical base values individually. Migration leaves historical amounts unchanged.
- The down migration refuses when it would lose acknowledged gate history or transaction metadata or when multiple exceed payments for one ticket cannot be represented in the previous schema. Use a reviewed backup and replay process or a forward repair once the new workflow has been used.
