# NPARK-BE-MEMBERSHIP-05 implementation report

## 1. Executive summary

Entrance cashiers can manage memberships at their occupied entrance. A membership can start without a card. Each confirmed positive purchase or renewal belongs to the authenticated receiver and the selected payment gate, or to the office when an Admin operates without a gate. One supervisor request settles a gate across all employees, dates and eligible categories. Each original payment remains separately traceable.

The compatibility switch defaults to allowing existing partial gate writes. **Whole-drawer enforcement requires coordinated client cutover and activation on every serving instance.** The implementation is local. No merge, deployment, Angular change, live hardware command or production data change is part of this work.

## 2. Reviewed baseline and repository

The clean workspace at `E:\NPark\ITC` started on `master`. The configured origin is `NileTronixRepositories/NPark`. Its fetched `master` and the requested `LoaiSaberC4r/NPark` master both resolved to `4160b62f5f8ff121d9b0e62242a3443552836b8a`, PR #19. There were no intervening changes or repository AGENTS.md files. The task branch is `codex/npark-be-membership-05`. The target remains .NET 8. Dependencies and startup migration policy are unchanged.

## 3. Implemented behavior

- **BR-01 to BR-03** Dedicated permissions protect management reads and writes. Cardless subscribers enter by an unambiguous plate, retain zero base price and exit by ticket or vehicle. A full profile update can assign or replace a UID without changing the membership, price, period or payment snapshots. Blank updates preserve the stored value. No removal API was added.
- **BR-04** Lifecycle history captures the actor, plan and period. Positive confirmations produce a single linked payment with UTC confirmation and Cairo business date. Free events remain in history. Request replay recovers the original result.
- **BR-05 to BR-07** One gate query supplies the balance, preview and confirmation. It includes earlier days and former cashiers. Employees and categories have explicit amounts and counts. Unresolved money stays visible and blocks a complete handover. Entrance gates still exclude sanctions and explicit exit pricing.
- **BR-08** The parent, linked employee batches and source references preserve payment, employee, supervisor, date and category evidence. Only payment sources contribute to revenue.

## 4. Architecture decisions

The existing MediatR pipeline, serializable transaction behavior, EF mappings and SQL Server application locks remain the transaction boundary. `FinancialSources.Drawer` reuses the canonical pending, live, archive, sanction and membership projections. The membership gate filter runs even when parking is disabled. A later positive base source suppresses the earlier representation across filter boundaries. A persisted collection detail remains conclusive settlement evidence.

The supervisor confirms one `GateSettlement`. Parking batches keep one responsible employee each, preserving the single-line legacy receipt rule. The existing parking writer groups by source and loads tracked records in chunks of 500 keys. It dispatches each source to its employee batch. Membership payments and their employees are loaded in two gate-scoped queries and grouped for `MembershipSettlement.Confirm`. Child requests have independent UUIDs and nullable parent links. All mutations are staged in one DbContext. Coverage checks compare category, source ID, reference, employee, amount, count and sums before one save and commit.

The immutable serialized receipt preserves supervisor and employee names, contributions, payment lines, timestamps and child IDs. Recovery never recalculates against the live drawer. No new revenue ledger or backfilled parent exists. Dashboard payment and settlement queries expose logical and component references. Settlement activity, receipt grouping and distinct counts use the parent when present. Existing component lists still describe batches. Only logical receipts should be counted as handovers.

## 5. Changed files and responsibilities

The final working tree contains 84 changed or new files. These comprise 3 API, 47 application, 6 domain, 13 infrastructure, 9 test and 6 documentation files.

| Location | Responsibility |
|---|---|
| `NPark.Api/Controllers/{ParkingMembershipsController,FinanceController,FinanceResultMapping}.cs` | Route permissions, new supervisor endpoints and sanitized unexpected failures. |
| `NPark.Application/Bootstrap/Bootstrap.cs` | Membership read guard, settlement writer and post-transaction behavior registration. |
| `Feature/ParkingMembershipsManagement` under NPark.Application | MembershipWrite, MembershipLifecycle, command validators, add/update requests, management queries, lookup specs, nullable responses, receipt links and legacy membership settlement coordination. |
| `Specifications/ParkingMembershipSpecification` and `Services/SubscriberEligibilityService.cs` | Card-specific lookup, profile search and mixed vehicle/card resolution using SQL comparison. |
| `Feature/TicketsManagement/Command` and `Feature/TicketExceedTransactionsManagement/Command` | Shared gate locks for pending entry, base collection and sanctions. Subscriber input length alignment. |
| `Feature/Finance/{FinancialSources,GateOutstandingBalance,FinanceAccess,ParkingSettlements,ParkingSettlementWriter}.cs` | Scoped financial sources, totals, details, cutover policy and reusable parking staging. |
| `Feature/Finance/GateSettlement*.cs` | Preview, confirmation, immutable receipt, history, batch coverage, exception handling and audit. |
| `Services/{FinancialNotificationBehavior,FinancialSettlementService}.cs` | Gate refresh and legacy daily, entrance and sanction policy guard. |
| `Feature/Dashboard/FinancialContracts.cs` and `NPark.Infrastructure/Services/DashboardV2/{Finance,Explorers,DashboardCommits}.cs` | Parent-aware money projections, navigation, committed dashboard invalidations. Shared projections feed FinancialPages, Gates and Activity. |
| `NPark.Domain/Entities` and `Resource/ErrorMessage*.resx` | ParkingMemberships, GateSettlement, TicketCollectionTransaction, MembershipSettlement and English/Arabic messages. |
| `NPark.Infrastructure/Configuration`, `Migrations`, `Services/Seeders` | Card and sanction columns, index, parent, child references, snapshot, permissions and role grants. |
| `NPark.Tests` | GateSettlementTests, membership and entry integration tests, pricing fixtures, historical migration model, operational grants, notification probes and isolated runner settings. |
| `docs` | API and frontend contracts, verification, upgrade and preflight SQL, this report. |

## 6. Database schema and migration

Use [read-only preflight](MEMBERSHIP_GATE_PREFLIGHT.sql) and review the [idempotent delta](MEMBERSHIP_GATE_SETTLEMENT.sql) from `20261216192346_ExitCaptureReceipts` to `20261223105219_MembershipGateSettlement`. The standalone script sets SQL Server filtered-index session options explicitly. The EF migration checks the complete table before DDL under an exclusive table lock. There is no membership filter that exempts expired profiles. No automatic trimming, deletion or truncation occurs.

- Membership UID becomes `nvarchar(100) NULL` with `Latin1_General_100_CI_AS_KS_WS`. The filtered unique index covers non-null values. A check constraint rejects empty and outer-whitespace values on direct writes. Application normalization uses `Trim()` and preserves the original non-whitespace characters and leading zeros. Comparison is case insensitive. The fixed eight-character visitor hardware field remains unchanged. The ticket collection snapshot already allows 100. The sanction snapshot expands from 50 to 100 so a valid subscriber card can survive an exit fine.
- Diagnostics report target, old and proposed collation, max UTF-16 length, primary keys of padded/blank/overlength rows and current or normalized duplicates. Errors 51205 and 51206 abort unsafe upgrades. Have the operator and data owner resolve identities against real cards before rerunning. Existing target data has not been inspected.
- GateSettlements has a unique request, 64-character fingerprint, restricted gate and supervisor FKs, UTC and Cairo dates, decimal(21,2) total, positive count, JSON receipt and an update/delete protection trigger. Both component tables have nullable indexed restricted parent FKs. Existing payment and receipt guards remain.
- Down refuses recorded parents, null membership cards or sanction UIDs too wide for the historical column (51208). A direct rollback to NOT NULL is unsafe after cardless records exist. Preserve issued receipts. Prefer forward repair. Rehearse backup restoration separately and reconcile any payments made after the recovery point.

## 7. Final endpoint inventory

See [API contracts and JSON examples](API_CONTRACT_CHANGES.md) for exact request fields, nullable values, errors and pagination. Existing membership Add, root PUT, Renew, History, search and read paths remain. Purchase and renewal recovery is an identical replay. The existing gate balance now includes memberships.

| Supervisor operation | Route |
|---|---|
| Resolve the whole gate | POST `/api/Finance/gate-settlements/preview` |
| Confirm the complete preview | POST `/api/Finance/gate-settlements` |
| Recover the original receipt | GET `/api/Finance/gate-settlements/{id}` |
| Recover a lost response | GET `/api/Finance/gate-settlements/by-request/{requestId}` |
| Browse owned handovers | GET `/api/Finance/gate-settlements` |

## 8. Authorization matrix

| Actor | Membership profiles and per-member history | Finance and settlement |
|---|---|---|
| Admin | CreateMemberships, ReadMemberships, UpdateMemberships, RenewMemberships, ReadMembershipHistory. No occupancy required. | Existing ViewMembershipFinance. No automatic gate assignment for office payments. |
| EntranceCashier | Same five dedicated grants plus the operational entry grant. Requires actual entrance owner, correct assignment, JWT and database permissions, session and occupancy IDs. | Own purchase/renewal replay at original gate and existing gate balance access. No global ledger, generic CRUD or settlement grants. |
| ExitCashier | No management. | Existing exit payment and gate balance access. |
| Supervisor at a gate | No management. | CollectTickets and SettleMemberships required together for unified operations. History and receipt require the same supervisor and gate. Existing component permissions still apply. |
| Supervisor without gate | No management. | Existing SettleMemberships office scope only. |
| Anonymous | Existing boolean checks only. | No financial access. |

Role and permission seeders use stable IDs and missing-grant checks. Renew authentication after seeding. Login-only, stale, assigned-elsewhere and displaced cashier sessions cannot authorize these writes. Grant checks consult the database each time. Seeded default role mappings can be restored by a later normal seeding run.

## 9. Financial integrity and reconciliation

SQL Server tests verified the following examples.

| Population | Expected and observed result |
|---|---|
| 106 base payments plus purchase and renewal | EGP 125 base + 500 creation + 500 renewal = 1,125 across 108 payments. Employee totals were 520 and 605. |
| Same fixture, including another gate and the office | Two other EGP 500 payments remained unsettled. Payment revenue stayed EGP 2,125. Settlement activity was one EGP 1,125 receipt with two parking and two membership components. |
| Exit gate | EGP 30 exit-priced base and 25 sanction produced one EGP 55 receipt. The entrance retained its EGP 20. |
| Missing cashier | EGP 20 remained visible for review. Eligible amount was zero. Confirmation failed without a receipt. |
| Injected membership update constraint failure | The EGP 520 drawer stayed outstanding. No parent, parking batch, membership batch or success invalidation survived. |

Period revenue uses confirmed payment UTC time. Handover reports use settlement UTC time. Cairo date ranges use inclusive business days. All-date balances retain supported legacy records with unknown timestamps and never fabricate dates.

## 10. Concurrency, idempotency and notifications

Cashier writes first validate ownership under the existing cashier then gate occupancy locks. Request-keyed finance paths acquire the transaction-owned `NPark:Finance:request` before the financial gate resource `NPark:Finance:settle`. Membership writes also retain the existing membership request and profile/member locks. Creation stages attachment I/O before the drawer lock. Legacy membership confirmation takes its employee lock after the gate. Base and sanction confirmation take the gate before the ticket. Legacy daily collection takes the gate. Manual entry takes admission and vehicle reservations before the financial gate and releases it with preparation, before any hardware wait.

The whole-drawer writer uses serializable source reads and the shared gate lock. It does not issue a ticket-lock query per row. Archival retains its ticket lock and atomic transfer, and issuance retains its reservation and rowversion checks. Serializable SQL locks and concurrency tokens protect the source rows during these transitions. No gate financial lock spans MQTT, printing or an ACK wait. Application-lock waits are bounded at ten seconds. Ordinary database timeouts and deadlocks can still occur.

The snapshot hashes the gate, type, ordered category/source keys, references, employee, payment gate, amount, confirmation, action, pricing, subscriber evidence and eligibility. Movement between pending, ticket and archive preserves the stable key and equivalent evidence. Equal-total reassignment invalidates the preview. Confirmation rechecks ownership and permissions, locks request then gate, returns a matching stored receipt first, then re-resolves the complete population for new work. The fingerprint binds supervisor, gate, token and decimal total. Conflicting reuses fail. New membership fingerprints normalize the optional card and replay also checks the historical raw-card form.

A bounded lock-timeout test verified a safe conflict and successful identical retry. Tests race supervisors, both selected writers and software archival. The transaction pipeline owns rollback, verification and a single durable commit. Post-commit gate refreshes and dashboard invalidations signal readers to refetch. A failed refresh leaves money committed. The immutable parent is durable evidence. Auxiliary audit and notifications are best effort and can repeat on replay. Consumers should correlate on the parent ID.

## 11. Compatibility and rollout

1. Verify the intended SQL Server, database, migration history and backup. Run preflight on that target with read-only access. Resolve blockers before scheduling a maintenance window for schema locks and index creation. Follow the existing `Database:ApplyMigrationsOnStartup` policy.
2. Drain old IIS workers before serving writes from a new build. Old instances do not participate in every new lock and will not enforce the guard. Ensure all new instances use the same database and consistent settings. Apply the reviewed migration through the approved deployment process and run normal seeding. Reauthenticate users and reselect cashier gates. No fabricated occupancy grants are needed.
3. Compatibility mode preserves exact legacy selected totals and the previous 100-ID limit for those routes. The unified API already settles the whole drawer without that limit. Until cutover, legacy partial writes remain available. Keep office settlement independent.
4. Coordinate the future client release per gate. Enable `Finance:WholeDrawerGates:<gate-guid>` with value `true` using the canonical dashed GUID, or enable `Finance:WholeDrawerOnly` globally. Keep settings identical on every instance. The guard blocks new selected parking and gated membership confirmations plus daily, entrance and exceed collections with `Finance.WholeDrawerRequired`. Selected preview, history, prior receipt replay and gate-less office settlement remain available. Do not represent this policy as active while any old writer can still serve the gate.
5. Validate payment and receipt totals, ownership, refresh behavior and the cutover guard. For rollback, stop writes and check the Down restrictions first. An older client must not be allowed to bypass the activated policy. Preserve all historical data and use a compatible forward fix where rollback is unsafe.

## 12. Build results

Restore and the Debug net8.0 solution build succeeded with 0 errors and 31 warnings. EF found no pending changes. The reviewed SQL delta succeeded twice on an isolated database starting at the previous migration.

## 13. Test results

| Environment | Discovered | Executed | Passed | Failed | Skipped | Not executed including skips |
|---|---:|---:|---:|---:|---:|---:|
| Default | 251 | 107 | 107 | 0 | 144 | 144 |
| Isolated SQL Server and simulated MQTT | 251 | 251 | 251 | 0 | 0 | 0 |

These runs overlap. The full isolated run included the cases skipped by the default configuration. The 108-payment drawer took 1,012 ms to confirm including HTTP and audit in this local run.

See [verification results](TEST_RESULTS.md) for commands, discovery, execution, earlier failures, worker counts, timing and exclusions. The isolated runner creates disposable LocalDB databases and loopback Mosquitto listeners. It now removes the inherited database connection override while workers execute, restoring it afterward. No real hardware acknowledgment is claimed.

## 14. Risks and release blockers

- Live UID distribution, target collation, hardware acceptance and release-site configuration require an authorized target review. The test instance cannot establish those facts.
- Aggregate balances are SQL grouped. Detail joins are scoped to one page. A full canonical snapshot and frozen receipt use memory and disk proportional to the selected gate’s outstanding payment count. SQL contention, log capacity and response size at site peak remain unmeasured. The earlier dashboard production performance gate remains open.
- New employee batches preserve existing database decimal limits. Excessive or invalid totals fail atomically. No background retries can decide a disputed cash handover.
- The tests exercise SQL timeouts, races and a lost HTTP result. They do not force a network break at the precise SQL commit boundary or simulate every production deadlock schedule. Physical controllers, IIS overlap, frontend acceptance and live deployment were outside scope.
- Existing NuGet resolution and security warnings remain. No dependency upgrade was requested.

## 15. Backend-to-frontend handover

Use the [client integration checklist](FRONTEND_INTEGRATION.md). Retain nullable UID strings, frozen request bodies, precise expiration values, receipt UUIDs and an explicit supervisor confirmation. Never reconstruct a handover from a page of transactions. Treat a timeout as an unknown outcome and recover before considering another operation.

## 16. Definition of done

- [x] Dedicated management authorization, optional card assignment and SQL uniqueness.
- [x] Cardless subscriber ticket path, original identity and payment evidence preserved.
- [x] Gate/office attribution, whole-population balance and employee/category reconciliation.
- [x] Atomic whole-drawer receipt, scoped history, stale preview rejection and recovery.
- [x] Shared writer protection, legacy component history and coordinated-release guard.
- [x] Migration, preflight, API examples, client notes, build and isolated SQL verification.
- [x] No frontend, print service, protocol, framework or dependency changes. No production action.
- [ ] Release-only checks remain with the coordinated deployment. These include target-data approval, hardware and load acceptance, frontend migration and activation of the guard.
