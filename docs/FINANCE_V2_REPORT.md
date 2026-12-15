# NPARK-FIN-V2 final backend review

## Hardening review · 15 December 2026

Reviewed [PR #12](https://github.com/LoaiSaberC4r/NPark/pull/12) at `02a628949a515c6fba4b9fa27bb047500f66d94b` on `codex/financial-management-v2`. Local HEAD and the remote branch agreed before implementation. The hardening is incremental and backend only. No schema change, backfill, package change, new administrative privilege or modification of physical gate behavior is required.

| Finding | Correction and release evidence |
|---|---|
| A lost cashier response became unrecoverable after archival. | [VerifyBasePayment](FINANCE_V2_HANDOVER.md#base-payment-recovery) reads a single consistent active/archive identity. It returns positive confirmed evidence only to the original cashier and gate. The HTTP race and post-settlement checks preserve UTC, amount, mode, payment identity and archive row version. |
| Damaged flags could hide a payment or expose it to another quote. | Block pricing and confirmation when the ticket, entry or existing settlement shows an earlier payment. Keep an issued payment with a missing or unpaid successor visible once for review. The synthetic orphan and inconsistent-flag case returns 60 for three distinct 20 payments and zero eligible selections. |
| Legacy views could still list settled records with stale flags. | Outstanding lists consult settlement detail. Legacy and V2 share transaction locks, writer and unique source keys. In the drift test daily base 30, sanction 25 and entrance 20 leave three immutable details totaling 75. Neither generation can collect them again. |
| The exit overview could disclose other gates. Global overviews accepted an ordinary ticket-read claim. | Gate-bound traffic and detail filters, restricted admin reads and explicit collection permission checks. The JWT integration case verifies cross-gate isolation, admin payment visibility and denial of supervisor-only actions and receipt access. |
| A bounded selection could scan unrelated payment tables. | Push IDs into the relevant sources. Aggregate employee totals and group count together. Aggregate durations and exit counts in SQL. Maintain serializable financial reads and existing transaction locks. See [measurements](#performance-and-concurrency). |

### Acceptance review

| Criteria | Revalidation |
|---|---|
| AC-01–05 | Positive source identity, immutable quote and payment, previous-day discovery, paid entry through issuance, pending/active/archive precedence, and archived exit collection. |
| AC-06–08 | Read-only scoped preview, exact decimal total, single employee and gate, and rollback on a forced mixed-line failure. |
| AC-09–11 | Same-ID replay, new-ID contenders, legacy/V2 contention, settlement lookup after restart, concurrent verification during exit, and lost-response recovery after settlement. |
| AC-12–14 | Snapshot pricing after configuration changes, role and gate denials, original-supervisor history, confirmed payment totals and independent settlement dates. |
| AC-15–18 | Membership in gate and office scopes, legacy migrations with seeded rows, retained response shapes, coordinated strict routes and Cairo DST boundaries. |
| AC-19–20 | [Regression results](TEST_RESULTS.md) and [Angular contract, examples and client acceptance tests](FINANCE_V2_HANDOVER.md). Angular execution remains a frontend rollout step. |

The findings table below follows the supplied FIN identifiers. The brief did not assign FIN-013 or FIN-019. No additional refund, reversal or supervisor reassignment policy is assumed.

## Repository and scope

Implementation started from clean `master` at `c9e8222986e65e01c9925220208204a43b319324` on branch `codex/financial-management-v2`. The review covered PRs #11 (membership), #10 (acknowledged entry), #9 (pricing) and #8 (software exit) under LoaiSaberC4r/NPark. The Angular compatibility review covered the entry and exit components and ticket models on `main` at `0e898af52f5b9edc10612e7d60610fd70462769e`.

This backend-only change preserves the existing packages and framework. Verification used isolated services without production data, financial repairs, deployment or live controller operations.

## Findings and decisions

| FIN | Baseline classification and cause | Implementation and evidence |
|---|---|---|
| 001–002 | Frontend fixes already present. Independent calls can have partial success. | Retain both responses, totals and IDs. The handover keeps independent recovery during transition. |
| 003 | Confirmed. Exit collection was limited to today. | All-date outstanding discovery and selected handover. Prior-day exit and mixed archive test. |
| 004 | Confirmed difference between daily base and all-date sanctions. | Explicit shared date filter and selection in V2. Legacy periods preserved. |
| 005 | Missing capability. No review of a selected batch. | Read-only authoritative preview, conflicts and exact decimal validation. |
| 006 | Missing capability. Old collect-all had no request identity. | Filtered unique request ID, canonical fingerprint, SQL request and gate locks. Concurrent replay and SQL duplicate rejection tested. |
| 007 | Confirmed. Entry traffic was used for financial amounts and some legacy base queries guessed a gate. | Recorded payment scope, separate traffic and payment metrics, unknown-attribution test. |
| 008 | Confirmed. Archive start and end dates were used inconsistently. | Shared local fallback rules and explicit legacy marker. No reconstructed UTC time. |
| 009 | Confirmed. Daily collection depended on current configuration. | Recorded payment mode and gate, independent of later switches. Prior exit settled under entrance configuration. |
| 010 | Conditional failure at invalid Cairo midnight. A safe boundary helper already existed. | Payment-date predicates use the helper. Tests cover skipped and repeated hours and both short and long days. |
| 011 | Confirmed optional client amount. Existing Angular typing permits omission. | Explicit V2 base and entrance routes. Existing routes remain. Stale quote and no-charge tests. |
| 012 | Confirmed. Salary command could mutate a price after authentication without appropriate operating context. | Verify role, persisted user, gate, parking configuration, state and reservation. Share calculator and ticket lock with confirmation. |
| 014 | Missing capability. A lost response could cause another collect-all. | Original supervisor and gate can recover by either UUID. Restart test replays with a newly available payment excluded. |
| 015 | Missing capability. Grouped lines did not allow employee selection. | Gate and employee balances with category totals. Membership scope stays independent. |
| 016 | Partial support. Existing dashboard separated fees but lacked a single auditable payment population across views. | Canonical query, settlement-date history and category totals. See numerical evidence below. |
| 017 | Conditional legacy risk. Missing cashiers, clocks or conflicting flags require data inspection. A true SQL default alone does not establish corruption. | Explicit archive value generation, database insertion tests, immutable settlement triggers and read-only diagnostics. No historical row repair. |
| 018 | Confirmed. Legacy settlement privilege checks differed, report and catalog paths were insufficiently restricted. | Reuse seeded roles and permissions. Scope reports, history, preview, writes and replay on the server. |
| 020 | Coverage gap. Prior suite lacked selected handover, recovery and reconciliation tests. | Added three unit and six SQL integration tests, expanded migration and membership tests. See [execution evidence](TEST_RESULTS.md). |

## Implementation boundaries

[Architecture and source rules](FINANCIAL_MANAGEMENT_V2.md) describe the application projection, lifecycle, reporting populations and concurrency model. [API changes](API_CONTRACT_CHANGES.md) and the [client handover](FINANCE_V2_HANDOVER.md) give final routes, schemas, status codes, permissions and activation steps. [SQL release instructions](DATABASE_MIGRATION.md) cover the additive migration, checks and guarded rollback.

* API and application changes cover FinanceController, pricing and ticket routes, sanction permissions, Finance handlers, source resolution, cashier and supervisor queries, payment confirmation and the shared legacy/V2 writer. Pricing calculations and confirmations share one calculator.
* Domain and infrastructure changes cover ticket and sanction invariants, typed mixed batches, payment snapshots, transaction-owned locks, dashboard aggregation, EF mapping, the migration and model snapshot. Existing header/lines/items form the authoritative parking audit record. Membership persistence stays independent.
* Verification uses the existing isolated fixture. Two old pricing fixtures now confirm entry before quoting. The vehicle identity fixture creates an independent subscriber instead of overwriting a paid visitor. The migration test seeds through pre-upgrade mappings and verifies both upgrades. Existing protocol and business assertions remain.
* No change to MQTT frames, QR identity, ACK requirements, SignalR transport, configured exit completion modes, gate reservations or startup migration policy.

## Verification

Release restore and build succeeded. All 164 discovered tests passed with 164 distinct results, zero failed and zero skipped after rerunning the group affected by resource contention. EF reported no pending model changes. The regenerated migration matched the existing SQL delta, which ran twice on a fresh, isolated membership baseline. The automated migration test also verifies preserved business rows and immutable detail. [Test commands and execution evidence](TEST_RESULTS.md) include the final counts, first-run timeout and rerun.

## Reconciliation evidence

| Tested population | Confirmed | Settled | Unsettled |
|---|---:|---:|---:|
| Two base payments of 20 and 12.50, then a new 7 after restart | 39.50 | 32.50 | 7 |
| Archived base 30 and sanction 25 on the previous payment day, handed over together today | 55 | 55 | 0 |
| Payment day after one 500 membership handover, with a 25 sanction and another 500 membership payment | 1,025 | 500 | 525 |
| Entry completion with two distinct 20 base payments, only the selected one settled | 40 | 20 | 20 |

The earlier 20 outside the membership payment day brings the two-day dashboard to 1,045. The prior exit handover contributed zero payment-day revenue on the settlement date. Forced failure while saving the mixed line left no header, no collected archive and no collected sanction. The same selection succeeded after removing the test constraint.

## Performance and concurrency

An isolated SQL Server LocalDB 17 database held 30,000 live tickets, 70,000 archives, 100,000 corresponding issued requests, 5,000 additional paid requests, 20,000 sanctions and 10,000 single-item settlements. Synthetic dates spanned 31 days across four entry and four exit gates. Forty cashier IDs had activity. Base amounts were 20 and sanction amounts were 5. There were no high-volume membership rows.

A temporary .NET 8 harness invoked the application handlers and dashboard with the SQL Server provider. One warm-up preceded five sequential timed operations per scenario. Each 100-key batch selected confirmed base payments awaiting handover at one gate. Writes included the transaction-owned request and gate locks, tracked loads, line creation, SQL save and explicit rollback. Read tests used a 25-item page. The day filter used 1 December 2026 in Cairo. The dashboard covered the full 31 days. SQL plans came from a separate replay of the captured parameterized EF read commands with `SET STATISTICS XML ON`. Timings exclude plan collection, HTTP, MQTT and the MediatR pipeline.

All figures are median milliseconds. The final transaction column measures EF transaction start through commit or rollback using a transaction interceptor. On the dashboard it covers only the financial read. The baseline used the reviewed branch before hardening. The deeper page was measured on the final build only.

| Scenario | Baseline elapsed | Final elapsed | Final transaction |
|---|---:|---:|---:|
| 100-key preview | 510.5 | 34.5 | 31.1 |
| 100-key confirmation, save and rollback | 541.6 | 125.0 | 124.4 |
| Gate payments, page 1 | 515.8 | 564.0 | 560.0 |
| Gate payments, page 1,000 | — | 1,353.7 | 1,349.8 |
| Single-day unsettled payments | 222.8 | 246.3 | 243.9 |
| Employee balances | 684.9 | 576.7 | 573.2 |
| Parking history | 19.9 | 19.3 | 17.5 |
| 31-day dashboard | 1,171.3 | 1,137.6 | 722.6 |

The dashboard returned 2,200,000 confirmed, 200,000 settled and 2,000,000 outstanding with 70,000 exits. A single entry gate returned 26,250 payments, 50,000 settled and 475,000 outstanding across ten employees. The query for page 1,000 still returned 25 items with unchanged totals.

Logical reads for the 100-key preview fell from 100,482 to 4,330 in the captured source query. It scanned the live, archive and sanction tables. The revised base selection skips the sanction branch and seeks the pending ticket ID, ticket and archive primary keys, parking configuration and unique financial detail index. Broad date and balance summaries still scan source tables and anti-join successor identities. Reviewing orphaned payments adds work. A page cap controls returned data but cannot bound the cost of totals or a deep offset. The history plan scanned the 10,000-row header table for a single supervisor and sought the detail and line indexes. Page 1 required 38,447 logical reads for the page query alone. Page 1,000 required 516,906. All-date and one-day reads rose by about 9% and 11% respectively with the additional history checks. Retain the compatible offsets for now and evaluate cursor pagination with Angular before supporting deep browsing at scale. This distribution does not justify a new production index. The V2 writer continues to load selected records by source type inside the original transaction. Legacy collect-all calls have no equivalent 100-item bound.

Two independent serializable transactions demonstrated the gate lock boundary. A different gate acquired its lock in under 1 ms. The same gate was still waiting at 250 ms and completed at 254 ms after the first transaction released it. The unit of serialization is one gate for settlement, plus a request lock for V2. Concurrent confirmation, archival, entry completion and legacy/V2 handovers also ran through the integration fixtures. The measured wait was deliberately induced. It does not predict peak contention.

These results are local measurements with warm caches and synthetic distributions. A rolled-back write excludes durable commit latency. There is no throughput, percentile, production blocking or sustained multi-node estimate. Validate typical and worst-case dates, employee skew, large legacy batches, realistic membership populations and peak gate traffic in staging. Retain lock and retry monitoring during rollout.

## Limitations and rollout

Use the [diagnostic SQL](PARKING_FINANCE_DIAGNOSTICS.sql) on an authorized consistent copy. Production history and capacity were not inspected. Review the diagnostic classifications on an authorized isolated copy before release. The archive default stays true for external inserts that omit the column. The reviewed API now writes the explicit value. Inspect old flags and receipts before any business decision. Legacy clients can omit the base expectation until they move to the strict routes. Legacy collect-all calls still have no durable client request IDs. Recovery was simulated by discarding the HTTP response and restarting the application. A physical disconnect during SQL commit and physical hardware behavior were not exercised.

There is no authorization to change refund, reversal, abandonment, shortage, overage, partial-payment, reopening or reassignment policy. Missing employee and gate evidence must remain unknown. Do not silently downgrade an uncertain outcome into a failed handover. Review existing build dependency advisories separately before release. No confirmed critical or high financial test failure is accepted as a release exception.

## Hardening files relative to the reviewed commit

- [NPark.Api/Controllers/TicketController.cs](../NPark.Api/Controllers/TicketController.cs)
- [NPark.Api/Controllers/TicketExceedTransactionController.cs](../NPark.Api/Controllers/TicketExceedTransactionController.cs)
- [NPark.Application/Feature/Finance/FinanceAccess.cs](../NPark.Application/Feature/Finance/FinanceAccess.cs)
- [NPark.Application/Feature/Finance/FinanceQueries.cs](../NPark.Application/Feature/Finance/FinanceQueries.cs)
- [NPark.Application/Feature/Finance/FinancialSources.cs](../NPark.Application/Feature/Finance/FinancialSources.cs)
- [NPark.Application/Feature/Finance/ParkingSettlements.cs](../NPark.Application/Feature/Finance/ParkingSettlements.cs)
- [NPark.Application/Feature/Reports/Query/GetEntranceCashierTicketsReport/GetEntranceCashierTicketsReportQueryHandler.cs](../NPark.Application/Feature/Reports/Query/GetEntranceCashierTicketsReport/GetEntranceCashierTicketsReportQueryHandler.cs)
- [NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetSupervisorCollectionsReportQueryHandler.cs](../NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetSupervisorCollectionsReportQueryHandler.cs)
- [NPark.Application/Feature/TicketsManagement/Command/CalculateSalary/CalculateSalaryCommandHandler.cs](../NPark.Application/Feature/TicketsManagement/Command/CalculateSalary/CalculateSalaryCommandHandler.cs)
- [NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/ColletByCachierCommandHandler.cs](../NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/ColletByCachierCommandHandler.cs)
- [NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/VerifyBasePayment.cs](../NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/VerifyBasePayment.cs)
- [NPark.Application/Feature/TicketsManagement/Query/GetTicketForExitGate/GetTicketForExitGateQueryHandler.cs](../NPark.Application/Feature/TicketsManagement/Query/GetTicketForExitGate/GetTicketForExitGateQueryHandler.cs)
- [NPark.Application/Feature/TicketsManagement/Query/GetUncollectedEnterTickets/GetUncollectedEnterTicketsQueryHandler.cs](../NPark.Application/Feature/TicketsManagement/Query/GetUncollectedEnterTickets/GetUncollectedEnterTicketsQueryHandler.cs)
- [NPark.Application/Services/FinancialSettlementService.cs](../NPark.Application/Services/FinancialSettlementService.cs)
- [NPark.Application/Specifications/TicketSpecification/TicketsCreatedTodayForExitGateSpec.cs](../NPark.Application/Specifications/TicketSpecification/TicketsCreatedTodayForExitGateSpec.cs)
- [NPark.Domain/Entities/Ticket.cs](../NPark.Domain/Entities/Ticket.cs)
- [NPark.Infrastructure/Services/DashboardService.cs](../NPark.Infrastructure/Services/DashboardService.cs)
- [NPark.Tests/FinanceHardeningTests.cs](../NPark.Tests/FinanceHardeningTests.cs)
- [docs/API_CONTRACT_CHANGES.md](../docs/API_CONTRACT_CHANGES.md)
- [docs/DATABASE_MIGRATION.md](../docs/DATABASE_MIGRATION.md)
- [docs/FINANCE_V2_HANDOVER.md](../docs/FINANCE_V2_HANDOVER.md)
- [docs/FINANCE_V2_REPORT.md](../docs/FINANCE_V2_REPORT.md)
- [docs/FINANCIAL_MANAGEMENT_V2.md](../docs/FINANCIAL_MANAGEMENT_V2.md)
- [docs/FRONTEND_INTEGRATION.md](../docs/FRONTEND_INTEGRATION.md)
- [docs/PARKING_FINANCE_DIAGNOSTICS.sql](../docs/PARKING_FINANCE_DIAGNOSTICS.sql)
- [docs/TEST_RESULTS.md](../docs/TEST_RESULTS.md)

## Original implementation file inventory

### Added (18)

- [NPark.Api/Controllers/FinanceController.cs](../NPark.Api/Controllers/FinanceController.cs)
- [NPark.Application/Feature/Finance/FinanceAccess.cs](../NPark.Application/Feature/Finance/FinanceAccess.cs)
- [NPark.Application/Feature/Finance/FinanceQueries.cs](../NPark.Application/Feature/Finance/FinanceQueries.cs)
- [NPark.Application/Feature/Finance/FinancialSources.cs](../NPark.Application/Feature/Finance/FinancialSources.cs)
- [NPark.Application/Feature/Finance/ParkingHistory.cs](../NPark.Application/Feature/Finance/ParkingHistory.cs)
- [NPark.Application/Feature/Finance/ParkingSettlementWriter.cs](../NPark.Application/Feature/Finance/ParkingSettlementWriter.cs)
- [NPark.Application/Feature/Finance/ParkingSettlements.cs](../NPark.Application/Feature/Finance/ParkingSettlements.cs)
- [NPark.Application/Services/ExitQuoteCalculator.cs](../NPark.Application/Services/ExitQuoteCalculator.cs)
- [NPark.Infrastructure/Migrations/20261214200240_ParkingFinancialSettlementV2.Designer.cs](../NPark.Infrastructure/Migrations/20261214200240_ParkingFinancialSettlementV2.Designer.cs)
- [NPark.Infrastructure/Migrations/20261214200240_ParkingFinancialSettlementV2.cs](../NPark.Infrastructure/Migrations/20261214200240_ParkingFinancialSettlementV2.cs)
- [NPark.Infrastructure/Services/ParkingFinanceLock.cs](../NPark.Infrastructure/Services/ParkingFinanceLock.cs)
- [NPark.Tests/FinanceIntegrationTests.cs](../NPark.Tests/FinanceIntegrationTests.cs)
- [NPark.Tests/ParkingFinanceTests.cs](../NPark.Tests/ParkingFinanceTests.cs)
- [docs/FINANCE_V2_HANDOVER.md](../docs/FINANCE_V2_HANDOVER.md)
- [docs/FINANCE_V2_REPORT.md](../docs/FINANCE_V2_REPORT.md)
- [docs/FINANCIAL_MANAGEMENT_V2.md](../docs/FINANCIAL_MANAGEMENT_V2.md)
- [docs/PARKING_FINANCE_DIAGNOSTICS.sql](../docs/PARKING_FINANCE_DIAGNOSTICS.sql)
- [docs/PARKING_FINANCE_V2.sql](../docs/PARKING_FINANCE_V2.sql)

### Modified (50)

- [NPark.Api/Controllers/PricingSchemaController.cs](../NPark.Api/Controllers/PricingSchemaController.cs)
- [NPark.Api/Controllers/SanctionController.cs](../NPark.Api/Controllers/SanctionController.cs)
- [NPark.Api/Controllers/TicketController.cs](../NPark.Api/Controllers/TicketController.cs)
- [NPark.Application/Bootstrap/Bootstrap.cs](../NPark.Application/Bootstrap/Bootstrap.cs)
- [NPark.Application/Feature/Reports/Query/GetEntranceCashierTicketsReport/GetEntranceCashierInsideTicketsSpec.cs](../NPark.Application/Feature/Reports/Query/GetEntranceCashierTicketsReport/GetEntranceCashierInsideTicketsSpec.cs)
- [NPark.Application/Feature/Reports/Query/GetEntranceCashierTicketsReport/GetEntranceCashierOutsideTicketsSpec.cs](../NPark.Application/Feature/Reports/Query/GetEntranceCashierTicketsReport/GetEntranceCashierOutsideTicketsSpec.cs)
- [NPark.Application/Feature/Reports/Query/GetEntranceCashierTicketsReport/GetEntranceCashierTicketsReportQueryHandler.cs](../NPark.Application/Feature/Reports/Query/GetEntranceCashierTicketsReport/GetEntranceCashierTicketsReportQueryHandler.cs)
- [NPark.Application/Feature/Reports/Query/GetSupervisorCollectionReport/GetSupervisorCollectionReportQueryHandler.cs](../NPark.Application/Feature/Reports/Query/GetSupervisorCollectionReport/GetSupervisorCollectionReportQueryHandler.cs)
- [NPark.Application/Feature/Reports/Query/GetSupervisorCollectionReport/SupervisorCollectionTransactionsReportSpec.cs](../NPark.Application/Feature/Reports/Query/GetSupervisorCollectionReport/SupervisorCollectionTransactionsReportSpec.cs)
- [NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetActiveTicketCollectionsSpec.cs](../NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetActiveTicketCollectionsSpec.cs)
- [NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetArchivedTicketCollectionsSpec.cs](../NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetArchivedTicketCollectionsSpec.cs)
- [NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetPendingExceedCollectionsSpec.cs](../NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetPendingExceedCollectionsSpec.cs)
- [NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetSupervisorCollectionsReportQueryHandler.cs](../NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetSupervisorCollectionsReportQueryHandler.cs)
- [NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetSupervisorExceedCollectionsSpec.cs](../NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetSupervisorExceedCollectionsSpec.cs)
- [NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/SupervisorCollectionsReportResponse.cs](../NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/SupervisorCollectionsReportResponse.cs)
- [NPark.Application/Feature/TicketExceedTransactionsManagement/Command/Create/CreateTicketExceedTransactionCommandHandler.cs](../NPark.Application/Feature/TicketExceedTransactionsManagement/Command/Create/CreateTicketExceedTransactionCommandHandler.cs)
- [NPark.Application/Feature/TicketsManagement/Command/Add/AddTicketCommand.cs](../NPark.Application/Feature/TicketsManagement/Command/Add/AddTicketCommand.cs)
- [NPark.Application/Feature/TicketsManagement/Command/Add/AddTicketCommandHandler.cs](../NPark.Application/Feature/TicketsManagement/Command/Add/AddTicketCommandHandler.cs)
- [NPark.Application/Feature/TicketsManagement/Command/Add/PrepareManualEntry.cs](../NPark.Application/Feature/TicketsManagement/Command/Add/PrepareManualEntry.cs)
- [NPark.Application/Feature/TicketsManagement/Command/CalculateSalary/CalculateSalaryCommandHandler.cs](../NPark.Application/Feature/TicketsManagement/Command/CalculateSalary/CalculateSalaryCommandHandler.cs)
- [NPark.Application/Feature/TicketsManagement/Command/CalculateSalaryForSubscriber/CalculateSalaryForSubscriberCommandHandler.cs](../NPark.Application/Feature/TicketsManagement/Command/CalculateSalaryForSubscriber/CalculateSalaryForSubscriberCommandHandler.cs)
- [NPark.Application/Feature/TicketsManagement/Command/CollectEnterTickets/UncollectedArchivedEnterTicketsByGateSpec.cs](../NPark.Application/Feature/TicketsManagement/Command/CollectEnterTickets/UncollectedArchivedEnterTicketsByGateSpec.cs)
- [NPark.Application/Feature/TicketsManagement/Command/CollectEnterTickets/UncollectedEnterTicketsByGateSpec.cs](../NPark.Application/Feature/TicketsManagement/Command/CollectEnterTickets/UncollectedEnterTicketsByGateSpec.cs)
- [NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/ColletByCachierCommand.cs](../NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/ColletByCachierCommand.cs)
- [NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/ColletByCachierCommandHandler.cs](../NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/ColletByCachierCommandHandler.cs)
- [NPark.Application/Feature/TicketsManagement/Query/GetUncollectedEnterTickets/GetUncollectedEnterTicketsQueryHandler.cs](../NPark.Application/Feature/TicketsManagement/Query/GetUncollectedEnterTickets/GetUncollectedEnterTicketsQueryHandler.cs)
- [NPark.Application/Services/EntryRequestReader.cs](../NPark.Application/Services/EntryRequestReader.cs)
- [NPark.Application/Services/FinancialSettlementService.cs](../NPark.Application/Services/FinancialSettlementService.cs)
- [NPark.Domain/Entities/Ticket.cs](../NPark.Domain/Entities/Ticket.cs)
- [NPark.Domain/Entities/TicketArchive.cs](../NPark.Domain/Entities/TicketArchive.cs)
- [NPark.Domain/Entities/TicketCollectionTransaction.cs](../NPark.Domain/Entities/TicketCollectionTransaction.cs)
- [NPark.Domain/Entities/TicketCollectionTransactionTicket.cs](../NPark.Domain/Entities/TicketCollectionTransactionTicket.cs)
- [NPark.Domain/Entities/TicketExceedTransaction.cs](../NPark.Domain/Entities/TicketExceedTransaction.cs)
- [NPark.Domain/Enums/TicketCollectionTransactionType.cs](../NPark.Domain/Enums/TicketCollectionTransactionType.cs)
- [NPark.Infrastructure/Bootstrap/Bootstrap.cs](../NPark.Infrastructure/Bootstrap/Bootstrap.cs)
- [NPark.Infrastructure/Configuration/TicketArchiveConfiguration.cs](../NPark.Infrastructure/Configuration/TicketArchiveConfiguration.cs)
- [NPark.Infrastructure/Configuration/TicketCollectionTransactionConfiguration.cs](../NPark.Infrastructure/Configuration/TicketCollectionTransactionConfiguration.cs)
- [NPark.Infrastructure/Configuration/TicketCollectionTransactionLineConfiguration.cs](../NPark.Infrastructure/Configuration/TicketCollectionTransactionLineConfiguration.cs)
- [NPark.Infrastructure/Configuration/TicketCollectionTransactionTicketConfiguration.cs](../NPark.Infrastructure/Configuration/TicketCollectionTransactionTicketConfiguration.cs)
- [NPark.Infrastructure/Migrations/NParkDBContextModelSnapshot.cs](../NPark.Infrastructure/Migrations/NParkDBContextModelSnapshot.cs)
- [NPark.Infrastructure/Services/DashboardService.cs](../NPark.Infrastructure/Services/DashboardService.cs)
- [NPark.Tests/MembershipFinanceIntegrationTests.cs](../NPark.Tests/MembershipFinanceIntegrationTests.cs)
- [NPark.Tests/MembershipMigrationTests.cs](../NPark.Tests/MembershipMigrationTests.cs)
- [NPark.Tests/PricingWorkflowIntegrationTests.cs](../NPark.Tests/PricingWorkflowIntegrationTests.cs)
- [NPark.Tests/VehicleNumberIntegrationTests.cs](../NPark.Tests/VehicleNumberIntegrationTests.cs)
- [docs/API_CONTRACT_CHANGES.md](../docs/API_CONTRACT_CHANGES.md)
- [docs/DATABASE_MIGRATION.md](../docs/DATABASE_MIGRATION.md)
- [docs/FINANCIAL_SETTLEMENT.md](../docs/FINANCIAL_SETTLEMENT.md)
- [docs/FRONTEND_INTEGRATION.md](../docs/FRONTEND_INTEGRATION.md)
- [docs/TEST_RESULTS.md](../docs/TEST_RESULTS.md)
