# SQL Server migration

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

Startup logs the names of pending migrations. When enabled, EF Core applies them and startup verifies that none remain before running seeding. When disabled, a pending migration stops startup with the setting name and manual migration guidance. A schema that is already up to date proceeds directly to seeding.

Migration and seeding run before the API and its hosted workers start, including with concurrent hosted-service startup enabled. A migration or connectivity error is logged with its original exception and stops startup before seeding. Cancellation interrupts database initialization and prevents workers from starting.

## Manual deployment

Production defaults to applying reviewed migrations separately. Review and back up the database, rehearse against representative data, and schedule a maintenance window. Drain incompatible API and worker instances before changing the schema. Use a single designated migrator for a multi-instance deployment. Run the preflight and upgrade below, then verify migration history, unique indexes, and report totals before starting the API instances.

## Financial integrity upgrade

Apply from the last committed migration, `20260505150257_AddingSuperVisorRecord`, using [preflight SQL](NPARK_FINANCIAL_INTEGRITY_V2_PREFLIGHT.sql) and the [idempotent upgrade](NPARK_FINANCIAL_INTEGRITY_V2.sql). Use SQLCMD with `-b` so an error stops the script. Run against a rehearsal database before rollout and review the database backup and migration history.

- Legacy `ValidExitDate` is backfilled from the calendar date of the original `StartDate`, which was stored as business-local time. Ticket IDs, QR values, original dates, and source relationships stay unchanged.
- Existing entries use `Legacy` confirmation status. Historical ACK and cash payment timestamps remain unknown. A valid legacy cashier-paid flag satisfies the base requirement. Historical exceed Create records retain their legacy paid interpretation. Overdue legacy records still need coverage under the configured policy.
- Base collection items backfill the original `TicketIdSnapshot` into `SourceRecordId`. Exceed items are backfilled only after the existing payment is verified to have the historical matching ID and ticket ID. The migration stops on unresolved references or duplicate financial identities and rolls back. The preflight identifies individual items and collection batches for investigation.
- Review duplicates with finance staff and compare receipts, supervisor batches, and historical sanction references. Preserve the evidence and agree on a reviewed data-repair script for the specific records before restarting migration. Review pre-existing active/archive overlaps and suspicious historical base values individually. Migration leaves historical amounts unchanged.
- The down migration refuses when it would lose acknowledged gate history or transaction metadata or when multiple exceed payments for one ticket cannot be represented in the previous schema. Use a reviewed backup and replay process or a forward repair once the new workflow has been used.
