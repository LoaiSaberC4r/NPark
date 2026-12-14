# NPARK-FIN-V2 implementation report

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

Release build and restore succeeded. All 159 discovered tests passed with 159 unique results, zero failures and zero skips. EF reported no pending model changes. The saved SQL delta ran twice on a disposable membership baseline. The read-only diagnostic queries executed successfully. [Test commands and first-run corrections](TEST_RESULTS.md) record the warnings, counts and limits.

## Reconciliation evidence

| Tested population | Confirmed | Settled | Unsettled |
|---|---:|---:|---:|
| Two base payments of 20 and 12.50, then a new 7 after restart | 39.50 | 32.50 | 7 |
| Archived base 30 and sanction 25 on the previous payment day, handed over together today | 55 | 55 | 0 |
| Payment day after one 500 membership handover, with a 25 sanction and another 500 membership payment | 1,025 | 500 | 525 |
| Entry completion with two distinct 20 base payments, only the selected one settled | 40 | 20 | 20 |

The earlier 20 outside the membership payment day brings the two-day dashboard to 1,045. The prior exit handover contributed zero payment-day revenue on the settlement date. Forced failure while saving the mixed line left no header, no collected archive and no collected sanction. The same selection succeeded after removing the test constraint.

## Limitations and rollout

Use the [diagnostic SQL](PARKING_FINANCE_DIAGNOSTICS.sql) on an authorized consistent copy. Historical population quality and production-scale query performance were not measured. The archive default stays true for external inserts that omit the column. The reviewed API now writes the explicit value. Inspect old flags and receipts before any business decision. Legacy clients can omit the base expectation until they move to the strict routes. Legacy collect-all calls still have no durable client request IDs. Recovery was simulated by discarding the HTTP response and restarting the application. A physical disconnect during SQL commit and physical hardware behavior were not exercised.

There is no authorization to change refund, reversal, abandonment, shortage, overage, partial-payment, reopening or reassignment policy. Missing employee and gate evidence must remain unknown. Do not silently downgrade an uncertain outcome into a failed handover. Review existing build dependency advisories separately before release. No confirmed critical or high financial test failure is accepted as a release exception.

## File inventory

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
