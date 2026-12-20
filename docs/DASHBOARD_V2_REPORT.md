# NPARK-BE-DASHBOARD-03 implementation report

20 December 2026 · `codex/npark-be-dashboard-03` · Backend

## Recommendation

**Ready for coordinated integration testing. Hold production release.** Admin Dashboard V2 is now the only NPark dashboard. Admission uses one facility lock and a persistent count of authorized entries. Customer payments, settlement evidence and all-date open balances have distinct, navigable populations. The full SQL Server and simulated MQTT run passed 238 of 238 cases against the same build.

Before rollout, migrate Angular, obtain an explicit decision on unavailable capacity and validate peak contention on representative infrastructure. Parallel overview latency exceeded the earlier proposed target. The branch is local and uncommitted. No merge, deployment, firmware work, Angular changes or production data changes were performed.

[API and KPI reference](DASHBOARD_V2.md) · [Breaking changes](API_CONTRACT_CHANGES.md) · [Angular migration](FRONTEND_INTEGRATION.md) · [Tests, build identity and timings](TEST_RESULTS.md)

## Baseline and findings

The reviewed branch `origin/codex/npark-be-dashboard-v2` pointed at `f212755b8c44bd8a10645f124f364d430278a8c1`. [PR 17](https://github.com/LoaiSaberC4r/NPark/pull/17) was already merged. Fetched master `4aa9a6985cd9e80639db284b989324e1abfe3caa` had the same tree. No conflicting master changes were present at inspection. The new branch starts at the reviewed head.

| Confirmed cause | Correction |
|---|---|
| Locks for a gate, cashier, vehicle or card allowed independent entrances to authorize the last space simultaneously. The dashboard could report physical free space while an operation was pending. | Serialize new authorizations across the configuration. Use the same occupancy and commitment projections in the command and overview. |
| Historical fallback dates in financial queries could move undated evidence into a dated customer cohort. Independent ticket calculations and employee lists could disagree. | Use confirmed payment UTC only for dated payments. Derive ticket payment totals, open balances and reporting from the canonical sources. Read actual settlement lines on their own date axis. |
| Missing group keys became omitted filters, which broadened a drill-down to the entire population. An administrative explorer alone would have excluded authorized supervisors. | Add explicit missing-key predicates and scope the finance queries before computing totals, groups, identifiers or pages. |
| The untyped data and filter fields hid real response shapes. Multiple dashboard contracts exposed competing calculations. | Use named section records, typed navigation, route-specific query validation and OpenAPI schemas. Remove the old controller, DTOs, registration, service and former finance queries. |

## Admission and lifecycle

`AdmissionCapacity` reads persisted configuration, `ParkingSessions.Inside` and ticket-backed Pending or Published entry operations. The early transaction-owned exclusive SQL application lock uses `NPark:Entry:admission:{ParkingSystemConfigurationId}` with a ten-second timeout. It precedes new-attempt range checks. The authorization check reenters the lock before persisting a fresh operation, and commit or rollback releases it. The supported singleton configuration writer takes the same key for configuration 1. No client reading can reserve a slot.

Manual, subscriber, hardware-triggered, retry and earlier ticket-based paths are covered. Replays preserve the original operation. A successful correlated ACK counts inside before issuance. Archived successors suppress live duplicates. A successful exit ACK or software completion releases occupancy. Failed, TimedOut and Unknown release commitments without erasing payment evidence. A fresh attempt needs another check. Existing terminal-state and late-ACK handling remains in force. No new outbound MQTT behavior was added.

The [capacity contract](DASHBOARD_V2.md#admission-decisions) lists field definitions and error codes. A reduction never cancels commitments or evicts occupants. Full and over-capacity use occupants plus commitments. Physical percentage uses occupants only. Missing, invalid or conflicting limits block new admissions pending approval. Multiple independent facilities in one database need a separate partitioning policy. TimedOut and Unknown provide operational warnings and cannot establish actual movement.

## Financial integrity and access

The shared `FinancialSources.Query` suppresses superseded base payments before applying dimensions. Base is keyed by original TicketId through request, active and archive stages. Sanctions and membership fees each keep individual transaction IDs. The identity is category plus sourceRecordId. An assessed penalty alone contributes no payment. An immutable parking collection detail wins over a contradictory flag and disagreement is reviewable. Missing confirmation dates remain available to all-date reads. No business timestamp was backfilled.

`Payments` and `SettlementLines` feed the scoped `MoneyRows` queries. Summary, trends, ticket details, balances, employee profiles, gate revenue and membership analytics share the respective payment or receipt evidence. Customer revenue is base plus sanction plus membership. Settled, Unsettled and Unresolved partition the customer cohort at read time. Receipt sums use persisted detail amounts and actual settlement time, with legacy collection time converted from Cairo where necessary. Receipt activity and payment revenue must never be added. Current outstanding uses all-date open payments, including eligible undated payments. Group drill-downs preserve each selected dimension, including null keys. Office means membership without a gate.

FinanceAccess checks the database role and grants against authenticated claims. The operational balance gate check retains supervisor permissions and existing cashier session rules for the widget. Administrative profiles require Read. A supervisor cannot acquire admin details by following a payment ID. Own parking receipt history and request recovery remain separate from scoped line exploration. See the [access matrix](DASHBOARD_V2.md#access-and-protocol).

## Final API and removal evidence

| Disposition | Routes |
|---|---|
| Retain and type | All 22 GETs under `/api/Dashboard/v2`. [Full path, input and result inventory](DASHBOARD_V2.md#inventory) |
| Retain and expand | GET `/api/User/{id}/financial-profile`, GET `/api/Finance/payments/explorer` and GET `/api/Finance/settlements/explorer`. The two explorers use the financial access boundary |
| Introduce | GET `/api/Finance/balances` with paged cashier/gate groups and all-date totals |
| Remove | GET `/api/Dashboard`, GET `/api/Finance/payments`, GET `/api/Finance/unsettled` and GET `/api/Finance/employees`. Use section reads, Payments, Payments with settlementStatus=Unsettled and balances respectively |
| Preserve | GET `/api/Finance/gate-outstanding-balance`, GET `/api/Finance/settlements`, GET `/api/Finance/settlements/{id}` and GET `/api/Finance/settlements/by-request/{requestId}`. POST `/api/Finance/settlements/preview` and POST `/api/Finance/settlements`, existing membership operations and all recovery contracts continue |

The solution-wide search covered tracked and new files. There are no NPark V1 services, aliases, DI registrations, compatibility DTOs or alternate payment-list handlers. A checked-in text export also contained the old controller, DTOs, registration and service. Those sections alone were removed from the export. CRM DashboardController and AdminDashboardDto are independent. Membership's own PaymentFilter still serves its ledger. References to retired paths in NPark tests are negative assertions. OpenAPI verifies absence and the HTTP tests verify the routes no longer resolve.

```powershell
rg -n '\b(IDashboardService|DashboardService|GetDashboardAsync|DashboardDto|GateTicketsSummaryDto|GetFinancePayments|GetEmployeeBalances|FinancePage)\b' --glob '!docs/**'
rg -n 'DashboardController|PaymentFilter' NPark.Api NPark.Application NPark.Infrastructure NPark.Tests
git diff --check
```

## Snapshots, navigation and refresh

A typed response reports when it was generated, whether the data is current, historical or mixed, the actor's access scope, time basis and completeness. Optional data remains nullable. Payment quality identifies undated and ambiguous counts and amounts. Decimal amounts are JSON numbers and hardware command IDs are decimal strings. Counts use `pagination.totalItems`. Page size cannot exceed 100. At a stable state the published population links reproduce counts and whole-population amounts. Separate requests have separate snapshots. The [navigation matrix](DASHBOARD_V2.md#kpi-and-navigation-matrix) identifies links for both parts of compound KPIs.

Historical occupancy uses lifecycle intervals. Legacy local timing is marked. Missing historical capacity, unsupported expiration events and definitive controller connectivity remain unavailable. SignalR invalidation is emitted for committed writes and scoped to authorized audiences. Subscription readiness is communication evidence only. The in-process queue can coalesce or lose hints. Reconnect, rollover and resume must refetch authorized REST state. Dashboard reads have no gate dispatch path.

## Database and performance

There is no schema change, migration, migration script, data rewrite or isolation setting change. EF reported no pending model changes. Existing migrations, startup migration control, RowVersion, constraints, financial uniqueness, resource reservations and command sequencing remain intact.

`DashboardReader.ReadAsync` validates basic inputs before opening a transaction, uses SNAPSHOT where enabled and otherwise SERIALIZABLE. LocalDB reported snapshot isolation OFF. Reads use projections, grouped SQL, bounded pages and capped previews. Ticket money is grouped for the page rather than loaded per ticket. Period breakdowns aggregate financial dimension combinations before constructing groups. No dirty reads are used.

The local review sampled cached SQL Server execution plans and query statistics while disposable test databases were alive. Plans used `IX_GateOperations_TicketIdSnapshot_Type`, `IX_GateOperations_Status_CreatedAtUtc`, `IX_PendingEntryRequests_TicketId` and ticket/archive primary keys. In the timing repeat, a sampled session count reached 672 logical reads and a historical session query reached 34,369. These are per-statement observations, not per-request totals or production estimates. No new index was justified by that fixture alone.

All 238 isolated cases passed, including the one-slot race, permission revocation, receipt ownership, lifecycle transitions, paging, typed schemas and post-commit delivery. Default solution testing separately passed 107 and skipped 131. EF and whitespace checks passed. Overview P95 was 153.2 ms alone and 1,925.5 ms with seven workers sharing the host. A concurrent read, exit and entry took 1,134.1 ms for the initial overlap. See [measurements and limits](TEST_RESULTS.md#performance-and-limits). SERIALIZABLE can block admissions or finance writers during large aggregates. Measure lock waits, deadlocks, admission rejection rates and write latency under same-database load before considering index or isolation changes. The suite is not a production load certification.

## Cutover and rollback

1. Approve the fail-closed policy, review alert thresholds and ensure the site's single configured limit is positive. Resolve package advisories according to the project's release process. Rehearse concurrent read/write load on a representative staging database.
2. Migrate Angular main `c8c8104219ca6839fbd96a30f52a5ea3dce02857` using the [affected consumers and acceptance checks](FRONTEND_INTEGRATION.md#dashboard-v2-and-operational-finance-cutover). Verify Admin, temporary supervisor, office and cashier flows, including session changes and settlement recovery. No browser acceptance was performed here.
3. Coordinate the API and client release. Drain older API writers so no admission can bypass the lock. Keep in-flight request IDs and gate operations, invalidate stale bundles and verify route discovery, current occupancy, outstanding groups and reconnect refresh. Monitor capacity errors, timeouts, SQL waits and settlement discrepancies.
4. If rollback is necessary, pause new admissions, drain requests, preserve the database and audit state and restore the prior matched API and Angular versions together. The older backend lacks this admission guarantee. Keep admissions paused until a safe control is in place. Do not reverse migrations, reset command IDs, discard pending operations, recreate payments or resend terminal commands.

No physical controller, production site or distributed delivery validation was performed. There is no unlimited-capacity assumption, inferred historical configuration series or guaranteed physical position after an uncertain hardware outcome.

## File inventory

Paths are relative to the solution root. The list includes noncompiled documentation and export changes.

### Added

- `NPark.Api/Controllers/DashboardReadController.cs`
- `NPark.Api/Controllers/FinanceExplorerController.cs`
- `NPark.Application/Feature/Dashboard/DashboardContracts.cs`
- `NPark.Application/Feature/Dashboard/FinancialContracts.cs`
- `NPark.Application/Feature/Dashboard/Navigation.cs`
- `NPark.Application/Feature/Dashboard/TicketSession.cs`
- `NPark.Application/Feature/Finance/FinanceFilter.cs`
- `NPark.Application/Services/IAdmissionCapacity.cs`
- `NPark.Infrastructure/Services/AdmissionCapacity.cs`
- `NPark.Infrastructure/Services/ParkingSessions.cs`
- `NPark.Tests/DashboardAdmissionTests.cs`
- `NPark.Tests/Run-IsolatedRegression.ps1`

### Deleted

- `NPark.Api/Controllers/DashboardController.cs`
- `NPark.Application/Feature/Finance/FinanceQueries.cs`
- `NPark.Application/Shared/Dto/GateTicketsSummaryDto.cs`
- `NPark.Infrastructure/Services/DashboardService.cs`

### Updated

- `NPark-Without-BuildingBlock.txt`
- `NPark.Api/Attribute/DashboardOperationFilter.cs`
- `NPark.Api/Controllers/DashboardV2Controller.cs`
- `NPark.Api/Controllers/FinanceController.cs`
- `NPark.Application/Feature/Dashboard/DashboardQuery.cs`
- `NPark.Application/Feature/Finance/FinanceAccess.cs`
- `NPark.Application/Feature/Finance/FinancialSources.cs`
- `NPark.Application/Feature/Finance/ParkingHistory.cs`
- `NPark.Application/Feature/ParkingMembershipsManagement/MembershipLedgerQueries.cs`
- `NPark.Application/Feature/ParkingSystemConfigurationManagement/Command/Update/UpdateParkingConfigurationCommandHandler.cs`
- `NPark.Application/Feature/TicketsManagement/Command/Add/EntryRequestActions.cs`
- `NPark.Application/Feature/TicketsManagement/Command/Add/IssueAutomaticVisitorTicket.cs`
- `NPark.Application/Feature/TicketsManagement/Command/Add/PrepareManualEntry.cs`
- `NPark.Application/Services/EntryPreparationService.cs`
- `NPark.Application/Services/GateOperationService.cs`
- `NPark.Application/Services/IEntryLock.cs`
- `NPark.Infrastructure/Bootstrap/Bootstrap.cs`
- `NPark.Infrastructure/Services/DashboardV2/Activity.cs`
- `NPark.Infrastructure/Services/DashboardV2/Alerts.cs`
- `NPark.Infrastructure/Services/DashboardV2/DashboardCommits.cs`
- `NPark.Infrastructure/Services/DashboardV2/DashboardReader.cs`
- `NPark.Infrastructure/Services/DashboardV2/Explorers.cs`
- `NPark.Infrastructure/Services/DashboardV2/Finance.cs`
- `NPark.Infrastructure/Services/DashboardV2/FinancialAnalytics.cs`
- `NPark.Infrastructure/Services/DashboardV2/Gates.cs`
- `NPark.Infrastructure/Services/DashboardV2/Memberships.cs`
- `NPark.Infrastructure/Services/DashboardV2/OverviewAndTraffic.cs`
- `NPark.Infrastructure/Services/DashboardV2/SessionRows.cs`
- `NPark.Infrastructure/Services/DashboardV2/TrafficAnalytics.cs`
- `NPark.Infrastructure/Services/EntryLock.cs`
- `NPark.Tests/AcknowledgedEntryIntegrationTests.cs`
- `NPark.Tests/DashboardV2Tests.cs`
- `NPark.Tests/DashboardV2Verification.cs`
- `NPark.Tests/EntryPageIntegrationTests.cs`
- `NPark.Tests/FinanceHardeningTests.cs`
- `NPark.Tests/FinanceIntegrationTests.cs`
- `NPark.Tests/MembershipFinanceIntegrationTests.cs`
- `docs/API_CONTRACT_CHANGES.md`
- `docs/DASHBOARD_V2.md`
- `docs/DASHBOARD_V2_REPORT.md`
- `docs/FINANCE_V2_HANDOVER.md`
- `docs/FRONTEND_INTEGRATION.md`
- `docs/TEST_RESULTS.md`
