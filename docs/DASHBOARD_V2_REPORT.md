# Dashboard V2 implementation report

NPARK-BE-DASHBOARD-04 · 20 December 2026 · `codex/npark-be-dashboard-04`

**Hold the production release.** The backend is ready for coordinated client integration. Angular main still calls four removed routes. Mixed reads and writes can deadlock under the default database configuration. Validate peak traffic on representative infrastructure and confirm the admission policy before rollout.

[Legacy parity matrix](DASHBOARD_V2_PARITY.md) · [KPI and API reference](DASHBOARD_V2.md) · [Contract changes](API_CONTRACT_CHANGES.md) · [Angular migration](FRONTEND_INTEGRATION.md) · [Regression and timing evidence](TEST_RESULTS.md)

## Baseline

The task branch starts at `4e343b0f1626f748237b18323ac19ceecaa2e097`, the reviewed head of PR 18. The checkout uses `NileTronixRepositories/NPark` as origin. Its target branch matched the requested SHA. Local master merge `5709e1d` had the same tree. The audit compared the implementation with Git objects at `4aa9a6985cd9e80639db284b989324e1abfe3caa` and a separate copy of [Angular main](https://github.com/NileTronixRepositories/NParkAngular/tree/c8c8104219ca6839fbd96a30f52a5ea3dce02857/src/app).

## Implementation and evidence

| Finding | Correction | Verification |
|---|---|---|
| A ticket can have multiple paid sanctions | Count distinct original ticket IDs after filtering. SQL groups before paging. Each average uses its own denominator | Three and two transactions on two tickets yield EGP 250, 125 per ticket and 50 per transaction. Tests include archival, an unpaid assessment and all three states |
| Pages lacked complete totals | A shared SQL projection supplies category and state counts and amounts. Grouped pages distinguish group and transaction counts | Tests cover multiple pages, empty later pages and separate receipt amounts |
| Employee reconciliation lost its date axis | Current returns all-date open balances. Period requires a range and supports current settlement-state filtering. Both preserve null-key groups | Follow group descriptors for the authorized gate, office, missing keys and explicit dates |
| Reporting rules changed daily collection | ForDailyCollection restores the previous fallback for eligible undated base payments only. Period still requires confirmation for dated reporting | Same-day payment, legacy active and exit-priced archive, prior-day exclusion, ambiguous cashier, duplicates, preview, receipt and wrong-gate denial |
| Receipt links disappeared after archival | Resolve actual entities and authorized source keys in batches. Preserve original receipt evidence, pricing mode, dates and attribution | Tests cover active and archived tickets, requests, orphan receipts, memberships and cross-gate isolation |
| Gate and staff performance mixed operational roles | Rank customer payments by cashier and actual receipt lines by supervisor. Include category states by payment gate and busiest movements | Reconcile leaders, gate totals and their separate payment and settlement links |
| Operational populations differed | Separate current occupants before the selected period from today's overnight count. Expose unconfirmed tickets and acknowledged operations awaiting persistence. Free lifecycle events have independent paid counts | Lifecycle, capacity, membership and movement tests |
| Overview repeatedly scanned live sessions | Group customer and live status counts in one SQL query using shared view criteria. Preserve the authoritative admission calculation and transaction guarantees | Last-slot, activation, ACK, archive, software exit and same-database contention tests |
| Multiple page shapes | Advertise typed totals, SanctionTicketRow, enum values, applicable parameters, errors and nullable links | Swagger and HTTP tests verify new models and absence of all four retired GETs |

## Final results

The [57-row audit](DASHBOARD_V2_PARITY.md) lists 31 fully replaced capabilities and 23 with corrected semantics. The remaining three rows cover the Admin client, Supervisor client and mixed-traffic performance. All four retired GETs remain absent.

The solution built with 27 warnings and zero errors. Default tests passed 107 and skipped 135. The isolated SQL Server and simulated MQTT suite passed all 242 cases on the same assembly with no skipped or failed tests. EF found no pending model changes.

## Database and performance

In the [standalone comparison](TEST_RESULTS.md#concurrent-operations-on-one-database), serializable reads produced an Overview P95 of 201.8 ms with 29 first-attempt SQL deadlocks across 120 operations. Snapshot reads on a separate test catalog produced 83.0 ms with 18 deadlocks, all on commands. Every conflicted request recovered in the probe. The SQL graphs show entry and settlement writes competing for locks, and occupancy checks overlapping exit archival. Further testing should cover both paths even if snapshot isolation is approved.

## Decisions and limits

- Dated revenue requires confirmation. Undated base collection uses the local start for live tickets. Archives use the end for exit pricing and start otherwise. Ambiguity blocks the batch and remains reviewable. No historical evidence was rewritten. Disputed items still require business reconciliation.
- Period groups describe current states of payments confirmed during that interval. A historical outstanding balance cannot be inferred. A receipt's filtered lines, full receipt and surviving payment sources have separate links and measures.
- The V2 reporting limit remains 366 days. A single calendar date selects one day. Consumers of old one-sided filters must send explicit bounds. Historical capacity, exact expiration events, missing issuance times and physical state after uncertain hardware outcomes remain limited by recorded evidence.
- No change to admission policy, MQTT, idempotency, schema or deployment configuration. Operations must approve the existing fail-closed behavior for unavailable capacity and confirm alert thresholds. The supported configuration has one positive facility limit.
- The application uses snapshot reads when configured and serializable transactions otherwise. Only the test comparison can enable snapshot isolation, after checking for a generated LocalDB fixture catalog. Production isolation requires separate approval. No dirty reads or speculative indexes were introduced.
- The [test report](TEST_RESULTS.md) distinguishes parallel suite timings from six operations sharing one database. A passing recovery and invariant test can contain conflicted first attempts. Capture deadlock graphs and execution plans on staging, review transaction ordering and read isolation with the database owner, then validate at production-like cardinality and concurrency.

## Changed files

All paths are relative to the solution root and compare this branch with the reviewed head.

| Directory | Files |
|---|---|
| `NPark.Api/Attribute` | `DashboardOperationFilter.cs` |
| `NPark.Api/Controllers` | `DashboardReadController.cs` |
| `NPark.Application/Feature/Dashboard` | `DashboardContracts.cs`, `DashboardQuery.cs`, `FinancialContracts.cs`, `Navigation.cs` |
| `NPark.Application/Feature/Finance` | `FinancialSources.cs` |
| `NPark.Application/Services` | `FinancialSettlementService.cs` |
| `NPark.Infrastructure/Services/DashboardV2` | `Alerts.cs`, `DashboardReader.cs`, `Explorers.cs`, `Finance.cs`, `FinancialNavigation.cs` (new), `FinancialPages.cs` (new), `Gates.cs`, `Memberships.cs`, `OverviewAndTraffic.cs`, `SessionRows.cs` |
| `NPark.Tests` | `DashboardContentionTests.cs` (new), `DashboardParityTests.cs` (new), `DashboardV2Tests.cs`, `DashboardV2Verification.cs` |
| `docs` | `API_CONTRACT_CHANGES.md`, `DASHBOARD_V2.md`, `DASHBOARD_V2_PARITY.md` (new), `DASHBOARD_V2_REPORT.md`, `FRONTEND_INTEGRATION.md`, `TEST_RESULTS.md` |

## Cutover

1. Resolve SQL contention, review package advisories, repeat the workload on staging and obtain capacity-policy approval.
2. Migrate Angular and its mocks. Exercise temporary supervisor sign-in, gate switches, revoked grants, lost receipt recovery, missing keys, cross-page selection and archive navigation.
3. Release the matching API and client together. Monitor conflicts, waits, capacity and outstanding totals. Preserve command identities and payment evidence during rollback.

No frontend changes, merge, publication, deployment or live controller access occurred in this task.
