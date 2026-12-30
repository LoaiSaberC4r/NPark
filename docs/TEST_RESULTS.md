# Verification

## Database startup resilience · NPARK-BE-STARTUP-001

**17 passed, 0 failed, 0 skipped** in the final run. All 15 startup cases passed, including closed-port and named-instance failures, warning throttling, shutdown, first-run recovery, migration policy, repair idempotency, seeding failure, worker release, HTTP 503 contracts, preflight and JWT enforcement. The two affected legacy duplicate-history and dashboard authorization tests also passed. The isolated instance had zero user databases after cleanup.

Restored the API and tests, then built both in Release for .NET 8 with zero errors. The final builds reported 17 API warnings and 12 test warnings, including existing NU1603, NU1902 and NU1903 notices. No dependency versions changed.

The focused run used .NET 8.0.34, disposable SQL Server 2025 LocalDB catalogs via `NPARK_TEST_SQL`, loopback HTTP and no live broker or hardware. A controlled timer advanced retries. The delayed SQL test targets a closed loopback port for the first scope, then uses a fresh catalog on the same running host.

```powershell
$filter = 'FullyQualifiedName~DatabaseStartupTests|FullyQualifiedName~UpgradesLegacyCashAndSettlementRecordsAndRejectsDuplicateHistory|FullyQualifiedName~DashboardV2InvalidationsOnlyAfterCommitAndForAuthorizedConnections'
dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-build --filter $filter
```

### Manual IIS staging check (not executed)

1. In an authorized, isolated Windows staging environment with no live controllers, activate IIS while SQL Server is unavailable. Record the application process ID.
2. Verify `GET /health/live` returns 200. Check for 503 with `DatabaseNotReady` and the configured `Retry-After` on both `GET /health/ready` and a business API.
3. Leave SQL unavailable for several minutes without sending more requests. Confirm continued retries, throttled warnings and no business processing.
4. Make the staging SQL instance available. Confirm migration validation, any authorized migration, historical reservation repair and seeding finish automatically.
5. Verify readiness returns 200 and normal authenticated requests succeed. Check for a single successful initialization and worker release, the original process ID and no manual restart.

## Dispenser V2 · 23 December 2026

See the [implementation report, risks and rollout](DISPENSER_V2_INTEGRATION.md). **273 distinct discovered tests have passing results, with 0 outstanding failures and 0 skips.** This is the union of the regression run and focused follow-up runs. Repeated tests count only once.

| Verification | Executed | Passed | Failed | Skipped |
|---|---:|---:|---:|---:|
| Six-worker Release regression, before two further cases | 271 | 271 | 0 | 0 |
| Updated V2, gate and parking protocols, legacy camera and subscriber MQTT cases | 62 | 62 | 0 | 0 |
| Final Dispenser V2 group, including the live loopback reader subscription | 22 | 22 | 0 | 0 |
| Final discovery, matched by ordinal test name against passing TRX results | 273 | 273 | 0 | 0 |

The discovered suite includes 125 SqlFact methods and 26 SqlBrokerFact methods. Both test environment variables were set. The isolated SQL Server LocalDB instance was `NParkDispenserV2`. Broker tests used Mosquitto on loopback. The full run used ports 33980–33985. Focused runs used port 33976. No live controller or site broker was used. The initial isolated end-to-end test failed at an assertion waiting for the new handler's capacity warning because the test logger excluded that category. The fixture now captures it. The repeat passed, including the occupancy assertion.

The API Release build completed with 0 errors and 41 warnings. NuGet reported pre-existing NU1902 and NU1903 notices for SixLabors.ImageSharp 3.1.12 and NU1603 for Serilog.Expressions resolution. Other warnings include existing nullable, platform, obsolete API and generated migration diagnostics. No dependency versions changed.

### Commands and evidence

PowerShell commands were run at the solution root. Output redirection is omitted. The regression harness copy only switches the assembly path from Debug to Release. Use a new results directory on each run.

```powershell
git fetch origin master
git log --oneline f1d6863b2411ead43935edb3646767b94264263c..origin/master
git switch --create feature/dispenser-v2 origin/master --no-track
sqllocaldb create NParkDispenserV2 -s
$out = "$env:TEMP\NParkDispenserV2"
dotnet restore NPark.Tests/NPark.Tests.csproj
dotnet build NPark.Api/NPark.Api.csproj --configuration Release --no-restore
dotnet build NPark.Tests/NPark.Tests.csproj --configuration Release --no-restore
dotnet ef migrations add AddDispenserV2TicketIdentity --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release
dotnet ef migrations script --idempotent --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build --output "$out\migrations.sql"
dotnet ef migrations script 20261223105219_MembershipGateSettlement --idempotent --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build --output "$out\patch.sql"
dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build
(Get-Content NPark.Tests/Run-IsolatedRegression.ps1 -Raw).Replace('bin\Debug','bin\Release') | Set-Content "$out\Run-Release.ps1"
& "$out\Run-Release.ps1" -Instance NParkDispenserV2 -Results "$out\full" -Workers 6 -FirstPort 33980
$env:NPARK_TEST_SQL = "Server=(localdb)\NParkDispenserV2;Integrated Security=True;TrustServerCertificate=True"
$env:NPARK_TEST_MQTT_PORT = "33976"
# Focused tests ran with a dedicated listener bound only to 127.0.0.1 on this port.
dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --output "$out\targeted" --no-restore --filter "FullyQualifiedName~DispenserV2|FullyQualifiedName~ParkingEventProtocolTests|FullyQualifiedName~GateProtocolTests|FullyQualifiedName~MqttQrCompletesSubscriberExit|FullyQualifiedName~VehicleNumberDisplayAndLegacyCapture" --logger "trx;LogFileName=verified.trx" --results-directory "$out"
dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-restore --filter "FullyQualifiedName~DispenserV2" --logger "trx;LogFileName=final.trx" --results-directory "$out"
dotnet vstest NPark.Tests/bin/Release/net8.0/NPark.Tests.dll --ListTests
git diff --check
```

The 271-case run preceded the final receipt mapping and compatibility checks. The focused runs covered the changed paths and two additional SQL/MQTT cases. The last 22-case pass sent the paid V2 QR through the actual loopback reader subscription, captured a 16-byte exit command, returned a correlated simulated 13-byte ACK, and verified archival and replay. None of the simulator results establishes physical acceptance.

The migration add command records scaffolding history. Do not regenerate a checked-in migration. Script generation used the existing design-time factory. Model drift check returned no pending changes. The integration test rehearsed a populated downgrade to the previous schema before V2 issuance, ran the idempotent patch twice, checked original GUID and UniqueCode, then verified checks, uniqueness, immutable history and the rollback guard. The trigger is created in its own dynamic SQL batch to support the idempotent wrapper.

An additional SQL plan check used a separate, newly named LocalDB database and the following commands. The plan query file inserted 20,000 synthetic index keys, updated statistics with FULLSCAN, enabled STATISTICS XML and ran parameterized exact-match queries. These synthetic index keys represent no hardware activity.

```powershell
$server = '(localdb)\NParkDispenserV2'
$database = 'NParkV2Plan_' + [guid]::NewGuid().ToString("N")
$env:NPARK_EF_CONNECTION = "Server=$server;Database=$database;Integrated Security=true;TrustServerCertificate=true"
dotnet ef database update 20261223105219_MembershipGateSettlement --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build
1..2 | ForEach-Object { sqlcmd -S $server -d $database -E -C -b -i "$out\patch.sql" }
sqlcmd -S $server -d $database -E -C -b -y 0 -i "$out\plan.sql" -o "$out\plan.txt"
```

| Representative SQL filter | Actual plan |
|---|---|
| Parking + binary(13) QR, selecting ticket and gate | Unique nonclustered index seek and clustered key lookup, one row read each |
| Parking + controller + hardware gate + sequence | Unique nonclustered index seek and clustered key lookup, one row read each |
| First historical lane ordered by gate for a controller | Covering index seek, one row read |

Coverage includes the three device fixtures, single-byte event corruption, unsigned ranges, embedded framing bytes, supported reader transports, QoS and ACK order, overflow, time-aware LPR, pending vehicle conflicts, concurrent issuance, controller reassignment, SQL collisions and rollback, restart, missing ACK timestamp, heartbeat exclusions, cross-parking denial, unpaid and unknown QR denial, renewal and reprinting, hardware exit confirmation and archive replay. Existing gate, pricing, entry, subscriber, membership, sanction, settlement, dashboard, migration and recovery tests ran in the regression suite. Real gate movement, physical QR reader output, printer operation, device clock offset, offline flash persistence and site ACLs remain unverified.

## NPARK-BE-MEMBERSHIP-05 · 23 December 2026

**All 251 discovered tests passed in a single isolated run.** This covers the .NET 8 backend, disposable SQL Server databases and simulated gate traffic. See the [implementation report](MEMBERSHIP_GATE_SETTLEMENT_REPORT.md) for the release conditions and [client handover](FRONTEND_INTEGRATION.md) for the new flow.

### Final verification

Branch `codex/npark-be-membership-05` starts at `4160b62f5f8ff121d9b0e62242a3443552836b8a`. Restore succeeded with SDK 11.0.101. The Debug net8.0 build completed in 12.84 seconds with **0 errors and 31 warnings**. NU1603 resolved Serilog.Expressions 4.0.0 for the requested 3.4.2. Existing package advisories NU1902 and NU1903 involve ImageSharp, MailKit and MimeKit. The build also reported nullable, naming, obsolete MQTT API and xUnit diagnostics. Package references did not change. EF CLI 9.0.10 reported no pending model changes.

| Run | Discovered | Executed | Passed | Failed | Skipped | Not executed including skips |
|---|---:|---:|---:|---:|---:|---:|
| Solution without SQL and MQTT test variables | 251 | 107 | 107 | 0 | 144 | 144 |
| Isolated SQL Server and simulated MQTT | 251 | 251 | 251 | 0 | 0 | 0 |

The rows overlap. The isolated run covers all 144 cases skipped by the default run. There were no additional blocked cases. Both used `NPark.Tests/bin/Debug/net8.0/NPark.Tests.dll` with SHA-256 `AA98A095D375764B9D36D805941B4026B1D69618DB7751842472F319064713B8`, rechecked after testing.

The [isolated runner](../NPark.Tests/Run-IsolatedRegression.ps1) recorded 30, 31, 34, 45, 39, 32 and 40 passes in groups 0 through 6 between 13:22:02 and 13:28:42 UTC+02. The TRX files contained 251 distinct test IDs. The case-sensitive comparison against discovery had no differences. No earlier result was substituted. Tests used disposable databases on a dedicated SQL Server Express LocalDB 17.0.4025.3 instance and private loopback Mosquitto listeners on ports 31910–31916 with persistence disabled.

Run the following from the solution root in PowerShell with a dedicated test instance, an unused results directory and free local broker ports. The default run has no integration variables. Use only an isolated SQL connection for EF design-time commands and keep startup migration disabled there.

```powershell
dotnet restore NPark.sln
dotnet build NPark.sln --no-restore
dotnet test NPark.sln --no-build --logger "trx;LogFileName=default-final.trx" --results-directory "$env:TEMP\NParkMembership05"
dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --no-build
.\NPark.Tests\Run-IsolatedRegression.ps1 -Instance NParkMembership05 -Results "$env:TEMP\NParkMembership05\verified" -Workers 7 -FirstPort 31910
```

### Focused checks and migration rehearsal

- The [drawer tests](../NPark.Tests/GateSettlementTests.cs) cover all-date handover, employee and category reconciliation, stale equal-value changes, review blocks, loss of the HTTP response, restart recovery, supervisor and legacy writer races, SQL rollback, lock timeout, concurrent archival, previous receipts and the partial-settlement guard. The mixed drawer contained 108 payments totalling EGP 1,125 across two cashiers. Its confirmation took **1,012 ms** including HTTP and audit in the final parallel run. One logical receipt linked four component batches. Payment revenue stayed EGP 2,125 across all gates and the office. This is one fixture measurement. Site capacity and peak latency remain unverified.
- The new drawer tests, [membership integration tests](../NPark.Tests/MembershipFinanceIntegrationTests.cs) and existing workflow suites cover role, gate and occupancy checks, normalized and concurrent card identity, cardless entry and exit, payment attribution, replay, notifications, and dashboard and finance reporting. Gate acknowledgments came from test fixtures only.
- Fresh migrations and an upgrade from `20261216192346_ExitCaptureReceipts` ran on disposable databases. Populated upgrade tests checked unsafe card data, preserved payments and standalone receipts, filtered uniqueness and refusal of unsafe rollback. The read-only [preflight](MEMBERSHIP_GATE_PREFLIGHT.sql) and the [idempotent upgrade](MEMBERSHIP_GATE_SETTLEMENT.sql) were rehearsed separately. An initial sqlcmd run exposed a filtered-index session option requirement. After adding the session settings, two consecutive applications with `sqlcmd -b` succeeded. The migration history and filtered index were checked.
- Earlier targeted failures exposed a historical test model that included the new parent and an incorrect HTTP expectation for a blank request ID. The first isolated run passed 247 of 249 cases. The exit fixture needed to set its base price and an inherited design-time connection overrode the startup test's own database. After correcting the fixture and adding archive and historical replay cases, 250 of 251 passed with only the environment issue remaining. The runner now clears the inherited connection during tests and restores it on exit. The four focused cases passed together, followed by the complete isolated run above.

After testing, the dedicated instance contained zero user databases. The instance and test brokers were removed. No target database, production broker, live controller, IIS cluster, Angular client or production-scale load was used. Commit-boundary network loss was not injected. Receipt recovery was verified after a successful commit and a discarded HTTP response.

## NPARK-BE-DASHBOARD-04 · 20 December 2026

**All 242 isolated tests passed. Production performance remains a release blocker.** The contention test measures conflicts and verifies recovery and invariants. A pass permits first-attempt deadlocks. See the [implementation report](DASHBOARD_V2_REPORT.md) and [parity matrix](DASHBOARD_V2_PARITY.md).

### Final build and regression

The branch `codex/npark-be-dashboard-04` starts at `4e343b0f1626f748237b18323ac19ceecaa2e097`. Restore succeeded. The Debug net8.0 build completed with 27 warnings and 0 errors. NU1603 resolved Serilog.Expressions 4.0.0 for the unavailable 3.4.2 request. The build reported NU1902/NU1903 advisories involving ImageSharp, MailKit and MimeKit, plus obsolete MQTT APIs, nullability, naming and xUnit warnings. Review these separately before rollout. Dependencies were unchanged. EF reported no pending model changes. No migration is required.

Every result below used the same `NPark.Tests/bin/Debug/net8.0/NPark.Tests.dll` with SHA-256 `2699C465BBBECDC8354E913E0A7061AEA0D9C68086C8E7C6DC0FB851B9908F70`. The hash was rechecked after the isolated suite.

| Run | Discovered | Passed | Failed | Skipped | Blocked |
|---|---:|---:|---:|---:|---:|
| Default solution without integration variables | 242 | 107 | 0 | 135 | 0 |
| Isolated SQL Server and simulated MQTT | 242 | 242 | 0 | 0 | 0 |

The rows overlap. The [isolated runner](../NPark.Tests/Run-IsolatedRegression.ps1) checked all 242 distinct TRX test IDs against discovery. Groups 0–6 passed 33, 44, 38, 31, 39, 28 and 29 tests respectively. No failed group was replaced. The first case started at 17:40:25 and the last finished at 17:46:55 UTC+02. Each worker used a private loopback Mosquitto listener on ports 34150–34156 with persistence disabled. SQL fixtures used disposable `NParkV2Test_<GUID>` databases on a dedicated SQL Server 2025 Express LocalDB instance. After the comparisons, no user databases remained on that instance. No live controller, production database or production broker was used.

- [Parity tests](../NPark.Tests/DashboardParityTests.cs) cover two original tickets with five payments totalling EGP 250, exclusion of an unpaid assessment, archival, both averages, all settlement states, grouped and empty later pages, missing keys, leader and gate links, missing sources, scope denial and receipt navigation.
- Daily collection tests cover confirmed and historical amounts, prior-day exclusion, current balances, an exit-priced archive, ambiguous attribution, duplicates, unchanged timestamps, preview, receipts and supervisor scope. Period revenue stays tied to reliable confirmation evidence.
- [Dashboard integration](../NPark.Tests/DashboardV2Tests.cs) and [verification](../NPark.Tests/DashboardV2Verification.cs) cover the API schemas, retired routes, permissions, free versus paid membership events, navigation and reconciliation. Existing capacity, admission, exit, payments, settlement, idempotency and MQTT workflows ran in the full suite.

### Concurrent operations on one database

[DashboardSharedDatabaseContention](../NPark.Tests/DashboardContentionTests.cs) started with 71 live and 1,930 archived tickets. Each of 20 rounds overlapped two warmed HTTP dashboard reads with four in-process commands on the same database. These commands authorize entry, complete a software exit, confirm a sanction payment and settle a separate base payment. The fixture retries a conflicted request once after all six attempts return, retaining the original command identity. It then acknowledges the entry and deliberately races two completion attempts. That last step is outside the timed round. The two standalone trials used separate fresh catalogs, ran sequentially and are repeats of the same test.

All times are **P50 / P95 in milliseconds**, using nearest ranks. First-attempt samples include conflicts. The recovery row includes the time needed to complete all six operations successfully.

| Operation | Seven-worker suite, serializable reads | Standalone, serializable reads | Standalone, snapshot reads |
|---|---:|---:|---:|
| Overview | 187.7 / 404.4 | 51.2 / 201.8 | 36.1 / 83.0 |
| Finance summary | 200.5 / 787.9 | 77.0 / 372.5 | 60.9 / 106.8 |
| Entry authorization | 310.8 / 1412.8 | 198.3 / 1217.0 | 94.2 / 1213.1 |
| Exit completion | 314.6 / 1424.0 | 203.0 / 1199.0 | 94.6 / 1195.6 |
| Payment confirmation | 331.8 / 1409.6 | 219.0 / 1454.2 | 111.3 / 1226.7 |
| Supervisor settlement | 307.6 / 1264.9 | 192.7 / 1453.4 | 86.4 / 1202.5 |
| Round through recovery | 438.7 / 1527.7 | 246.1 / 1515.8 | 133.1 / 1270.7 |
| EF asynchronous reader | 0.4 / 87.4 | 0.4 / 59.5 | 0.4 / 24.2 |

| Measurement | Seven-worker suite | Standalone default | Standalone snapshot |
|---|---:|---:|---:|
| Successful asynchronous reader executions | 2,745 | 2,495 | 2,419 |
| Cumulative row and page lock wait delta (ms) | 26,714 | 22,424 | 16,141 |
| First attempts mapped to SQL deadlocks / attempts | 53 / 120 | 29 / 120 | 18 / 120 |
| Other reported first-attempt conflicts | 0 | 0 | 0 |
| Observed SQL timeouts | 0 | 0 | 0 |
| Unrecovered requests or observed capacity violations | 0 | 0 | 0 |
| Slowest round through recovery (ms) | 5,373.2 | 9,232.8 | 10,048.2 |

Overview commitments stayed within 70–72 for a 100-slot facility. Every run ended with 71 vehicles inside, no reservations, 20 sanction transactions and 20 receipts. All summary cohorts reconciled in the probe. No first-attempt failure was counted as a separate passing test.

### SQL evidence and limits

- The interceptor times successful asynchronous EF reader calls until a reader is returned. It excludes result enumeration and does not capture every SQL command. Timeout counts use intercepted error -2. Reader and wait totals include recovery and the follow-up completion race. The wait delta uses `sys.dm_db_index_operational_stats` for the fixture database and sums concurrent row/page waits.
- The application maps SQL deadlock victims to `Common.Conflict`. The standalone default trial recorded seven Overview, nine entry, two exit and eleven settlement conflicts. The snapshot trial recorded eleven entry, one exit, one payment and five settlement conflicts. No snapshot dashboard request conflicted in this sample.
- The dedicated instance’s `system_health` ring buffer contained 49 and 38 deadlock graphs respectively for those two catalogs. Each included 20 additional pairs of competing `GateOperations` completion updates from the deliberate replay after the timed round. The remaining graphs included entry and settlement inserts waiting on `IX_PendingEntryRequests_TicketId` and `PK_Tickets`, and session counts contending with gate updates and archive insertion. Investigate lock acquisition order and actual query plans in these paths. Changing dashboard read isolation alone left operational deadlocks.
- The separate 20-sample warm read test within the seven-worker suite measured P50 / P95 of 24.7 / 27.9 ms for Overview, 12.6 / 14.8 ms for Inside, 51.7 / 65.9 ms for finance summary and 195.1 / 230.3 ms for occupancy history. Its database had no overlapping command load. The separate last-slot concurrent entry, exit and Overview test took 111.0 ms.
- Overview now groups live session counts by customer in one query. Its measured P95 was below the previous proposed 500 ms threshold in these runs. The sample includes failed first attempts, and the suite’s slowest mixed Overview took 3,756.9 ms. This cannot certify successful-response latency or explain the earlier 1,925.5 ms observation. Test representative data sizes, sustained arrival rates, actual network paths and production-like SQL resources before release. Keep transaction guarantees and obtain explicit approval for any production isolation change.

### Reproduction on disposable infrastructure

Use Windows with .NET SDK 11.0.101, .NET 8.0.34, EF CLI 9.0.10, LocalDB 17.0.4025.3 and Mosquitto on PATH. Start in a clean shell with integration variables unset and a fresh results directory. The optional snapshot switch is guarded by a LocalDB server check and generated test catalog name.

```powershell
$tmp = Join-Path $env:TEMP 'npark04'
sqllocaldb create NParkDash04 -s
dotnet restore NPark.sln
dotnet build NPark.sln --no-restore
dotnet test NPark.sln --no-build
$env:NPARK_EF_CONNECTION = 'Server=(localdb)\NParkDash04;Database=NParkDash04Design;Integrated Security=True;TrustServerCertificate=True'
dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --no-build
& ./NPark.Tests/Run-IsolatedRegression.ps1 -Instance NParkDash04 -Results "$tmp/suite" -Workers 7 -FirstPort 34150
$env:NPARK_TEST_SQL = 'Server=(localdb)\NParkDash04;Integrated Security=True;TrustServerCertificate=True'
foreach ($mode in '0','1') {
    $env:NPARK_TEST_DASHBOARD_SNAPSHOT = $mode
    dotnet test NPark.Tests --no-build --filter 'FullyQualifiedName~DashboardSharedDatabaseContention' --logger 'console;verbosity=detailed'
}
Remove-Item Env:\NPARK_TEST_DASHBOARD_SNAPSHOT, Env:\NPARK_TEST_SQL, Env:\NPARK_EF_CONNECTION
```

The local evidence under `%TEMP%\npark04` includes `final-*.log`, `suite/group*.trx`, `mixed-default.log`, `mixed-snapshot.log` and the deadlock resource and process extracts. Results below are historical.

## NPARK-BE-DASHBOARD-03 · 20 December 2026

### Final backend build

All seven isolated workers used **one build** on `codex/npark-be-dashboard-03`, based on `f212755b8c44bd8a10645f124f364d430278a8c1`. The working code tree is `ad8967bf0e11f28e6f8f4c2c46c197ecfaf00989`. This Git tree was generated in a temporary index from HEAD with the complete changes under NPark.Api, NPark.Application, NPark.Infrastructure and NPark.Tests, including new files. It excludes documentation and the noncompiled text export. No commit was created. SHA-256 of `NPark.Tests/bin/Debug/net8.0/NPark.Tests.dll` was `458b1e426a7ecd87d4f37a6cecca0254d1235ac2fe3fb6e03dc24d650b9117ca`.

| Run | Discovered | Passed | Failed | Skipped | Blocked |
|---|---:|---:|---:|---:|---:|
| Default solution, no integration variables | 238 | 107 | 0 | 131 | 0 |
| Isolated test assembly, SQL Server and simulated MQTT | 238 | 238 | 0 | 0 | 0 |

The isolated run includes the default tests. Do not add the rows. Groups 0–6 passed 39, 28, 29, 32, 43, 37 and 30 cases respectively. TRX names exactly match discovery with 238 distinct test IDs. First start 15:09:58, last finish 15:16:40 UTC+02. No failed group was replaced with a retry. During development a worker could claim a synthetic hardware event before the test handler. Deferring that fixture's recovery time made the handler deterministic. All groups ran after this fix.

Restore completed. Build succeeded with 46 warnings and zero errors. NU1603 resolves Serilog.Expressions 4.0.0 for an unavailable 3.4.2 request. NU1902 and NU1903 include package advisories for ImageSharp, MailKit and MimeKit. Other warnings include obsolete members, nullable annotations, unawaited calls and xUnit2031. No dependencies were upgraded. EF returned exit code 0 and reported no pending model changes. No migration script is needed.

### Reproduction

Windows 10 Pro x64, PowerShell 7.6.9, .NET SDK 11.0.101, .NET 8.0.34 installed, Debug net8.0, VSTest 18.12.0, EF CLI 9.0.10, SQL Server 2025 LocalDB Express 17.0.4025.3 and Mosquitto 2.1.2. Run from the solution root with a fresh output directory. The instance below was created specifically for this work.

```powershell
$tmp = Join-Path $env:TEMP 'npark03'
New-Item -ItemType Directory -Path $tmp -Force
sqllocaldb create NPark03 -s
dotnet restore NPark.sln
dotnet build NPark.sln --no-restore
dotnet test NPark.sln --no-build
& ./NPark.Tests/Run-IsolatedRegression.ps1 -Instance NPark03 -Results "$tmp/suite" -Workers 7 -FirstPort 30990
dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --no-build
```

The [runner](../NPark.Tests/Run-IsolatedRegression.ps1) uses `dotnet vstest <assembly> --ListTests`, distributes unique method names round-robin and runs `dotnet vstest <assembly> "--TestCaseFilter:<filter>" "--ResultsDirectory:<suite>" "--Logger:trx;LogFileName=group<n>.trx" "--Logger:console;verbosity=normal"`. Each saved `filter<n>.txt` contains an OR of exact FullyQualifiedName values, keeping theory cases with their method. Local logs, discovery, filters and TRX outputs are under `%TEMP%\npark03` outside source control.

- `NPARK_TEST_SQL=Server=(localdb)\NPark03;Integrated Security=True;TrustServerCertificate=True`. Fixtures use new `NParkV2Test_<GUID>` catalogs, apply real SQL migrations and dispose the databases. No user databases remained after verification.
- `NPARK_TEST_MQTT_PORT` was 30990–30996, one anonymous listener bound exclusively to 127.0.0.1 per worker, persistence disabled. Brokers stopped after testing. Offline scenarios deliberately use an unavailable port. No live gate or production broker was contacted.
- The isolated timing repeat used the same SQL variable and test DLL with no further build. The fixture selects an offline broker explicitly.

```powershell
$env:NPARK_TEST_SQL='Server=(localdb)\NPark03;Integrated Security=True;TrustServerCertificate=True'
dotnet vstest NPark.Tests/bin/Debug/net8.0/NPark.Tests.dll "--TestCaseFilter:FullyQualifiedName~DashboardV2CairoBoundariesCapacityAndPerformance" "--ResultsDirectory:$tmp/perf" "--Logger:trx;LogFileName=idle.trx"
```

### What was exercised

| Area | Evidence |
|---|---|
| Facility lock and lifecycle | DashboardV2LastSlotIsEnforcedAcrossEntrances required one success and one ParkingFull without client retry. DashboardAdmission tests cover two available slots, a competing configuration writer, reduction, replay, restart, manual, subscriber and hardware event paths, null and nonpositive slots, concurrent exit and admission. Lifecycle and recovery tests cover ACK before issuance, paid failed attempts, terminal release, retry and exit archival. |
| Money | Settlement and membership cohorts, independent sanctions, archives, missing confirmation timestamps, null cashier/gate filters, office fees, all-date outstanding groups, settlement replay, amount and count links, paging, receipt lines and trend reconciliation. Original finance and membership assertions now use the canonical APIs. |
| Access | Authenticated Admin, gate-scoped supervisor, missing membership authority, cross-gate source ID with empty scoped totals, lost authority after persisted role change, cashier denial, protected profiles, direct receipt ownership and existing session tests. |
| Contract and analytics | Typed Swagger responses for 22 dashboard paths, two explorers, balances and profile. Removed routes absent from OpenAPI and rejected by HTTP. Cairo 23/25-hour days, midnight, range validation, stable archived TicketId, evidence warnings, historical snapshots, duration bands, invalid samples and representative navigation links. |
| Realtime | Commit versus rollback, authenticated audience, reconnect, gate stream isolation, unavailable delivery and no command publication by dashboard reads. |

### Performance and limits

Warm local HTTP timings in milliseconds. Each path used a warm-up and 20 sequential samples in a fixture with 105 active tickets, 1,900 archives and 1,900 completed software exits. The first measurement shared the host with other regression workers. The repeat ran alone with plan sampling and is one additional execution of a previously passed test.

| GET under /api/Dashboard/v2 | Parallel P50 | Parallel P95 | Alone P50 | Alone P95 | Prior proposed P95 ceiling |
|---|---:|---:|---:|---:|---:|
| overview | 1135.8 | 1925.5 | 49.6 | 153.2 | 500 |
| tickets?view=Inside | 21.4 | 98.7 | 22.0 | 35.8 | 500 |
| finance/summary | 338.3 | 458.5 | 60.1 | 138.3 | 1000 |
| occupancy/history?from=2026-11-23&to=2026-11-25 | 596.7 | 862.3 | 214.3 | 503.5 | 3000 |

The concurrent overview, software exit and admission test took 1,134.1 ms for the initial overlapping tasks, with a consistent snapshot and one final commitment after conflict handling. This single observation is not a percentile. The parallel overview P95 exceeds the earlier local target. Independent workers use separate databases, so this run cannot attribute the overhead to row blocking. See the [database review](DASHBOARD_V2_REPORT.md#database-and-performance). Measure same-database peak load including payments and settlements on staging. Production traffic, distributed notification delivery, Angular acceptance and physical hardware were outside this run.

## Anonymous LPR vehicle detection

17 December 2026 · `codex/anonymous-lpr-vehicle-detection` · base `f3f1020`. See the [implementation report](EXIT_BACKEND_REPORT.md#anonymous-lpr-vehicle-detection) for replay semantics and release requirements.

**223 passed, 0 failed, 0 skipped with the isolated fixtures enabled.** All six processes exited successfully. The 22 focused LPR cases are included once. The combined TRX reports contained 223 distinct test IDs and 223 distinct names by ordinal comparison, exactly matching discovery. The LPR report matched every selected method from both files.

| Run | LPR | Group 0 | Group 1 | Group 2 | Group 3 | Group 4 |
|---|---:|---:|---:|---:|---:|---:|
| Broker port | 39573 | 39574 | 39575 | 39576 | 39577 | 39578 |
| Passed | 22 | 32 | 65 | 46 | 24 | 34 |

### Environment and execution

Commands ran from the solution root on Windows with SDK 11.0.101 and .NET 8.0.34. The SQL fixtures migrated disposable databases on a dedicated SQL Server 2025 LocalDB instance, `NParkAnonLpr17`. The full run used six separate, nonpersistent Mosquitto listeners on 127.0.0.1, ports 39573–39578, with simulated controllers. No live database, site broker, physical controller, IIS change or network reconfiguration.

| Command | Result |
|---|---|
| `dotnet restore` | Succeeded. Existing NU1603 package fallback and NU1902/NU1903 advisories for MailKit, MimeKit and ImageSharp. No package changes. |
| `dotnet build --no-restore` | Succeeded with 27 warnings and zero errors on the build used for the full run. |
| `dotnet test --no-build` | Default environment, 106 passed and 117 skipped because the fixture variables were unset. Those cases require SQL or SQL and MQTT. |
| `dotnet test NPark.Tests/NPark.Tests.csproj --filter "FullyQualifiedName~LprExitIntegrationTests\|FullyQualifiedName~ExitLprConcurrencyTests"` | Zero matches. Both files contribute to the partial class `ParkingWorkflowIntegrationTests`. The focused run selected all their methods explicitly. |
| `dotnet test NPark.Tests/NPark.Tests.csproj --no-build --list-tests` | 223 cases discovered. |

The first six-case probe had five passes and one HTTP 409 when independent plates and UUIDs were submitted together. A serializable search across historical device IDs could block unrelated receipt inserts. The application project could not compile a SQL-specific query directly. Moving that query to the infrastructure layer kept the existing exclusive request lock and scoped the read hint to one lookup. The two-case retest passed, including all six unrelated submissions. The earlier probe, retest and default run do not count toward the full suite.

### Reproducing the selection

Set `NPARK_TEST_SQL` to the dedicated LocalDB connection and `NPARK_TEST_MQTT_PORT` to a different loopback test listener in each process. Use this PowerShell selection for the two requested files.

```powershell
$files = 'NPark.Tests/LprExitIntegrationTests.cs', 'NPark.Tests/ExitLprConcurrencyTests.cs'
$filter = (Get-Content -LiteralPath $files | ForEach-Object {
    if ($_ -match '^    public (?:async )?Task (\w+)\(') {
        "FullyQualifiedName=NPark.Tests.ParkingWorkflowIntegrationTests.$($Matches[1])"
    }
}) -join '|'
dotnet test NPark.Tests/NPark.Tests.csproj --no-build --filter "$filter" --logger "trx;LogFileName=lpr.trx"
```

For the remaining five processes, distribute the other workflow methods in discovery order by zero-based index modulo five. Assign the other distinct classes in sorted order by the same rule. Join exact method filters and `FullyQualifiedName~NPark.Tests.<class>.` filters within each group with `|`. Use a separate TRX filename for each run.

### Coverage and limits

| Cases | Evidence |
|---|---|
| TC-01 to TC-08 | Original JSON body without JWT, device headers or occupancy, legacy headers unable to change the gate, unknown and ambiguous addresses, invalid stored IP and plate, receipt rollback, entrance normalization and subscriber button lock with simulated ACKs. |
| TC-09 to TC-16 | Frontend notification and manual exit, autonomous Backend authorization, unpaid base or sanction, overnight validity, pending entry, multiple local tickets and a foreign-only plate. |
| TC-17 to TC-22 | Exact replay and conflict, independent concurrent plates, competing gates, both payment lock orders, fresh attempts, timeouts, late ACK isolation, successful ACK and archive with one payment. |
| TC-23 to TC-25 | Anonymous user calls and hub negotiation denied, gate audience separation, retired device receipts without raw captures, ambiguous history and changed parking, restart and archive replay. Capture tests record notifier calls in the fixture. Separate WebSocket tests exercise actual hub authorization and audiences. |
| TC-26 | [Ingress verification](EXIT_BACKEND_REPORT.md#trusted-lpr-ingress) remains a production release blocker. The loopback suite cannot establish site restrictions, physical movement or deployed sender behavior. |

## PR 15 correction verification

17 December 2026 · `codex/npark-exit-backend-v2` · code `75a6dd6` · starting head `c1f541c`. The [correction report](EXIT_BACKEND_REPORT.md#pr-15-correction-report) identifies the findings, changes and deployment blockers.

**220 discovered, 220 passed, 0 failed, 0 skipped on the first corrected-build run.** All six groups returned 0. No reruns were needed. The combined TRX files had 220 distinct IDs and 220 distinct case-sensitive test names, with no missing or extra names against discovery. The 25 focused passes are counted separately.

### Isolated environment

Windows 10 x64, .NET SDK 11.0.101, .NET 8.0.34 test host, EF CLI 9.0.10 and SQL Server 2025 LocalDB 17.0.4025.3. Dedicated instance `NParkFix15` with the existing disposable SQL test fixtures and real migrations. Each Mosquitto broker used its own temporary configuration with `listener <port> 127.0.0.1`, anonymous access limited to that local test setup and persistence disabled. Each full-suite test process had its own environment and broker port. No site database, shared broker, camera or physical controller.

### Commands and exit codes

Executed from the repository root with PowerShell. Log redirections omitted. The setup, repository, build and model checks below each returned 0. The database and port settings were scoped to the test processes.

```powershell
git status --short
git log -1 --oneline
git -c credential.interactive=false fetch origin master codex/npark-exit-backend-v2 refs/pull/15/head
git rev-parse HEAD origin/master origin/codex/npark-exit-backend-v2
git log --oneline c1f541c..origin/codex/npark-exit-backend-v2
dotnet --info
dotnet ef --version
sqllocaldb create NParkFix15 17.0 -s
$dir = Join-Path $env:TEMP 'npark-pr15-corrections'
$env:NPARK_TEST_SQL = 'Server=(localdb)\NParkFix15;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=30'
$env:NPARK_EF_CONNECTION = $env:NPARK_TEST_SQL + ';Database=NParkFix15Rehearsal'
sqlcmd -S '(localdb)\NParkFix15' -d master -E -b -Q 'SELECT @@VERSION' -W
dotnet restore NPark.sln
# Probe each dedicated local listener, ports 39751 through 39756
mosquitto_pub -h 127.0.0.1 -p $port -t test/connect -m ping -q 1
dotnet build NPark.Api/NPark.Api.csproj --configuration Release --no-restore
dotnet build NPark.Tests/NPark.Tests.csproj --configuration Release --no-restore
dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --configuration Release --no-build
git diff --check
git diff --cached --check
```

The final incremental API build reported 8 warnings and the test build 9 warnings, both with zero errors. Restore included existing NU1603 resolution of Serilog.Expressions 4.0.0 for requested 3.4.2 and NU1902/NU1903 advisories for ImageSharp, MailKit and MimeKit. Earlier builds also reported nullable, obsolete API and analyzer warnings. No package upgrades. EF reported no pending model changes. No new migration generated or applied.

### Focused verification

Each selection returned 0 on its first execution. Each had zero failures and skips. These results overlap the full suite and are excluded from the total. The first filter ran before the other new tests were added. The races selection used its own build output while the earlier run was still active.

```powershell
$env:NPARK_TEST_MQTT_PORT = '39751'
dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-build --filter "FullyQualifiedName~Pr15|FullyQualifiedName~ExitV2Lpr|FullyQualifiedName~ExitV2Active" --logger "console;verbosity=normal" --logger "trx;LogFileName=policy.trx" --results-directory "$dir"
$env:NPARK_TEST_MQTT_PORT = '39752'
dotnet build NPark.Tests/NPark.Tests.csproj --configuration Release --no-restore --output "$dir/racesbin"
dotnet vstest "$dir/racesbin/NPark.Tests.dll" --TestCaseFilter:"FullyQualifiedName~Pr15Base|FullyQualifiedName~Pr15LprOwns|FullyQualifiedName~Pr15Overnight|FullyQualifiedName~Pr15Lost|FullyQualifiedName~Pr15Hardware" --Logger:"console;verbosity=normal" --Logger:"trx;LogFileName=races.trx" --ResultsDirectory:"$dir"
$env:NPARK_TEST_MQTT_PORT = '39753'
dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-build --filter "FullyQualifiedName~Pr15Mapping|FullyQualifiedName~ExitV2ChangedController" --logger "console;verbosity=normal" --logger "trx;LogFileName=mapping.trx" --results-directory "$dir"
$env:NPARK_TEST_MQTT_PORT = '39754'
dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-build --filter "FullyQualifiedName~Pr15FailedLpr|FullyQualifiedName~Pr15FreshReading|FullyQualifiedName~Pr15Frontend" --logger "console;verbosity=normal" --logger "trx;LogFileName=channels.trx" --results-directory "$dir"
```

| Run | Passed | Key observations |
|---|---:|---|
| policy | 14 | Scoped Supervisor access and denials, card-only and plated visitors, SQL count and paging, current-state captures, terminal history, reboot, replay and competing gates |
| races | 6 | Both ticket-lock orderings for base and overnight payments, lost HTTP response, late ACK against a new command, capture archival and mixed Supervisor settlement concurrent with hardware archive |
| mapping | 2 | Four operation types checked before claim. A protected writer blocks dispatch, and a controlled publisher blocks the next writer through settlement |
| channels | 3 | Independent ordinary sanction evidence, QR and legacy requests after LPR failure, keyed replay during a different operation and Frontend mode after failure |

### Full corrected-build regression

```powershell
dotnet test NPark.Tests/NPark.Tests.csproj -c Release --no-build --list-tests
# Per process with its own port, filter and TRX
dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-build --logger "console;verbosity=normal" --filter $filter --logger "trx;LogFileName=full$i.trx" --results-directory "$dir"
```

Discovery returned 0. Distribute ParkingWorkflowIntegrationTests methods by zero-based discovery index modulo six. Assign remaining sorted distinct classes by the same rule. Join `FullyQualifiedName=NPark.Tests.ParkingWorkflowIntegrationTests.<method>` and `FullyQualifiedName~NPark.Tests.<class>.` clauses with VSTest OR. The local `full0.filter` through `full5.filter` files preserve the actual selections. Each process used Start-Process with a separate NPARK_TEST_MQTT_PORT. Compare the case-sensitive multiset of the test names in TRX to discovery and check distinct test IDs.

| Group | Additional classes | Broker port | Passed | Failed | Skipped | Exit |
|---|---|---:|---:|---:|---:|---:|
| 0 | DatabaseStartupTests, ParkingEventProtocolTests | 39751 | 41 | 0 | 0 | 0 |
| 1 | ExitConfigurationTests, ParkingFinanceTests | 39752 | 25 | 0 | 0 | 0 |
| 2 | GateProtocolTests, PricingHierarchyDomainTests | 39753 | 48 | 0 | 0 | 0 |
| 3 | LegacyMigrationTests, PricingSchemeDomainTests | 39754 | 29 | 0 | 0 | 0 |
| 4 | MembershipLifecycleTests, PricingSchemeMigrationTests | 39755 | 28 | 0 | 0 | 0 |
| 5 | MembershipMigrationTests, VehicleNumberNormalizerTests | 39756 | 49 | 0 | 0 | 0 |

### What the tests establish

- The real SQL ticket locks were paused after acquisition until a second handler requested the same lock. Both payment orderings preserved attribution and one payment. The separate outstanding ordinary sanction scenario uses independent SQL fixture evidence for an existing charge. The normal Create endpoint adds both a new charge and its payment. The real overnight payment tests use the HTTP API and require one validity renewal.
- The loopback simulator observed fresh 16-byte commands and sent correlated ACK frames. A late ACK for a timed-out command left the newer command Published. Its own successful ACK completed the exit. A discarded collection response was recoverable from the live ticket and archive. The same external IDs recovered their original outcomes after restart and capture archival. Mixed settlement raced actual ACK processing and archive completion without duplicate source keys or republishing.
- Mapping protection was tested with the real SQL configuration update and dispatch worker plus a controlled publisher. Some state and error-code tests inject lifecycle states directly. A successful automated test is not evidence of physical movement.
- No physical, deployed sender, production credentials, broker ACL/TLS, live IIS, multi-host failover, production load or Angular acceptance tests were performed. These require the coordinated staging environment. No independent search/details changes or coverage claims.

## Exit page backend V2

16 December 2026 · `codex/npark-exit-backend-v2` · implementation `425cd54` · base `82182e2`. See the [implementation report](EXIT_BACKEND_REPORT.md).

**206 distinct cases passed, 0 failed and 0 skipped after one group rerun.** The first final-build pass had one SQL fixture setup error. Counts use the latest result for each group and exclude overlapping focused and intermediate runs.

### Environment and executed commands

Windows x64, .NET SDK 11.0.101, .NET 8.0.34 test runtime, EF CLI 9.0.10, SQL Server 2025 LocalDB 17.0.4025.3 dedicated instance `NParkExitV2`. The existing SQL fixtures used migrations and disposable databases. No in-memory substitute. Six temporary Mosquitto listeners bound to 127.0.0.1 on ports 39861–39866 with no persistence. No shared broker, deployed sender, live database or physical controller.

Commands ran from the repository root in PowerShell. Redirections for local logs omitted. `$dir` is `$env:TEMP\npark-exit-backend-verify`. Each worker received its own NPARK_TEST_MQTT_PORT environment value. The SQL environment below was scoped to these processes.

```powershell
$dir = Join-Path $env:TEMP 'npark-exit-backend-verify'
$env:NPARK_TEST_SQL = 'Server=(localdb)\NParkExitV2;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=30'
$env:NPARK_EF_CONNECTION = $env:NPARK_TEST_SQL + ';Database=NParkExitV2Rehearsal'
```

| Command | Exit and evidence |
|---|---|
| `git status --short`, `git log -1 --oneline`, `git -c credential.interactive=false fetch origin master` | 0 each. Clean start and matching master |
| `dotnet --info`, `dotnet ef --version`, `dotnet restore NPark.sln` | 0 each. NPark project dependencies available |
| `sqllocaldb create NParkExitV2 17.0 -s` | 0. Dedicated SQL instance |
| `mosquitto_pub -h 127.0.0.1 -p $port -t test/connect -m ping -q 1` | 0 on each dedicated port |
| `dotnet build NPark.Api/NPark.Api.csproj --configuration Release --no-restore` | 0. 8 warnings and 0 errors on the final API build |
| `dotnet build NPark.Tests/NPark.Tests.csproj -c Release --no-restore` | 0. 45 warnings and 0 errors on the final test build |
| `dotnet test NPark.Tests/NPark.Tests.csproj -c Release --no-build --list-tests` | 0. 206 test cases discovered |
| `dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-build --logger "console;verbosity=normal" --filter $filter --logger "trx;LogFileName=release$i.trx" --results-directory "$dir"` | Groups 0, 1, 2, 4 and 5 returned 0. Group 3 returned 1 on SQL database setup. Combined first run 205 passed, 1 failed, 0 skipped |
| `dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-build --logger "console;verbosity=normal" --filter $filter --logger "trx;LogFileName=repeat3.trx" --results-directory "$dir"` | 0. All 27 group 3 cases passed, 0 skipped |
| `git diff --check` and `git diff --cached --check` | 0 on reviewed changes. Working-copy line-ending warnings are from Git autocrlf |

The package resolver reported NU1603 (Serilog.Expressions requested 3.4.2, selected 4.0.0) and NU1902/NU1903 advisories including ImageSharp 3.1.12, MailKit 4.14.1 and MimeKit 4.14.0. Other warnings included nullability, obsolete API, platform and xUnit analyzer diagnostics. No package upgrades in this task.

### Test selection and evidence

In test discovery order assign `NPark.Tests.ParkingWorkflowIntegrationTests` cases by zero-based index modulo six. Assign the other distinct classes sorted by name the same way. For each group concatenate exact `FullyQualifiedName=NPark.Tests.ParkingWorkflowIntegrationTests.<method>` clauses with one `FullyQualifiedName~NPark.Tests.<class>.` per additional class, using VSTest OR. Each `release<i>.filter` was saved with the local logs. Group 3 used the identical filter, port, build and settings on rerun.

| Group | Additional classes | Port | First passed | First failed | Skipped |
|---|---|---:|---:|---:|---:|
| 0 | DatabaseStartupTests, ParkingEventProtocolTests | 39861 | 38 | 0 | 0 |
| 1 | ExitConfigurationTests, ParkingFinanceTests | 39862 | 23 | 0 | 0 |
| 2 | GateProtocolTests, PricingHierarchyDomainTests | 39863 | 46 | 0 | 0 |
| 3 | LegacyMigrationTests, PricingSchemeDomainTests | 39864 | 26 | 1 | 0 |
| 4 | MembershipLifecycleTests, PricingSchemeMigrationTests | 39865 | 26 | 0 | 0 |
| 5 | MembershipMigrationTests, VehicleNumberNormalizerTests | 39866 | 46 | 0 | 0 |

The first final-build failure was `FinancePriorExitAndSanctionMixedBatchRollbackSnapshotAndPricingSwitch`. SQL Server could not obtain an exclusive lock on the LocalDB model database during CREATE DATABASE. The fixture failed before the financial assertions. The earlier 201-case and 203-case runs both passed this test. The repeat passed the finance test and all 26 other cases without changing the build. An XML comparison using release0, release1, release2, repeat3, release4 and release5 found 206 unique test IDs and 206 unique case-sensitive names. The multiset matched discovery exactly, with no missing or extra tests.

Earlier runs are excluded from the final count.

- An exploratory six-way run of 186 existing cases returned 177 passed and 9 failed. Parallel workers initially shared the same port through a process-wide environment variable. Isolated child process environments fixed broker interference. The run also exposed a missing test Supervisor permission, an existing overview compatibility requirement and a changed request fingerprint response. These were corrected.
- `dotnet test NPark.Tests/NPark.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~ExitV2|FullyQualifiedName~ExitConfigurationTests" --logger "console;verbosity=normal" --logger "trx;LogFileName=new.trx" --results-directory "$dir"` returned 1, with 12 passes and 1 concurrent capture failure. Moving the vehicle lock before the receipt range lookup addressed the Lpr.Busy race. Later versions also discover the ticket lock key before serializable ticket reads. The two full intermediate runs returned 0 with 201 and 203 distinct cases respectively.
- `dotnet build NPark.Tests/NPark.Tests.csproj --configuration Release --no-restore --output "$dir/candidate"` and `dotnet vstest "$dir/candidate/NPark.Tests.dll" --TestCaseFilter:"$selection" --Logger:"console;verbosity=normal" --Logger:"trx;LogFileName=$name.trx" --ResultsDirectory:"$dir"` returned 0. The extra selection combined FullyQualifiedName contains filters for ExitV2LprManual, ExitV2LprTimeout, ExitV2ActiveTickets and ExitV2Hub (4/4). The plus selection covered ExitV2Dashboard, ExitV2LprRequiresOne and ExitV2ActiveReads (3/3). These overlap the full suite.
- Intermediate compiler diagnostics, including ambiguous IResult and nullable gate identity, were corrected. Temporary assembly locks from overlapping test builds were avoided with a separate output folder. No test or command retries were added to the product for these environment issues.

### EF migration and SQL checks

The following commands each returned 0 against the isolated design-time settings. The SQL command was executed twice and reapplied after normalizing the final newline. A subsequent metadata read showed one migration history row, primary key and three receipt indexes. No pending EF model changes. The rehearsal schema started at EntryPageIntegrity and no production deployment was attempted.

```powershell
dotnet ef migrations add ExitCaptureReceipts --project NPark.Infrastructure --startup-project NPark.Api --configuration Release --no-build
dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --configuration Release --no-build
dotnet ef migrations script 20261216150105_EntryPageIntegrity 20261216192346_ExitCaptureReceipts --idempotent --output docs/EXIT_CAPTURE_RECEIPTS.sql --project NPark.Infrastructure --startup-project NPark.Api --configuration Release --no-build
dotnet ef database update 20261216150105_EntryPageIntegrity --project NPark.Infrastructure --startup-project NPark.Api --configuration Release --no-build
sqlcmd -S '(localdb)\NParkExitV2' -d NParkExitV2Rehearsal -E -b -I -i docs/EXIT_CAPTURE_RECEIPTS.sql
```

The active V2 interceptor observed separate COUNT and page statements with an entry gate join, parking filter, NOT EXISTS for archive and acknowledged exit, ORDER BY StartDate DESC then Id, OFFSET/FETCH and correlated SUM over positive non-assessed sanctions. The search SQL used TRANSLATE. No application-wide list of acknowledged IDs, per-row pricing calls or per-row queries. Production query plans and scan cost under load remain unmeasured.

### Coverage and limitations

- Authorization and realtime tests exercised stale and replaced sessions, concurrent logout, role/permission scope, JWT rejection, real hub negotiation, a WebSocket query token, attempted client group joining, dashboard delivery, cross-gate filtering, reconnection and revocation. The LPR stream isolation test sends through the real hub context using the production audience resolver. The capture fixture uses a test notifier.
- SQL and HTTP tests covered payment snapshots, mixed settlement through archive, same-ticket sanctions, replay, review items, previous days, repeated terminal operations, scoped paging, assessments, subscriber identity, ambiguous plates, an independently paid overnight renewal, a forced receipt constraint failure and a cross-gate race between LPR, manual and QR paths.
- MQTTnet simulator tests used actual loopback broker traffic. They covered binary commands, ACK gates, replay, restart, no-cashier authorization, successful archive and the existing timeout and recovery regressions. Mapping rejection for Entry, Exit, Manual and LockCardButton was exercised at the SQL dispatch transition. Some failure and status tests inject states in the database. Simulator results do not prove relay movement.
- No deployed camera credentials, real firmware, physical gate, broker ACL/TLS environment, multi-host SignalR backplane, IIS recycling, Angular acceptance, sustained load or production-sized financial reconciliation was tested. Verify sender rotation, failover and all site-specific combinations of delayed ACK, occupancy changes and concurrent settlement in controlled staging. The automated suite does not exhaust every permutation of the acceptance matrix.

## Entry page backend verification

16 December 2026 · branch `fix/entry-page-backend-improvements` · implementation `f17f076` · base `3b671da`.

**Final Release verification passed all 186 cases.** Six TRX files contained 186 distinct test IDs and 186 distinct names. Comparing the multiset of final names with discovery showed no missing or additional cases. Failed 0, skipped 0, unavailable automated cases 0. Focused runs overlap this count.

### Environment and commands

Windows host with .NET SDK 11.0.101 targeting .NET 8, test runtime 8.0.34, EF CLI 9.0.10, SQL Server 2025 LocalDB 17.0.4025.3 instance `NParkEntryBE` and independent loopback Mosquitto brokers. The existing SQL fixtures used `NPARK_TEST_SQL` and disposable databases with actual EF migrations. Test processes used scoped `NPARK_TEST_MQTT_PORT`. Each port passed a local publish probe. Only simulated hardware and isolated databases were used.

| Repository root command | Result |
|---|---|
| `dotnet --info` | Confirmed SDK, Windows x64 host and installed .NET 8 runtime |
| `dotnet restore NPark.sln` | Passed. Existing NuGet advisories and Serilog.Expressions fallback remain |
| `dotnet build NPark.sln --configuration Release --no-restore` | Passed with 51 warnings and 0 errors on the final verification build. Diagnostics include existing MailKit, MimeKit and ImageSharp advisories, nullable, obsolete API and test analyzer warnings |
| `dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-build --list-tests` | 186 discovered, including 74 methods in the partial workflow integration class |
| `dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --logger "console;verbosity=normal" --no-build --filter "$filter" --logger "trx;LogFileName=verified$i.trx" --results-directory "$dir"` | Six disjoint test processes on the Release build, all successful |
| `dotnet ef migrations add EntryPageIntegrity --project NPark.Infrastructure --startup-project NPark.Api --configuration Release` | Created the final migration, designer and snapshot including the payment and unissued request indexes |
| `dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --configuration Release --no-build` | Passed, no pending model changes |
| [Idempotent script generation](DATABASE_MIGRATION.md#verification-and-rollback) and `dotnet ef database update 20261216111533_AddPricingSchemeHierarchy --project NPark.Infrastructure --startup-project NPark.Api --configuration Release --no-build` | Used `NPARK_EF_CONNECTION` on the isolated rehearsal database. Applied prerequisites, exercised the SQL delta, rolled back to the preceding version, ran preflight again and reapplied the delta twice. One new history row and all four new indexes. EF confirmed the database was up to date |
| `sqlcmd` with integrated authentication, stop-on-error and quoted identifiers | [Preflight](ENTRY_PREFLIGHT.sql) returned no findings on the blank rehearsal schema. In a separate rolled-back synthetic transaction it caught a missing owner, two normalized duplicate active tickets and a payment with missing attribution. A punctuation-distinct control was excluded. Zero fixture tickets remained. [Upgrade](ENTRY_PAGE_INTEGRITY.sql) was idempotent |
| API example and link checks | Five JSON response examples parsed. All 46 implementation and test files are linked from the report |

### Full suite selection

Assign the discovered `ParkingWorkflowIntegrationTests` methods to groups by zero-based discovery index modulo six. Add the classes below. Combine exact `FullyQualifiedName=NPark.Tests.ParkingWorkflowIntegrationTests.<method>` and `FullyQualifiedName~NPark.Tests.<class>.` clauses with the VSTest OR operator. The local results directory was `%TEMP%/npark-entry-verify`. Ports are local to this verification.

| Group | Additional classes | Port | Passed | Failed | Skipped |
|---|---|---|---:|---:|---:|
| 0 | DatabaseStartupTests | 39975 | 24 | 0 | 0 |
| 1 | LegacyMigrationTests, MembershipLifecycleTests, GateProtocolTests | 39976 | 49 | 0 | 0 |
| 2 | MembershipMigrationTests, VehicleNumberNormalizerTests | 39977 | 44 | 0 | 0 |
| 3 | PricingSchemeMigrationTests, PricingSchemeDomainTests | 39978 | 25 | 0 | 0 |
| 4 | ParkingFinanceTests, PricingHierarchyDomainTests | 39979 | 20 | 0 | 0 |
| 5 | ParkingEventProtocolTests | 39980 | 24 | 0 | 0 |
| **Total** | **All cases** | | **186** | **0** | **0** |

### Earlier failures and verification limits

An initial compile found the application layer needed its existing unit-of-work transaction overload. A later overlapping build hit Windows testhost file locks. Both were resolved before final verification. The initial complete run had 183 passes, three failures and no skips. Historical membership and pricing fixtures attempted to insert columns introduced after their target schemas. Their inserts now use the historical mapping. FIN021 used the same active vehicle for two successful route tests. The updated case uses two vehicles and asserts a second entry on each route returns 409. The three corrected cases passed in a focused run, followed by the complete rerun above.

The gate races, filtered uniqueness failure, failed paid retry, cross-type and LPR competition, ACK delay, request recovery and concurrent settlement/read cases ran against SQL Server. The small fixture plan for the grouped financial read showed a SQL stream aggregate, seeks on gate and request keys and scans of small tables. Production plan choice, large-volume latency, target data and deployment-account permissions were not tested. The test databases cannot establish that an operational system has no legacy conflicts. Run the [administrative preflight](DATABASE_MIGRATION.md#review-before-upgrade) before any approved rollout.

## NPARK-HPR-001 · 16 December 2026

**Release passed all 180 discovered cases.** There were 180 distinct TRX test IDs, 180 distinct names using ordinal comparison, 180 passes, no failures and no skipped tests. The multiset of discovered names matched the six final TRX files exactly. Focused runs below overlap this total.

The verified base was `85be2532281f9148829280e1d9b92d0bd3e46579`. Windows host, .NET SDK 11.0.101 targeting .NET 8, test runtime 8.0.34, EF CLI 9.0.10 and SQL Server 2025 LocalDB 17.0.4025.3. A fresh instance `NParkHPR001` supplied disposable databases. Test processes used scoped `NPARK_TEST_SQL` and `NPARK_TEST_MQTT_PORT`. Independent loopback Mosquitto ports 39861–39866 each passed a publish probe. No production database, external broker or physical gate was used.

### Commands and results

| Command from repository root | Outcome |
|---|---|
| `dotnet restore NPark.sln` | Succeeded. Existing package advisories and Serilog.Expressions fallback warnings remain |
| `dotnet build NPark.sln --configuration Release --no-restore` | Succeeded, 51 warnings and 0 errors on the initial full build, 21 warnings and 0 errors on the final incremental build. Existing compiler, analyzer and NuGet diagnostics include MailKit, MimeKit and ImageSharp advisories. No package upgrades |
| `dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-build --list-tests` | 180 discovered |
| `dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-build --filter "FullyQualifiedName~Pricing"` | 31/31 passed, group 0 below |
| `dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-build --filter "FullyQualifiedName~MembershipLifecycleTests\|FullyQualifiedName~MembershipFinance\|FullyQualifiedName~ParkingWorkflowIntegrationTests.Membership\|FullyQualifiedName~Acknowledged\|FullyQualifiedName~GateOperation\|FullyQualifiedName~Finance\|FullyQualifiedName~Settlement"` | 34/34 passed during implementation. Full run includes all methods in the partial workflow class, including those without these substrings |
| `dotnet build NPark.Tests/NPark.Tests.csproj -c Release --no-restore -o "$d/check"` and `dotnet test "$d/check/NPark.Tests.dll" --filter "FullyQualifiedName~PricingHierarchy"` | All 13 new cases passed. Earlier focused run including pricing and membership migration tests passed 12/12 |
| `dotnet ef migrations add AddPricingSchemeHierarchy --project NPark.Infrastructure --startup-project NPark.Api --configuration Release` | Created migration, designer and snapshot |
| `dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --configuration Release --no-build` | Exit 0, no model changes |
| [Idempotent script command](DATABASE_MIGRATION.md#preflight-and-deployment) | Exit 0. Regenerated SQL matched the saved script after trimming trailing whitespace |
| `dotnet ef database update 20261214200240_ParkingFinancialSettlementV2 --project NPark.Infrastructure --startup-project NPark.Api --configuration Release --no-build` | Applied prerequisites to a new isolated rehearsal database via `NPARK_EF_CONNECTION` |
| `sqlcmd -S '(localdb)\NParkHPR001' -E -C -b -I -d NParkHPR001_Rehearsal -i docs/PRICING_SCHEME_HIERARCHY.sql` | Two successful executions, one history row, zero parents, trusted NO ACTION FK, expected indexes. Another execution after trimming the final blank line also succeeded |
| `tsc --noEmit --strict --target ES2022 --lib ES2022 --skipLibCheck` on the extracted handover example | TypeScript 5.9.3 passed. All 21 new API JSON blocks parsed |
| `git diff --check` and `git diff --no-index --check` for new files | Clean after trimming the generated SQL terminal blank line |

### Full suite partition

Each process ran `dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-build --filter "$filter" --logger "trx;LogFileName=final$group.trx" --logger "console;verbosity=normal" --results-directory "$d"`. Results were written under the local temporary directory `npark-hpr-001`. The split follows the repository pattern of separating MQTT listeners for independent runs. An earlier complete 180-case run passed in five groups. The final run separated database startup into group 5 after adding the exception-message safeguard. No test was disabled or retried to replace a failure.

| Group | Selection | MQTT port | Passed | Failed | Skipped |
|---|---|---|---:|---:|---:|
| 0 | All fully qualified names containing Pricing | 39861 | 31 | 0 | 0 |
| 1 | Workflow remainder 0 | 39863 | 14 | 0 | 0 |
| 2 | Workflow remainder 1, LegacyMigrationTests, MembershipLifecycleTests and GateProtocolTests | 39864 | 50 | 0 | 0 |
| 3 | Workflow remainder 2, MembershipMigrationTests and VehicleNumberNormalizerTests | 39865 | 46 | 0 | 0 |
| 4 | Workflow remainder 3, ParkingEventProtocolTests and ParkingFinanceTests | 39866 | 28 | 0 | 0 |
| 5 | DatabaseStartupTests | 39862 | 11 | 0 | 0 |
| **Total** | **All Release tests** | | **180** | **0** | **0** |

To reconstruct groups 1–4, remove Pricing matches from `ParkingWorkflowIntegrationTests` in discovery order. Assign the remaining methods by zero-based index modulo four. Combine `FullyQualifiedName=NPark.Tests.ParkingWorkflowIntegrationTests.<method>` and `FullyQualifiedName~NPark.Tests.<class>.` clauses with the VSTest OR operator. The repository organizes pricing, membership, ACK, finance and gate integration cases as partials of this workflow class. A file name filter alone would miss several of them.

### Coverage and limits

- Five domain cases cover each pricing type, rename, trimming, invalid data, immutability, removal, mismatch, monetary and duration invariants, Arabic resource lookup and omitted/null JSON behavior.
- Real HTTP tests exercise admin and cashier permissions, anonymous rejection, listing and counts, filtered pages, standalone rules, rollback after rejected moves, all three view contracts and invalid views. Swagger generation exposed array and tree alternatives. A command interceptor also simulated private failures on tree, category list and current membership reads to test redaction. An EF command interceptor observed one pricing read per populated tree with three nonempty parents, one empty parent and two standalone leaves per type.
- SQL Server rejected cross-type writes, deletion of referenced categories, invalid category type and duplicate names. Concurrent requests covered duplicate inserts, conflicting parent and leaf renames and deletion racing with insert and reassignment. The tests check final database state. They do not force every SQL Server scheduling order or every exception number.
- Seeded migration coverage used actual membership payments, history, ticket row version, plan references, validity, prices and order position. It executed the idempotent delta twice, verified standalone rows, populated a category, rolled back only the disposable schema, and reapplied. Existing pricing migrations still assert their original columns. The legacy membership seeder excludes the new mapping before the column exists.
- Financial tests include acknowledged visitor entry, stale quote rejection, zero subscriber base price, invalid parent IDs, unchanged global exit quotes and order, registration replay, renewal and all three current reports. Existing pending recovery, hardware simulation, settlement and startup regressions ran. Production performance, live hardware, a deployed Angular UI and production rollback were outside this verification.

## Final finance hardening · 15 December 2026

Reviewed `02a628949a515c6fba4b9fa27bb047500f66d94b` on `codex/financial-management-v2` for [PR #12](https://github.com/LoaiSaberC4r/NPark/pull/12). Only this local checkout was changed. Tests used a new isolated LocalDB instance, per-test databases and separate loopback Mosquitto processes on 39142–39146. Each listener passed a publish check. No production SQL, shared MQTT broker or physical controller was used.

| Verification | Result |
|---|---|
| `dotnet restore NPark.sln` | Exit 0 |
| `dotnet build NPark.sln --configuration Release --no-restore` | Exit 0, 28 warnings, 0 errors on final incremental build |
| `dotnet test NPark.sln --configuration Release --no-build --list-tests` | Exit 0, 164 discovered |
| `dotnet test NPark.sln --configuration Release --no-build` | Five disjoint filters using the method and class split in the 14 December section below. Final results match all discovered names and 164 unique TRX IDs. |
| `dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build` | Exit 0, no pending changes |
| Generate the [idempotent migration](DATABASE_MIGRATION.md#parking-finance-v2), compare with the saved SQL after trimming trailing whitespace | Exit 0, match |
| `dotnet ef database update 20261214161522_AddMembershipLifecycleFinancialIntegration --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build` on a fresh rehearsal database | Exit 0 |
| `sqlcmd -b -I -i docs/PARKING_FINANCE_V2.sql` twice on that baseline | Both exited 0. One migration history record, three immutable parking triggers, unique request and source indexes. Seeded migration preservation test also passed. |
| `git diff --check` and separate no-index whitespace checks for both new C# files | Clean |

| Test group | Discovered | Passed | Failed | Skipped | Exit |
|---|---:|---:|---:|---:|---:|
| 0 | 49 | 49 | 0 | 0 | 0 |
| 1 | 34 | 34 | 0 | 0 | 0 |
| 2 | 24 | 24 | 0 | 0 | 0 |
| 3, full rerun | 43 | 43 | 0 | 0 | 0 |
| 4, including all new finance cases | 14 | 14 | 0 | 0 | 0 |
| **Total** | **164** | **164** | **0** | **0** | **0** |

The first pass finished with 163 passes, one failure and zero skips. `ConfirmedEntryAndExitPricingPreserveTheActualCashierAndReportOnlyTheirSettlement` timed out waiting 12 seconds for an MQTT frame during a concurrent high-volume diagnostic. LocalDB reported `RESOURCE_SEMAPHORE` waits across databases. The diagnostic was stopped, then the full 43-case group reran successfully on the same binaries with the original timeout. The final accounting substitutes this group once. No assertion, service timeout or test was disabled.

[Five new SQL and HTTP tests](../NPark.Tests/FinanceHardeningTests.cs) cover verification during exit, archived receipt immutability after settlement, wrong role/cashier/gate/parking system, missing or incorrect amounts, free/unpaid/unknown tickets, incomplete evidence, damaged flags, issued payments without a paid successor, legacy/V2 overlap, authorization and the admin read boundary. The staged count runs were 4/4 and 1/1. The full regression includes SQL rollback, duplicate requests, issuance, archive races, membership, entry and exit hardware simulations, pricing and Cairo boundaries.

The read-only [diagnostic SQL](PARKING_FINANCE_DIAGNOSTICS.sql) ran with `sqlcmd -b -I` separately on three isolated datasets. Each completed run exited 0. The empty upgraded schema produced no findings. The 125,000-payment load returned 115,000 prior-day outstanding classifications and 5,000 pending-entry classifications, with zero inconsistency or manual-review classifications. Pending entries also qualify as outstanding. These counts must not be added together as unique payments. A separate rolled-back fixture deliberately omitted one successor, cleared one settlement flag, changed one amount and time, and removed another cashier and confirmation flag. The six distinct inconsistency classes produced eight findings, including one missing successor, two successor mismatches and one settlement timestamp/mode mismatch. Zero test tickets remained after rollback.

[Performance measurements and limitations](FINANCE_V2_REPORT.md#performance-and-concurrency) use synthetic data. Existing NU1603, NU1902 and NU1903 warnings remain for separate dependency review. No Angular build, live controller, deployment or commit-time network interruption was exercised.

## Parking financial management V2 · 14 December 2026

[Implementation report](FINANCE_V2_REPORT.md) · [Payment and settlement semantics](FINANCIAL_MANAGEMENT_V2.md)

Verified on Windows with SDK 11.0.101, net8.0 test runtime 8.0.34, EF CLI 9.0.10 and SQL Server LocalDB 17.0.4025.3. A newly created dedicated LocalDB instance supplied disposable databases. Mosquitto listeners on loopback ports 39142–39146 passed separate publish checks. No live services were used. The SQL and MQTT variables were scoped to the test commands. Connection values and authentication material are excluded.

| Command or verification | Exit and result |
|---|---|
| `git status --short`, `git rev-parse HEAD`, `git log -5 --oneline` | Each 0. Clean start, then backend-only changes on `codex/financial-management-v2`. HEAD `c9e8222986e65e01c9925220208204a43b319324` throughout. Recent hashes c9e8222, 0d55005, 50ebb5b, 5073c8d, 4576168. |
| `git switch -c codex/financial-management-v2` | 0 |
| `dotnet restore NPark.sln` | 0 |
| `dotnet build NPark.sln --configuration Release --no-restore` | 0 on the final incremental build, 32 warnings and zero errors. |
| `dotnet test NPark.sln --configuration Release --no-build --list-tests` | 0, 159 discovered on final build. |
| `dotnet test NPark.sln --configuration Release --no-build` with the five disjoint filters below | All five exited 0. 159 passed, 0 failed, 0 skipped. The final TRX files contained 159 distinct IDs and their test names matched discovery. |
| `dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build` | 0, no pending changes. |
| [Idempotent EF script generation](DATABASE_MIGRATION.md#parking-finance-v2), second generation and comparison | 0. SQL matched, with the terminal blank line removed from the saved script. |
| `dotnet ef database update 20261214161522_AddMembershipLifecycleFinancialIntegration --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build` on a separate disposable database | 0. The design-time connection was overridden to the isolated instance. |
| `sqlcmd -b -I -i docs/PARKING_FINANCE_V2.sql` twice and `sqlcmd -b -I -i docs/PARKING_FINANCE_DIAGNOSTICS.sql` on that database | 0 on each invocation. Verified history, three immutable parking triggers, unique request and payment-source indexes and the SQL archive default of true. Diagnostics were syntax/execution checked on the disposable schema. |
| `git diff --check` | 0. Added files also checked separately for whitespace. |

The test runner used the solution command above with `--filter "$filter" --logger "trx;LogFileName=final$group.trx" --logger "console;verbosity=normal" --results-directory "$d"`. Each process had a different `NPARK_TEST_MQTT_PORT` and the same isolated `NPARK_TEST_SQL` instance. For the exact VSTest filter, take the listed `ParkingWorkflowIntegrationTests` methods whose names start with Finance into group 4. Assign the other methods in discovery order by zero-based index modulo four. Use `FullyQualifiedName=` for each method and `FullyQualifiedName~ClassName.` for the classes below. Join predicates with `|`.

| Group | Additional classes | Passed | Failed | Skipped | Exit |
|---|---|---:|---:|---:|---:|
| 0 | DatabaseStartupTests, GateProtocolTests | 49 | 0 | 0 | 0 |
| 1 | LegacyMigrationTests, ParkingEventProtocolTests, MembershipLifecycleTests | 34 | 0 | 0 | 0 |
| 2 | PricingSchemeMigrationTests, PricingSchemeDomainTests | 24 | 0 | 0 | 0 |
| 3 | VehicleNumberNormalizerTests, MembershipMigrationTests | 43 | 0 | 0 | 0 |
| 4 | ParkingFinanceTests | 9 | 0 | 0 | 0 |

Early builds caught relational EF calls in the application assembly and an omitted audit import. SQL locking moved to Infrastructure and reads use the existing unit of work. Focused reruns passed 1/1, 3/3 and 3/3 (exit 0). An intermediate full run discovered 156 cases, 154 passed and 2 failed, none skipped. Groups 2 and 4 returned 1. One vehicle fixture tried to replace an already paid visitor with a subscriber. One new fixture added a detached pricing tier as new data. Separate subscriber creation and attaching the existing tier fixed those setups. The final build also includes three financial unit tests.

The nine new cases cover no-charge behavior, duplicate payment protection, Cairo gaps and overlaps, unauthorized mutations, stale quotes and concurrent confirmation, employee scope, pending and archived payments, legacy attribution, mixed rollback, pricing changes, competing supervisors, legacy/V2 races, duplicate request index enforcement, receipt recovery and restart. Existing membership tests now verify office and unified payment views. The upgrade test applies both idempotent deltas twice with representative rows, checks row versions, amount and ID preservation, explicitly unsettled archive state and rejection of historical updates. Startup, ACK recovery, MQTT, vehicle identity, pricing and membership regressions remain in the run.

Existing dependency warnings remain, including NU1603 for Serilog.Expressions and NU1902/NU1903 package advisories documented below. No package updates were made. Hardware and a real network interruption at commit were outside the isolated test environment.

## Membership lifecycle and finance · 14 December 2026

| Verification | Observed result |
|---|---|
| Reviewed baseline | Clean `master` at `50ebb5b102765ea701233225ac75ba1d8ea398a3`. Recent local history includes PRs #10 and #9. The checkout's origin uses NileTronixRepositories/NPark. The reviewed hash matches the supplied baseline. |
| Baseline Release suite | 134 passed, 0 failed, 0 skipped. Baseline incremental build had 14 warnings and no errors. |
| Feature Release build | 0 errors, 71 warnings on a non-incremental solution build. No package updates. |
| Discovery and regression | 150 discovered, 150 distinct TRX test IDs, 150 passed, 0 failed, 0 skipped. All 134 existing cases ran, with the pricing membership fixture adapted to the new confirmation and profile contract. 16 new cases passed. |
| SQL Server | LocalDB 17.0.4025.3, dedicated instance, isolated databases and loopback Mosquitto on 38921–38924. No production connections or physical controller verification. |
| Migration | Idempotent delta from `20261201143440_AddAcknowledgedEntryTicketIssuance` applied twice with representative legacy rows. The saved SQL artifact also ran twice through `sqlcmd -b -I` on a separate disposable baseline. Both passes returned the target migration and zero history, payments and settlements. |
| Model and startup | EF Core 9.0.10 reported no pending changes. Verified the final generated SQL against the supplied artifact ignoring trailing whitespace. Startup tests verified enabled, disabled, missing and overridden settings, seeding order, up-to-date startup, cancellation and connection failure. |

The host used SDK 11.0.101 to build the existing net8.0 solution and runtime 8.0.34 for tests. Set `NPARK_TEST_SQL` only to an isolated SQL Server with disposable database privileges. Set `NPARK_TEST_MQTT_PORT` to an independent loopback listener with a successful test publish. The standard single-listener invocation is suitable for a sequential run.

```powershell
git rev-parse HEAD
git status --short
git log -5 --oneline
dotnet --info
dotnet restore NPark.sln
dotnet build NPark.sln --no-restore --configuration Release
dotnet build NPark.sln --no-restore --configuration Release --no-incremental
dotnet test NPark.sln --configuration Release --no-build --list-tests
dotnet test NPark.sln --configuration Release --no-build
dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build
```

The unfiltered command ran on the baseline. The feature run used the same solution command with four disjoint `--filter` values and TRX logging, one broker per process. Distribute the discovered `ParkingWorkflowIntegrationTests` methods in order by zero-based index modulo four. Include the classes below in the corresponding group. The group counts sum to the discovery count. No group skipped SQL or MQTT cases. The final clean build also passed all 16 new cases in a dedicated rerun with `dotnet test NPark.sln --configuration Release --no-build --filter "FullyQualifiedName~NPark.Tests.Membership|FullyQualifiedName~ParkingWorkflowIntegrationTests.Membership"`.

| Group | Other test classes | Passed |
|---|---|---|
| 0 | DatabaseStartupTests, GateProtocolTests | 49 |
| 1 | LegacyMigrationTests, ParkingEventProtocolTests, MembershipLifecycleTests | 34 |
| 2 | PricingSchemeMigrationTests, PricingSchemeDomainTests | 24 |
| 3 | VehicleNumberNormalizerTests, MembershipMigrationTests | 43 |

### Evidence by behavior

| Cases | What the tests exercised |
|---|---|
| `MembershipLifecycleTests` (8) | Active, expired and boundary renewals, days, hours, calendar years, identity and attachment preservation, paid and free snapshots, Cairo 23-hour and 25-hour reporting days. |
| `MembershipMultipartAuthorizationProfileHistoryAndLostResponseAcrossRestart` | Multipart add and profile-only edit, attachment replacement/removal, changed payload, authenticated identity, anonymous and unauthorized calls, restart after accepted creation and renewal, price change and cross-employee replay. |
| `MembershipLegacyEditExpiredBoundaryEarlyPlanSwitchAndFreeRenewal` | Legacy incompatible plan, expired phone edit, zero-price creation and renewal, exact end in active/inactive lists, early switch from days to annual with full charge. |
| `MembershipValidationStalePriceAndDurationAtomicRollbackAndDatabaseGuards` | Missing UUID, payment confirmation or quote, changed price and changed duration, duplicate identity, forced payment rejection on create and renew, batch line failure, duplicate payment index, direct mutation, deletion and reversal rejection. |
| `MembershipConcurrentRetriesStaleConfirmationsAndSettlementHaveSingleWinners` | Three concurrent creates, duplicate and distinct concurrent renewal requests, profile edit racing renewal, concurrent handover of identical funds and mixed settled/unsettled rejection. |
| `MembershipSettlementChecksScopeTotalSelectionAndImmutableReplay` | Filtered and paged totals, preview, stale IDs, non-supervisor and missing permission, wrong scope, wrong employee, missing and duplicate IDs, total mismatch, full batch, reversed-order replay, different supervisor and snapshot stability after name changes. |
| `MembershipOfficePaymentsNeverRequireAFabricatedGateOrLeakAcrossScopes` | Gate-free JWT, office handover, cross-gate rejection and cross-operation UUID conflict. |
| `MembershipRevenueUsesCairoPaymentDateAndSeparatesLaterSettlement` | 20 ticket + 25 subscriber sanction + 500 creation + 500 renewal = 1,045. Across midnight the payment-day dashboard stayed at 1,025 excluding the previous day's 20. Collected 500 and pending 525 reconciled. The settlement day had no new fee revenue. Checked history, employee, supervisor and revenue endpoints. |
| `MembershipUpgradeTwicePreservesLegacyMembersAndParkingLedger` | Old active and expired records, plan, card, attachment, active and archived ticket prices, UTC confirmations, row versions, sanction, supervisor collection and detail IDs. Verified 12 restrictive FKs and three triggers, empty new tables and consistent model. |
| Existing suite | ACK issuance and retry, entry and exit pricing, eligibility, LPR normalization, simulated hardware and software exits, MQTT correlation, timeout recovery, sanctions and overnight renewal, supervisor settlement, ticket archival, migration and reports. |

Focused runs exposed a settlement replay failure while EF materialized a fixed-size collection. A mutable backing list fixed it. The repeated HTTP response then matched the original and passed in the full run. A later verification rebuild overlapped a still-running testhost and hit MSB3021/MSB3027 file locks. The clean rebuild after the process ended succeeded. No known failing test remains. HTTP replay after a lost response was simulated by retry and restart. An actual network break during SQL commit was not injected.

### Existing build warnings

The solution reports NU1603 because Serilog.Expressions 3.4.2 resolves to 4.0.0. Dependency advisories from restore remain open. No dependencies were upgraded in this task.

| Package | NuGet advisory output |
|---|---|
| MailKit 4.14.1 | NU1902 moderate GHSA-9j88-vvj5-vhgr |
| MimeKit 4.14.0 | NU1902 moderate GHSA-g7hc-96xr-gvvx |
| SixLabors.ImageSharp 3.1.12 | NU1902 moderate GHSA-gwg2-r3hj-4w44, GHSA-wmxv-xphr-5c9g. NU1903 high GHSA-j3p4-wp97-rph4, GHSA-j9gm-c75j-xc9q, GHSA-jjfr-hcj7-qf5w and GHSA-v76p-62qx-wwq2. |

Additional solution warnings were CA1416, CS0168, CS0618, CS0649, CS4014, CS8602, CS8618, CS8619, CS8714, CS8981, SYSLIB0053 and xUnit2031. Review package risk independently before activation.

The solution targets .NET 8 and uses the existing EF Core SQL Server stack. Verification used a local SQL Server Express instance with disposable databases and a dedicated loopback Mosquitto listener. No production database or physical gate was used.

## NPARK-LPR-001 vehicle numbers

Baseline `master` at `5073c8d3efc1d41486d4cfe60473c027f3e80ac1` includes PR #10. Verification used .NET runtime `8.0.34`, EF tooling `9.0.10`, SQL Server Express `16.0.1000.6`, SQL Server LocalDB `17.0.4025.3` and independent loopback MQTT listeners. The existing fixtures provision disposable databases using `NPARK_TEST_SQL` and connect to the test brokers using `NPARK_TEST_MQTT_PORT`.

| Check | Result |
| --- | --- |
| `dotnet restore NPark.sln` | Passed with existing NuGet warnings. |
| `dotnet build NPark.sln --no-restore --configuration Release --disable-build-servers -m:2` | Passed with 17 warnings and 0 errors on the final incremental build. The first build failed in MSBuild's framework and asset resolution. Disabling build servers resolved the toolchain failure. |
| `dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --no-build --filter "FullyQualifiedName~VehicleNumber"` | 37 passed on SQL Server 2022 and loopback MQTT, 0 failed and 0 skipped. This includes 31 unit cases and 6 integration cases. |
| `dotnet test NPark.sln --no-build --configuration Release --logger "console;verbosity=normal"` | The initial full run returned 133 passed and 1 failed. A shared test helper attempted to parse the relay fixture's status-only response as JSON. The display assertion now uses a helper local to the direct-API test. |
| Complete regression rerun against the corrected Release build | 134 passed, 0 failed and 0 skipped across four disjoint filters. The focused group ran 38 cases including the relay regression. The other groups ran 35, 37 and 24 cases on separate loopback MQTT listeners. All 31 unit cases passed again after an assertion-order analyzer fix. |
| `dotnet ef migrations has-pending-model-changes` against the Release build | No pending model changes. |
| Read-only reservation preflight against a temporary SQL Server table | Detected one equivalent plate group containing two simulated legacy reservations. Distinct letter and digit-system fixtures were excluded. |
| `git diff --check` | Passed. |

The remaining build warnings include dependency advisories `NU1902` and `NU1903`, Serilog.Expressions resolution `NU1603`, and existing compiler and analyzer diagnostics. SQL integration exercised parameterized exact and substring predicates against nullable legacy values, all supported whitespace characters, English letter case, Arabic letters, digit systems, literal LIKE metacharacters, control characters and empty terms. The tests also verified membership route agreement, expiry, ambiguity, at-park subscriber conflicts, exit lookup precedence, active and archived search, and report totals.

MQTT and entry regression cases exercised identical API and SignalR display values, raw capture preservation, active and expired subscriber eligibility, punctuation-bearing captures, duplicate windows across both key formats, gate and controller isolation, concurrent reservations, exact-payload replay and ACK-based issuance. Angular review was source-only. No Angular build, physical controller test or production reservation preflight ran within the backend task. See [frontend rollout considerations](FRONTEND_INTEGRATION.md#npark-lpr-001-vehicle-numbers).

| Acceptance criteria | Evidence |
| --- | --- |
| AC-01 through AC-08 | Unit and LPR integration tests verified display spacing, digit grouping, Arabic and English input, whitespace and case matching, and the original raw capture. |
| AC-09 through AC-11 | SQL and API tests verified membership, active-ticket and pending-entry checks, concurrent reservations, and exit ambiguity and eligibility. |
| AC-12 through AC-14 | Active and archived searches matched legacy storage variations. SQL verification confirmed server-side comparison and compatibility with legacy capture and reservation keys. |
| AC-15 through AC-18 | API and MQTT fixtures exercised existing contracts. The corrected regression run passed all financial, gate and ACK workflows. Test writes were limited to disposable databases and loopback brokers. |

## ACK-based ticket issuance

The implementation uses SDK `10.0.401`, runtime `8.0.31` and EF tooling `9.0.10`. Tests use a disposable SQL Server Express database per fixture and an isolated MQTT listener bound to `127.0.0.1`. The final generated idempotent upgrade script was applied twice from pricing migration `20261201132947_SeparatePricingSchemeTypes`. Both `sqlcmd -b -I` runs returned `0` and verified the expected migration and unique indexes. The first script trial with the SQLCMD default `QUOTED_IDENTIFIER OFF` failed creating a filtered index. The deployment procedure records the required session setting.

| Verification command | Exit code | Result |
| --- | ---: | --- |
| `dotnet restore NPark.sln` | 0 | 14 NuGet warnings. |
| `dotnet build NPark.sln --no-restore --configuration Release` | 0 | Final incremental build 28 warnings and 0 errors. Clean isolated build 71 warnings and 0 errors. |
| `dotnet test NPark.sln --no-build --configuration Release --artifacts-path <isolated-output> --logger "console;verbosity=normal"` | 0 | Final working tree. 99 passed, 0 failed and 0 skipped. |
| `dotnet ef migrations has-pending-model-changes` | 0 | No pending model changes. |
| `dotnet ef migrations script 20261201132947_SeparatePricingSchemeTypes 20261201143440_AddAcknowledgedEntryTicketIssuance --idempotent` | 0 | The final script is byte-for-byte identical to the script exercised on SQL Server. |
| `git diff --check` | 0 | No whitespace errors. |

The clean build warnings include advisory and dependency resolution codes `NU1902`, `NU1903` and `NU1603`, plus existing compiler and analyzer warnings in the solution. The first suite attempt used a malformed loopback broker configuration and was stopped after repeated MQTT authorization failures. The subsequent runs used separate loopback listeners with a successful broker readiness publish before test execution.

| Test category | Executed | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| Domain, protocol and startup configuration without SQL Server | 53 | 53 | 0 | 0 |
| SQL Server integration and migrations | 28 | 28 | 0 | 0 |
| SQL Server and MQTT integration fixtures | 18 | 18 | 0 | 0 |
| Total | 99 | 99 | 0 | 0 |

| Lifecycle | Expected and exercised result |
| --- | --- |
| Prepare and publish | The request, payment and attempt are present. The reserved ticket, QR and `TicketAdded` are absent. Wrong-controller and wrong-command ACKs do not issue a ticket. |
| Failed attempts | Dispatch timeout, unknown publication, failed, Busy, Rejected and ACK timeout release reservations. Payment or staged images remain available for authorized retry. |
| Paid retry and Cairo midnight | A new command reuses the same 20 EGP source, reserved ticket identity and original validity date. Tariff and collection-mode changes do not alter the captured amount. Overnight exit still requires the normal assessment. |
| Replay and concurrent completion | The same submission returns one request and operation. A changed body conflicts. Only one completion call commits the ticket. Duplicate and late ACKs leave the issued result unchanged. |
| SQL failure and worker restart | Loss of the initial ACK write is retried. A blocked ticket insert retains acknowledged state and rolls back issue-side changes. Restart completes from stored evidence without a second Open. |
| Subscriber and automatic entry | Cross-gate subscriber concurrency produces one authorization. Retry rechecks expiry, while an acknowledged authorization completes from its snapshot. Automatic card-only and LPR pickup issue after Open ACK. Pre-upgrade `TicketCreated` event recovery also runs. |
| Payment reporting and settlement | A paid unsuccessful entry appears in cashier and uncollected reports. Supervisor settlement survives ticket materialization and remains counted once. |
| Migration compatibility | Fresh database initialization, pricing-baseline upgrade and rollback on an unused entry schema pass. Historical pending tickets are preserved. Rollback after a committed entry request is rejected. |

An additional SQL dashboard smoke check returned `0`. It found the same 20 EGP before settlement, after settlement and after issuance, with active ticket counts of zero, zero and one respectively.

These runs validate SQL persistence, HTTP and simulated MQTT. Physical gate validation and fault injection for an ambiguous SQL commit response remain unverified. A broker, database or worker outage that extends past the ACK deadline can still leave the operating outcome uncertain. Rollout and abandoned-payment handling are described in the [workflow notes](ACK_BASED_TICKET_ISSUANCE.md).

## Pricing system separation, December 1, 2026

Verification used SDK `10.0.401` to build the `net8.0` target, .NET runtime `8.0.31`, and EF Core tooling `9.0.10`. The solution run used `NPARK_TEST_SQL` for disposable local SQL Server databases and `NPARK_TEST_MQTT_PORT` for a dedicated loopback broker. The focused run used a separate build directory with local SQL Server.

| Command | Exit code | Result |
| --- | ---: | --- |
| `dotnet restore NPark.sln` | 0 | Restore succeeded with 14 NuGet warnings. |
| `dotnet build NPark.sln --no-restore --configuration Release` | 0 | Final Release build succeeded with 32 warnings and 0 errors. |
| `dotnet test NPark.sln --no-build --configuration Release --logger "console;verbosity=normal"` | 0 | 94 passed, 0 failed, 0 skipped. Included all 75 existing cases. |
| `dotnet test NPark.Tests/NPark.Tests.csproj --configuration Release --artifacts-path <isolated-output> --filter FullyQualifiedName~PRC --logger "console;verbosity=normal"` | 0 | 19 passed, 0 failed, 0 skipped on the final pricing code. |
| `dotnet ef migrations has-pending-model-changes` with the NPark Infrastructure project, API startup project, Release build and `NParkDBContext` | 0 | No pending model changes. |
| `dotnet ef migrations script 20261126140423_AddGateOperationCompletionMode 20261201132947_SeparatePricingSchemeTypes --idempotent` with the same projects and context | 0 | The final script matched the SQL Server-tested script byte for byte. |
| `sqlcmd -b` with the preflight and the idempotent migration | 0 | The preflight reported the expected category. Both migration runs succeeded. |
| `git diff --check` | 0 | No whitespace errors. |

The full solution run preceded the final administrative sort tie-breaker, stored-precision Entrance validation and additional direct HTTP assertions. The final focused run built and exercised those changes. Release warnings were NuGet resolution and existing package advisories (`NU1603`, `NU1902`, `NU1903`), nullable and unused-variable warnings (`CS8602`, `CS8618`, `CS0168`), obsolete MQTT TLS APIs (`CS0618`), a historical migration name (`CS8981`) and existing assertions flagged by `xUnit2031`.

| Focused test category | Executed | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| Pricing domain | 10 | 10 | 0 | 0 |
| Pricing HTTP and application integration on SQL Server | 6 | 6 | 0 | 0 |
| Pricing migrations and rollback on SQL Server | 3 | 3 | 0 | 0 |
| Focused pricing run | 19 | 19 | 0 | 0 |

The focused HTTP test exercised permissions, category-only selectors, filtered paging, immutable categories, valid legacy creation payloads, and direct submissions of incompatible IDs to membership, ticket and order routes. SQL integration confirmed that a failed replacement retained the previous row, two concurrent writes produced one complete order, an incompatible saved tier blocked a quote, and grace and tier repetition retained their rates. The membership fixture confirmed duration and attachment preservation after rejection. The ticket fixtures confirmed that a tariff change preserved an existing payment, and that subscriber tickets accrued zero base fee in both modes without a base receipt.

Migration tests upgraded a fixture containing Entrance, Subscription and Exit schemes with existing IDs, amounts, order and membership links, membership dates, attachments and a confirmed payment. Other fixtures verified rollback on incompatible references and flags, failure for an unused tariff with only a global configuration reference, and success for an explicitly approved Subscription candidate. The idempotent script was also applied twice with `sqlcmd` on a separate disposable database. The read-only preflight reported the expected Entrance candidate, both script runs exited `0`, and the database contained one migration history entry with the fixture tariff unchanged.

The first focused run returned `17` passes and two failures. The tests needed a session-scoped SQL command to create the approval table and the configuration fixture needed to supply its existing scanner setting. Both corrected cases pass in the final focused run.

The solution run also verified automated visitor entry, subscriber Button Lock, MQTT acknowledgment correlation, controller release, software and hardware-confirmed exit, failed operation recovery, overnight sanctions, independent payments, settlement, idempotency, ticket archival and startup migrations. Hardware workflows used simulated traffic on loopback. Production configuration and historical pricing data require the deployment preflight.

## Software-confirmed exits, November 26, 2026

The review baseline and both remote `master` references resolved to `4f3f89252660655aceb2596f6b96487be7b6c463`. Verification used SDK `8.0.413`, EF Core tools `9.0.10`, disposable databases on local SQL Server Express, and Mosquitto bound to `127.0.0.1:28883`. Tests that exercised unavailable MQTT used loopback port `1`. Hardware confirmation used a protocol simulator on the loopback broker.

### Release build and tests

| Command | Exit code | Output |
|---|---:|---|
| `dotnet restore NPark.sln` | 0 | Restored the solution. Reported 14 existing NuGet version and advisory warnings. |
| `dotnet build NPark.sln --no-restore --configuration Release` | 0 | Build succeeded with 17 warnings and 0 errors on the final build. Warnings were the existing NuGet resolution and advisory warnings and xUnit analyzer findings. |
| `dotnet test NPark.sln --no-build --configuration Release --logger "console;verbosity=detailed" --logger "trx;LogFileName=software-exit-verified.trx" --results-directory <verification-directory>` | 0 | 75 passed, 0 failed, 0 skipped. VSTest reported 8.2645 minutes. |
| `git diff --check` and `git diff --cached --check` | 0 | No whitespace errors. |

The migration test initially needed a required `CreatedOnUtc` value in its pre-migration seed. The first full run also exposed hardware tests inheriting the shipped Software setting. The corrected fixture selects Hardware explicitly for those cases. The final run used the settings for both modes and passed the complete suite.

### Coverage and observations

| Area | Verified behavior |
|---|---|
| REST authorization and replay | HTTP 200 for an eligible paid visitor during broker and ACK subscription unavailability, including when a different operation reserved the controller. Anonymous requests are rejected. A conflicting request ID returns HTTP 409. Concurrent requests archive one ticket and emit one logical exit notification. |
| MQTT QR processing and restart | An eligible subscriber was archived through an incoming QR message. The capture reported `ticketExited: true`, `gateOpened: false`, and `workflowSucceeded: true`. The loopback monitor observed zero outbound B1 frames during software exit and its subsequent restart. The publisher spy recorded zero calls for disabled legacy exits and the subsequent fresh software exit. |
| Eligibility and finance | Unpaid base fees, unpaid sanctions, expired exit validity, pending entry confirmation, and an invalid gate blocked exit. An overnight renewal preserved the payment through an injected archive write failure. The operation and archive rolled back, retry reused the payment, and supervisor settlement found both financial records. |
| Operation audit | Software completion left dispatch, publication, and ACK evidence null. Late ACKs left the software operation unchanged. Entry, Manual, and LockCardButton rejected software completion. |
| Legacy recovery and rollback | An unsent hardware exit failed with `GateExitMqttDisabled`. Published or claimed attempts kept timeout or uncertain outcomes. The acknowledged legacy exit archived using its persisted ACK. After a configuration restart in Hardware mode, the next exit published B1 and archived after the simulated matching ACK. |
| Notifications and entrance | The notification callback read the archive and completed operation from a new SQL connection. Injected SignalR failure left the archive committed and replay emitted no duplicate notifications. Entrance, automatic visitor, and subscriber B2 regressions ran with exit MQTT disabled. |

### Migration and deployment checks

- `dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build` exited `0` with no pending model changes.
- `dotnet ef migrations script 20261125135033_AddLprAndParkingEventIntegration 20261126140423_AddGateOperationCompletionMode --idempotent --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build --output software-exit-migration.sql` exited `0`. The script adds one non-null `int` column with default `0` and records the migration.
- `dotnet ef database update 20261125135033_AddLprAndParkingEventIntegration --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --configuration Release --no-build --connection <disposable-local-connection>` prepared an isolated SQL database. `sqlcmd -S .\SQLEXPRESS -d <disposable-database> -E -C -b -i software-exit-migration.sql` exited `0` on both runs. The database reported one history row for the migration and one non-null `CompletionMode` column. The legacy-row test also verifies existing command IDs, both filtered reservation indexes, and the next command allocation.

### Captured API responses

Software exit returned HTTP 200. Two competing REST requests and a replay returned the same logical operation. The payload below was captured from the SQL Server test host.

```json
{
  "operationId": "676e93e4-01be-4528-834d-f21aff99f648",
  "ticketId": "71a7c2c5-6377-40e8-9c0c-a2241ffd1f41",
  "gateId": "ecf88381-8812-464b-c86b-08df4bc788e1",
  "commandId": "2",
  "controllerId": 54321,
  "operationType": "Exit",
  "status": "Completed",
  "isAcknowledged": false,
  "ticketExited": true,
  "archived": true,
  "acknowledgedAtUtc": null,
  "publishedAtUtc": null,
  "ackStatusCode": null,
  "createdAtUtc": "2026-11-25T10:00:00Z",
  "completedAtUtc": "2026-11-25T10:00:00Z",
  "retryAllowed": false,
  "requiresReconciliation": false,
  "reasonCode": null,
  "topic": "",
  "payload": "",
  "reasonMessage": null,
  "isAutomaticVisitorEntry": false,
  "completionMode": "Software"
}
```

After switching back to Hardware mode, the new exit returned HTTP 202 with these fields. The loopback device received the frame, sent its matching ACK, and the status endpoint then returned HTTP 200 with `status: "Completed"`, `ackStatusCode: 0`, `isAcknowledged: true`, `ticketExited: true`, and `archived: true` for the same operation.

```json
{
  "operationId": "440ef61d-1e0c-4c92-97e1-e15ecf1d92b0",
  "ticketId": "009f0e14-38f8-48ec-aa8c-8a14562238a3",
  "gateId": "3fca7e5b-535e-4ba2-c869-08df4bc788e1",
  "commandId": "2",
  "controllerId": 54321,
  "operationType": "Exit",
  "status": "Pending",
  "isAcknowledged": false,
  "ticketExited": false,
  "archived": false,
  "acknowledgedAtUtc": null,
  "publishedAtUtc": null,
  "ackStatusCode": null,
  "createdAtUtc": "2026-11-25T10:00:00Z",
  "completedAtUtc": null,
  "retryAllowed": false,
  "requiresReconciliation": false,
  "reasonCode": null,
  "topic": "sub/network/54321",
  "payload": "7BD4310000000000000002AEBEC1B17D",
  "reasonMessage": null,
  "isAutomaticVisitorEntry": false,
  "completionMode": "Hardware"
}
```

The verification scope used local SQL Server and simulated controllers. Production IIS configuration, live broker permissions, and operation of the external gate button remain site rollout checks.

## Results

| Check | Result |
|---|---|
| Full solution build | Passed with 27 warnings and zero errors. The baseline also reported dependency and compiler warnings. |
| Automated tests | 19 passed, zero failed, zero skipped with SQL Server and Mosquitto enabled. |
| EF migration model | No pending model changes. |
| Baseline upgrade and SQL rerun | Upgrade applied and a second run succeeded. All three financial identity and gate reservation unique indexes were inspected. |
| Migration with legacy rows | Existing dates, ticket and payment IDs, sanction links, and collection amounts were preserved. Duplicate history stopped the migration and rolled it back. |
| Whitespace check | Passed. |

## Commands

- `dotnet build NPark.sln --no-restore --nologo -clp:ErrorsOnly`
- `dotnet test NPark.sln --no-restore --nologo --logger "console;verbosity=minimal" -clp:ErrorsOnly`
- `dotnet ef migrations has-pending-model-changes --project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext --no-build`
- `sqlcmd -b -S .\SQLEXPRESS -d NParkV2Integration -E -C -i docs/NPARK_FINANCIAL_INTEGRITY_V2.sql`, run twice against the same isolated database
- `git diff --check`

Set `NPARK_TEST_SQL` to the isolated SQL Server connection and `NPARK_TEST_MQTT_PORT` to the dedicated loopback broker listener to enable integration tests. With those variables absent, hardware-independent protocol tests run and the applicable integration tests are skipped.

## Coverage

- Gate packet encoding, packet and topic validation, ACK status and correlation, and publish/ACK ordering.
- Real SQL Server rollback on failure results, exceptions, and ignored nested failures.
- Legacy upgrade with representative data, including original entry timestamp, sanction links, source ID backfill, and duplicate detection that rolls back the migration.
- Same-ticket HTTP and QR requests share an exit operation. The simulator verifies raw MQTT dispatch, timeout with the ticket still active, duplicate and late ACK handling, atomic archive failure and recovery, and attachment and settlement preservation.
- Independent ordinary and overnight charges, stable QR identity, repeated request behavior, and separate supervisor collections for multiple sanctions.
- Issuance, correlated entry and exit, Exit Pricing quote and payment, actual exit-cashier attribution, daily settlement snapshots, and supervisor-specific reports.
- The API contract test invokes the ticket controller and verifies HTTP 202, operation location, and pending response flags.

Physical firmware, full Angular end-to-end behavior, restart and broker-outage drills, uncertain SQL commit fault injection, and the full acceptance matrix require further verification before production activation.

## Overnight penalty follow-up

| Check | Result |
|---|---|
| `dotnet build NPark.sln --nologo -clp:ErrorsOnly` | Passed with 83 warnings and zero errors. |
| `dotnet test NPark.sln --nologo --logger "console;verbosity=normal" -clp:ErrorsOnly` | 34 passed, zero failed, zero skipped with isolated SQL Server and MQTT enabled. |
| EF migration model | No pending model changes. |

The dated exit scenario ran against an isolated SQL Server Express database and a loopback Mosquitto simulator. The first ticket had a November 23 start date and a confirmed base fee of 20. On November 24, HTTP and MQTT QR validation rejected the overdue ticket. A catalog payment of 50 renewed validity through November 24. At Cairo midnight, replaying the same payment returned its original ID and left validity unchanged. A separate November 25 payment reused the same catalog item and brought the ticket total to 120.

The simulator received one correlated open command. A timeout left the ticket active. A late success ACK survived an injected archive failure, and recovery archived the ticket once using the original ACK. Ticket ID, QR, entry date, and attachments survived. After exit, the supervisor settled both independent sanctions for 100. The base payment remained a separate 20, and the financial snapshots retained their individual source IDs.

Additional relational tests exercised an empty sanction catalog, obsolete deployment settings, subscriber issuance and renewal, changed catalog amounts, same-day ordinary payment, concurrent renewal, and rollback at payment insert, coverage insert, ticket update, and duplicate coverage. The EF model and existing migrations were unchanged.

## MQTT dispatch and acknowledgment follow-up

The previous Development and Testing settings inherited `192.168.1.14` from the base configuration. A diagnostic API instance in the Testing environment used `192.168.1.40:1883` and received a QoS 1 grant for `ack/network/#`. Its isolated database contained zero gates and zero operations. Separate MQTT monitors saw heartbeat frames on `sub/network/1` and `sub/network/5` during the passive observation window. The physical controller exit requires a verified safe test setup. IIS deployment overrides could not be read with the available Windows permissions.

The authenticated HTTP integration test reproduces a timeout on Controller 5, reassigns the gate to Controller 1, and confirms that the next exit request returns HTTP 409. The original SQL row keeps its command ID, controller, reservations, and publication timestamp. After supervisor reconciliation, the API authorizes a fresh command, which the recovery worker sends through loopback Mosquitto. The broker outage test uses a separate loopback MQTT broker to exercise subscription rejection, retained ACK rejection, pending recovery after an API restart, and manual dispatch after reconnect.

| Isolated Controller 1 wire evidence | Hex |
|---|---|
| Backend command on `sub/network/1`, 16 bytes, QoS 1, retain disabled | `7B00010000000000000002AEBEC1B17D` |
| Simulator ACK on `ack/network/1`, 13 bytes, status `00` | `7B00010000000000000002007D` |

Both frames carry command ID `2`. An induced SQL ACK write failure left the operation `Published` and the archive empty. The persistent session redelivered the ACK after the failure cleared. SQL then recorded ACK status `00`, the acknowledgment and completion timestamps, one archive row with the original ticket identity and base price, and released reservations. Duplicate ACKs caused no additional archive or outbound command. The existing late-ACK regression also verified recovery from an archive failure without another gate command.

The recorded isolated operation was `5739a08c-9eaf-4104-b9f4-714b1b3cb4d6` for ticket `dcc2aefc-2b32-42a3-88cc-6e76b569b568`. The fixed test clock put dispatch, publication, ACK persistence, and completion at `2026-11-24T10:00:03Z`. The assertions checked the database and HTTP state at each stage.

On November 24, 2026, `dotnet build NPark.sln` succeeded with 40 warnings and zero errors. `dotnet test NPark.sln` passed all 36 tests, with zero failures or skips, using disposable SQL Server Express databases and loopback MQTT brokers.

## Automatic controller release, November 25, 2026

Branch `codex/automatic-controller-release` starts from master at `3116baf8ce49a3bf5b077553ca82c581975cff0c`. Previously, uncertain operations kept the filtered controller and ticket reservations, and a late ACK could resume the operation. The current lifecycle makes those outcomes terminal. It permits a fresh authorized operation and keeps the earlier attempt in the audit history.

The authenticated API test used disposable SQL Server Express databases and an isolated Mosquitto listener on `127.0.0.1:18883`. Ticket `5d9aa415-e9bb-4fd9-ac4f-a7425a0a5420` had a base price of 20, a confirmed sanction of 400, a paid amount of 420, zero outstanding, and current business-day validity in the test clock. Revalidation after timeout returned `Eligible` with the same balance and validity. The test replayed the first HTTP request ID and received its original result. A fresh UUID created command 2 after restart. It reused the ticket and controller without reconciliation. SQL contained one archive row at the end.

| SQL checkpoint | Status | Reserved controller | Reserved ticket |
|---|---|---|---|
| Command 1 before expiry | `Published` | `1` | `5d9aa415-e9bb-4fd9-ac4f-a7425a0a5420` |
| Same operation after expiry | `TimedOut` | `NULL` | `NULL` |
| Command 2 after matching ACK and archival | `Completed` | `NULL` | `NULL` |

The command 1 operation ID was `17fc7487-e5a3-4a6a-a883-eb3dffe81768`. The ticket stayed active through command 1's timeout. The simulator sent both a late success ACK and a late failure ACK for command 1 while command 2 was published. Command 2 kept its reservations until its own ACK arrived.

| Observed frame on the isolated broker | Topic | Payload hex |
|---|---|---|
| First backend open command | `sub/network/1` | `7B00010000000000000001AEBEC1B17D` |
| Fresh backend open command | `sub/network/1` | `7B00010000000000000002AEBEC1B17D` |
| Ignored success ACK from the simulator | `ack/network/1` | `7B00010000000000000001007D` |
| Accepted success ACK from the simulator | `ack/network/1` | `7B00010000000000000002007D` |

The overnight regression used controller `54321` to exercise separate tickets on the same controller. One ticket completed after another ticket timed out. During an injected archive write failure, command 4 stayed `Acknowledged` with controller `NULL` and ticket `b6b533b3-d7e2-436a-89ff-10e850ad0546` still reserved. Another ticket completed on that controller before the constraint was removed. The original ticket then archived once with the same ACK timestamp and no additional MQTT command. The existing sanction, settlement, and QR assertions passed.

The deadline test checked the SQL state immediately before and at equality, including competing ACK and timeout transactions. A controlled publish canceled after its deadline retained the reservations until it settled, then committed `Unknown` and released both reservations despite an injected SignalR exception. The restart and broker outage tests exercised a subscriber without an ACK subscription grant, pending recovery before expiry, dispatch expiry during disconnection, and publication of a fresh command after reconnection. Entry and manual tests covered successive failures, the current gate mapping, and failure ACK codes 01, 02, and 03.

The startup test seeded historical `TimedOut`, `Unknown`, `Failed`, `Completed`, and `Acknowledged` rows with reservations. Before any worker started, SQL showed both reservations cleared on terminal rows and only the controller cleared on the acknowledged row. An active pending row kept both reservations. Historical command IDs, gate mappings, ticket snapshots, publication and ACK timestamps, and error codes survived. A second startup left the row versions unchanged. EF reported no pending model changes.

The configured test broker at `192.168.1.40:1883` accepted the TCP probe and passive MQTT subscriptions. The observation window showed the heartbeat `7BFFA31A2A3A4A7D` on `sub/network/1` and `sub/network/5`. The open and ACK evidence above is from loopback. Physical-controller execution remains unverified pending an authorized and physically safe setup.

### Changed files

| Area | Files |
|---|---|
| Domain and localization | `GateOperation.cs`, `ErrorMessage.resx`, `ErrorMessage.ar.resx` |
| Application | `GateOperationTransitions.cs`, `GateOperationService.cs`, `TicketExitEligibilityService.cs`, `ParkingWorkflowOptions.cs`, `IMqttPublisher.cs`, `OpenGateCommand.cs`, `OpenGateCommandHandler.cs`, `ExitTicketCommand.cs`, `ExitTicketCommandHandler.cs` |
| API | `GateController.cs`, `GateOperationHttp.cs`, `OpenGateRequest.cs`, `appsettings.json` |
| Infrastructure | `Bootstrap.cs`, `GateOperationRecoveryService.cs`, `GateAckSubscriber.cs`, `MqttPublisher.cs` |
| Tests | `DatabaseStartupTests.cs`, `GateProtocolTests.cs`, `GateLifecycleIntegrationTests.cs`, `MqttGateIntegrationTests.cs`, `ParkingWorkflowIntegrationTests.cs` |
| Documentation | `FRONTEND_INTEGRATION.md`, `API_CONTRACT_CHANGES.md`, `MQTT_GATE_PROTOCOL.md`, `TEST_RESULTS.md` |

### Final checks

| Check | Result |
|---|---|
| `dotnet build NPark.sln` | Passed with 42 warnings and zero errors. |
| `dotnet test NPark.sln` with `NPARK_TEST_SQL` and `NPARK_TEST_MQTT_PORT` | 47 passed, zero failed, zero skipped. |
| `dotnet ef migrations has-pending-model-changes` | No changes since the last migration. |
| `git diff --check` | Passed. |

## MQTT v1.1.11 entrance verification

The entrance tests use disposable SQL Server Express databases, an HTTP API test host, and a loopback-only Mosquitto listener. The MQTT simulator publishes Schema 01 and Schema 02 events and returns synthetic command ACKs. The tests exercise subscriber B2 and subsequent B1, consecutive lock failures and timeouts, matched and card-only visitor tickets, duplicate and conflicting events, storage failure, Entrance Pricing, scanner and actor rejection, restart around gate authorization, terminal failures, archive rollback, and retained capture references.

| Check | Evidence |
|---|---|
| Backend restore | `dotnet restore NPark.sln` succeeded. |
| Backend build | `dotnet build NPark.sln --no-restore --nologo -clp:ErrorsOnly` succeeded with 17 warnings and zero errors. |
| Angular install and build | `npm ci` and `npm run build` succeeded. |
| Angular compatibility tests | ChromeHeadless, 2 passed, 0 failed, 0 skipped. |
| Angular full suite | 17 passed, 29 failed, 0 skipped. The reviewed baseline returned 15 passed and the same 29 named failures. Existing failures include missing Angular test providers. |
| EF migrations | `migrations list --no-connect` includes the new migration. `migrations has-pending-model-changes --no-build` reported no model changes. |
| SQL migration script | Generated and inspected the idempotent script. Applied it twice on an isolated database with `sqlcmd -b -I` and inspected all three tables and their indexes. `-I` enables quoted identifiers for the existing filtered indexes. |

| Final backend group | Executed | Passed | Failed | Skipped |
|---|---:|---:|---:|---:|
| Entrance and parking event protocol | 18 | 18 | 0 | 0 |
| Gate dispatch, timeouts, and restart | 6 | 6 | 0 | 0 |
| Pricing, payment, and settlement regression | 7 | 7 | 0 | 0 |
| Startup, legacy migration, and gate protocol | 34 | 34 | 0 | 0 |
| Total | 65 | 65 | 0 | 0 |

The final backend run used `dotnet test NPark.Tests --no-build --artifacts-path <isolated-build> --filter <group> --logger "console;verbosity=normal"` across four disjoint filters covering all cases listed by `dotnet test --list-tests`. Set `NPARK_TEST_SQL` to an isolated SQL Server connection and `NPARK_TEST_MQTT_PORT` to a loopback broker. Each concurrent group that exercised MQTT used a separate listener. Earlier whole-solution runs exposed startup tests that assumed a single pending migration and a timing-dependent settlement fixture. The updated startup tests validate the full pending list, and the settlement fixture controls elapsed parking time independently of host scheduling.

The Angular test runner was invoked as `node ./node_modules/@angular/cli/bin/ng.js test --watch=false --browsers=ChromeHeadless`. The focused run added `--include=src/app/Domain/Gate/gate-operation.models.spec.ts`. The migration commands use `--project NPark.Infrastructure --startup-project NPark.Api --context NParkDBContext`.

Physical relay behavior, IIS rollout, live broker ACLs, and browser-to-physical-gate acceptance remain unverified. Firmware local actuation and offline event loss must be evaluated before rollout. The backend and simulator cases use isolated resources.

## NPARK-MQTT-FIX-01

The new integration test timed out waiting for B2 on the reviewed handler. After the fix, both a direct HTTP request from a different address and a request forwarded through a loopback HTTP relay produced the expected correlated B2 command. The entrance cases also covered the matching-address request, unregistered `lprIp`, non-subscriber notification, expired membership, unsupported controller, exit gate, disabled Lock feature, duplicate detections, and release after failure or timeout.

| Final backend group | Executed | Passed | Failed | Skipped |
|---|---:|---:|---:|---:|
| Entrance and parking event protocol | 19 | 19 | 0 | 0 |
| Gate dispatch, timeouts, and restart | 6 | 6 | 0 | 0 |
| Pricing, payment, and settlement regression | 7 | 7 | 0 | 0 |
| Startup, legacy migration, and gate protocol | 34 | 34 | 0 | 0 |
| Total | 66 | 66 | 0 | 0 |

`dotnet restore NPark.sln` succeeded. `dotnet build NPark.sln --no-restore` succeeded with 28 warnings and zero errors. The supplied `FullyQualifiedName~EntranceMqttIntegrationTests` filter discovered zero tests because the file contributes to the partial `ParkingWorkflowIntegrationTests` class. The final verification ran `dotnet test NPark.Tests --no-build --filter <group>` with four disjoint filters covering all cases listed by `--list-tests`. Use `FullyQualifiedName~SubscriberLockUsesRegisteredLprIpForDirectAndRelayedRequests` for the new regression alone.

The initial full run encountered a SQL Express connectivity failure during test setup. The successful rerun used a dedicated SQL Server LocalDB instance, disposable databases, and loopback MQTT brokers. Physical cameras and controllers were outside this verification.
