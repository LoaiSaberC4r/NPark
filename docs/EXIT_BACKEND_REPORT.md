# NPARK-EXIT-BACKEND-V2 implementation report

## PR 15 correction report

17 December 2026 · NPARK-EXIT-BACKEND-V2-CORRECTION · EXIT-PR15-FINAL-REVIEW · FIND-001 through FIND-005

### A. Executive summary

A new authenticated camera observation can now authorize an eligible exit immediately after a confirmed payment or an unsuccessful operation. An exact external-ID replay stays linked to the original outcome. A Supervisor with GetTickets at an exit gate can read the parking system's active tickets. Card search includes visitors without plates. The corrections affect four production files, tests and documentation.

**Operational risk.** A new eligible capture may cause a second physical movement after timeout or unknown delivery. Stable external capture IDs reduce transport replay risk. Real sender compatibility, QR source policy, deployment and physical acceptance remain open. See M before any rollout.

### B. Repository information

- Existing [PR #15](https://github.com/LoaiSaberC4r/NPark/pull/15) on `codex/npark-exit-backend-v2` targeting `master`. This checkout uses `https://github.com/NileTronixRepositories/NPark` as origin. Its fetched `refs/pull/15/head`, remote branch and initially clean local HEAD all matched the reviewed `c1f541c9512f2b44b9c7cbf56a4398525b6f611b`. The fetched master matched `82182e28cc2d74dc75f81dfae701ea80bd0ac1ff`. No intervening changes.
- Code and tests are in `75a6dd62636409b44fc8d664fdf2caf142ff61bd`. The following documentation commit contains this report and the final test evidence. Both extend the existing branch history. No replacement PR, history rewrite, merge or deployment.
- The supplied Angular reference is `a2d0215c69242a941f7fc331232e9dabb640ac0e`. No Angular edits or unrelated search/details authorization changes.

### C. Correction completion matrix

| Correction ID | Status | Implementation | Tests | Remaining work |
|---|---|---|---|---|
| EXIT-FIX-001 | Implemented | Remove historical LPR prohibitions and time-based suppression. Keep persistent exact replay and reservations. | Camera terminal, restart, payment, race, QR and ACK cases | Sender and lane acceptance |
| EXIT-FIX-002 | Implemented | Separate Supervisor inventory read purpose with exit context and GetTickets. | Role, database revocation, missing claim, grant, cross-parking and write denials | Client role controls |
| EXIT-FIX-003 | Implemented | Match visitor and subscriber cards in SQL, including plate-less records. | SQL count/page interception and search exclusions | Client verification |
| EXIT-FIX-004 | Implemented | Add deterministic SQL ticket and mapping contention tests plus broker and recovery coverage. | [Focused and full runs](TEST_RESULTS.md#pr-15-correction-verification) | Staging and physical checks |
| EXIT-FIX-005 | Implemented | Update contracts, Angular handover, protocol, evidence and correction report. | Check examples, paths and obsolete policy language | Independent review |

### D. LPR retry and deduplication

`ProcessLprCaptureHandler.Handle` previously returned a recent receipt without checking current payment state and then treated the latest unsuccessful exit as a permanent block. `AuthorizeGateOperationHandler.Handle` separately rejected LPR and unkeyed requests when any historical LPR exit existed. All three restrictions were removed.

- The trusted device and external UUID identify a persistent receipt. Gate, parking and normalized plate hash must match. Exact replay updates LastReplayAtUtc, returns DuplicateSuppressed with the original capture and associated operation's current status if present, and emits no new capture event. Conflicting reuse returns Lpr.CaptureConflict. A replay of an earlier refusal cannot authorize after later payment. Original stored outcomes and associations remain intact through restart and raw capture archival.
- A distinct UUID or independently received unkeyed reading uses a new server capture identity. `LprVehicleDetectedCommandHandler.Handle` discovers a candidate key only. In Backend mode the transaction validates the mapping and sole local plate, then uses the existing authorizer. `TicketExitEligibilityService.FindReservationAsync` and `FindCompletedAsync` protect existing work. `CheckPrior` permits a camera to observe a matching same-gate operation. Another gate's operation ID stays private. No hardware is authorized when a required payment, valid date, admission, available controller or other eligibility condition is missing.
- `TicketExitEligibilityService.EvaluateAsync` checks current eligibility before a new exit. Failed, TimedOut and Unknown history is left untouched. A new authorized operation uses the fresh capture ID and a new sequence command ID. Pending, Published and Acknowledged prevent a second command. Success still requires the correct timely ACK and archive completion. Recovery never initiates fresh hardware work for an unsuccessful terminal attempt.
- Frontend mode emits lprVehicleDetected for a fresh accepted observation. Backend mode emits lprExitProcessed. The five-second option remains valid for configuration compatibility and has no blocking effect on exit captures. Without stable external IDs, transport redelivery and new readings can be indistinguishable. No exactly-once claim applies. The separate entrance button-lock window is unchanged.
- A keyed human replay retains its original operation and fingerprint. Authorized legacy unkeyed HTTP and independent MQTT QR flows still honor active reservations. Neither is permanently barred by LPR history. The existing retry endpoint refuses terminal retransmission with GateFreshRequestRequired.

### E. Supervisor authorization

`OperationalGateAccess.ResolveAsync` permits ActiveTicketsRead only for ExitCashier or Supervisor with the current role and GetTickets in the JWT and database. The selected gate must exist and be an exit. Cashier ownership, assignment, occupancy and session checks remain. Supervisors use their gate-bound permission without owning the cashier's grant. The query takes parking scope only from this gate. Admin, entrance scope, anonymous, stale, unbound and revoked contexts are denied. The controller's permission attribute and all payment, sanction, manual, reconciliation and exit purposes are unchanged.

### F. Visitor card search

`GetTicketInsideParkV2QueryHandler.Handle` removed the subscriber condition on the non-null card substring branch. It still searches normalized plates, treats card values as strings and preserves leading zeros. Both readers see SQL-filtered counts and pages, ordered by descending StartDate then ascending ticket ID. The SQL interceptor observed COUNT, CardNumber filtering and FETCH NEXT. Tests cover full and partial visitor and subscriber matches, visitor cards without a plate, matching foreign cards, pending and archived exclusions, and empty pages. No new personal data or client-side filter.

### G. Financial and concurrency review

The serializable capture command keeps vehicle, optional external request and candidate ticket locks in order. It checks the authoritative candidate after acquiring the finance lock. Receipt, outcome, operation and reservations are one commit. Existing commit verification, reservation uniqueness and RowVersion remain. The dispatcher only sees committed work.

The test barrier pauses a real SQL ticket lock after acquisition. When base or overnight payment wins, LPR sees the committed payment. When LPR wins, it records a refusal and a new observation can succeed immediately after payment. A separate fixture supplies a previously outstanding ordinary sanction and independently commits its matching payment evidence. The normal Create endpoint adds a new charge with its payment, so the test does not claim that endpoint settles an existing assessed debt. No pricing or sanction behavior changed.

An isolated MQTT test discards a successful payment response, recovers the original receipt before and after archive, times out the original command and sends its delayed ACK after the fresh command is Published. Only the fresh ACK archives. A second test holds the Supervisor settlement lock while the actual ACK and archive worker contend. Both sanctions and the base retain distinct source IDs and attribution, one mixed receipt replays and the settled balance clears. Mapping tests hold the real configuration writer during dispatch and then hold a controlled publisher during another update. The old mapping fails before claim. The writer waits through publish settlement. Reservations release on failure and timeout.

### H. Changed files

| Repository path | Purpose and main change | Relevant verification |
|---|---|---|
| [ProcessLprCapture.cs](../NPark.Application/Feature/LprSignalRManagement/Command/VehicleDetected/ProcessLprCapture.cs) | Eliminate recent and historical shortcuts after the exact-ID check. | Camera, replay and payment races |
| [GateOperationService.cs](../NPark.Application/Services/GateOperationService.cs) | Use shared reservation and completion checks and preserve keyed human conflicts. | Competing gates, terminal ACKs, QR and HTTP identity |
| [OperationalGateAccess.cs](../NPark.Application/Services/OperationalGateAccess.cs) | Add only ActiveTicketsRead. | Supervisor, stale grant and role tests |
| [GetTicketInsideParkV2Query.cs](../NPark.Application/Feature/TicketsManagement/Query/GetTicketInsideParkV2/GetTicketInsideParkV2Query.cs) | Select the new purpose and include visitor cards in SQL. | Card, plate, visibility, count and page tests |
| [LprExitIntegrationTests.cs](../NPark.Tests/LprExitIntegrationTests.cs) | Replace obsolete assertions and add terminal, replay, channel, sanction and competition tests. | Policy and channels runs |
| [ExitLprConcurrencyTests.cs](../NPark.Tests/ExitLprConcurrencyTests.cs) | Add SQL lock ordering tests, lost response, delayed ACK and mixed hardware settlement. | Races run |
| [ExitPageIntegrationTests.cs](../NPark.Tests/ExitPageIntegrationTests.cs) | Exercise allowed and denied reads, write isolation and visitor search. | Policy run |
| [ExitRealtimeAndDispatchTests.cs](../NPark.Tests/ExitRealtimeAndDispatchTests.cs) | Hold real mapping locks in both orderings with a controlled publisher. | Mapping run |
| [API_CONTRACT_CHANGES.md](API_CONTRACT_CHANGES.md) and [FRONTEND_INTEGRATION.md](FRONTEND_INTEGRATION.md) | Document the changed capture and read semantics and client behavior. | HTTP, realtime and card tests |
| [MQTT_GATE_PROTOCOL.md](MQTT_GATE_PROTOCOL.md), [TEST_RESULTS.md](TEST_RESULTS.md) and [EXIT_BACKEND_REPORT.md](EXIT_BACKEND_REPORT.md) | Record fresh command correlation, evidence, limitations and review findings. | Broker, SQL, build and document checks |

### I. Database impact

No migration or backfill. EF reported no pending model changes. Migration `20261216192346_ExitCaptureReceipts`, the deployment script, indexes, history, legacy receipts, command sequence, source field and migration startup settings are unchanged. Each new observation retains its own outcome. Monitor capture volume and retention, especially for unkeyed devices.

### J. API and frontend contracts

The [capture result table](API_CONTRACT_CHANGES.md#pr-15-capture-identity-and-fresh-attempts) defines DuplicateSuppressed, FrontendAccepted, BackendAccepted, OperationReused, NotEligible and Rejected. No new response fields, statuses or reason codes. The [Angular handover](FRONTEND_INTEGRATION.md#pr-15-correction-handover) covers operation replacement after terminal failure, original-ID recovery, late notifications, read-only Supervisor visibility and visitor card search. Never submit a client exit in response to Backend notifications. Polling and reconnect only refresh reads. Use one new request ID per new intentional action and the same identity for a transport replay.

### K. Test results

**220 passed, 0 failed, 0 skipped on the first corrected-build run.** The 25 focused cases also passed with no reruns. The API and test builds returned 0 with warnings. Case-sensitive names and distinct IDs matched discovery. The nine API JSON examples parsed and the correction inventory covers all 13 files. See [exact commands, counts and limitations](TEST_RESULTS.md#pr-15-correction-verification). No automated result establishes physical controller behavior.

### L. Preserved implementation

The diff leaves Finance V2, eligibility rules, receipt storage, device and human authentication, hub audiences, ACK deadlines, MQTT codec, dispatch, archive, recovery workers, migration and subscriber eligibility unchanged. No new endpoints, timer, payment path, package upgrades or production locks. No independent ticket search or details authorization changes.

### M. Pending decisions and production blockers

| Item | State |
|---|---|
| Fresh unattended attempts | Resolved by the approved change. A new authenticated eligible capture is sufficient. No mandatory operator approval, reconciliation, cooldown or departure event. |
| Independent MQTT QR | Still available with shared reservation checks. LPR-only execution remains undecided. |
| Sender integration | Verify actual credentials and stable external IDs, including rotation and redelivery behavior. Keep authentication mandatory. |
| Hardware | Verify physical movement, safe lane clearance, timeout and late ACK behavior on approved test hardware. |
| Hosting | Check effective IIS settings, TLS, broker identities and ACLs, mapping, non-overlapping workers, scale-out delivery, failover and production-volume SQL performance. |
| Coordinated frontend | Release a client that understands both modes, original operation identity, Supervisor read scope and visitor cards. Angular was not changed or exercised. |

### N. Final recommendation

**Ready for corrected PR review.** Independent review and site acceptance are still required. No merge or deployment approval is implied.

---

## Original implementation record

16 December 2026 · EXIT-ANALYSIS-001 · independent backend review

The following record covers the original Exit V2 work. Its retry and authorization guidance incorporates the PR #15 corrections. Earlier commit and test counts below refer to the initial delivery.

## A. Executive summary

The branch implements the approved backend changes for exit sessions, parking boundaries, authenticated notifications, Finance V2 balance and handover, active tickets, hardware dispatch and camera-originated exits. A new capture receipt links trusted device identity to the existing operation and survives raw capture archival. The change uses the existing .NET 8, MediatR, SQL Server, SignalR and MQTTnet infrastructure.

**Unattended rollout is blocked.** The external sender has not demonstrated credential transport. Direct MQTT QR execution remains enabled. Site policy for that source is unresolved. New authenticated camera observations can trigger fresh eligible attempts under the approved PR #15 correction. The coordinated Angular release, real controllers and production deployment topology remain unverified. A hardware timeout may follow actual movement.

## B. Repository information

- Reviewed, local master and fetched origin/master were all `82182e28cc2d74dc75f81dfae701ea80bd0ac1ff`. The working tree was initially clean. No intervening changes. This checkout's origin is `NileTronixRepositories/NPark`. The brief names `LoaiSaberC4r/NPark`. The reviewed commit matches exactly. No remote was changed.
- Local branch `codex/npark-exit-backend-v2` started directly at that origin/master without tracking master. Implementation and tests committed locally as `425cd54dbcda419058a5866f3cfa97f11cc93000`. The documentation commit on top includes this report and migration script. The original delivery ended before PR #15 was opened. No master merge, deployment or external ticket creation.
- Reviewed repository merge history and the relevant code and tests from #14 entry page, #13 pricing hierarchy, #12 Finance V2, #11 membership lifecycle, #10 ACK issuance, #9 pricing separation, #8 software exit, #7 MQTT entrance, #6 reservation release and #5 dispatch. Review was based on local Git and the merged files. No assumption about unmerged changes.
- Angular reference supplied in the brief was `main` at `5ab6565e123422834e32b1cf326d9e41276002ed`. No Angular changes or browser acceptance testing. Independent ticket search/details work (EXIT-BE-005) remains outside this branch.

## C. Work package completion matrix

Status applies to the backend. Test labels point to the actual suites in E and L. Production gates are listed separately.

| Task ID | Status | Implementation summary | Tests | Remaining work |
|---|---|---|---|---|
| EXIT-BE-001 | Implemented | Check live grant, principal, role, permissions and assignment before operational work. Serialize cashier writes with logout. | Sessions, Finance | Site role and grant migration check |
| EXIT-BE-002 | Implemented | Protect selected-gate connection info, sanitize camera URL and report effective modes. | Sessions, Camera | Verify site URL formats |
| EXIT-BE-003 | Implemented | Scope validation before ambiguity, recheck parking on authorization and replay. | Active, Camera | Validate legacy data in staging |
| EXIT-BE-004 | Implemented | Authenticate both hubs, resolve current grant audiences, isolate dashboard and parking refreshes. | Realtime | Angular and scale-out testing |
| EXIT-BE-006 | Implemented | Include positive unsettled base and individual sanction payments at the receiving exit gate. | Balance, Finance | Reconcile historical site samples |
| EXIT-BE-007 | Implemented | Reuse existing Finance V2 selection, preview, confirmation and receipt recovery with ticket serialization. | Balance, Finance | Client integration |
| EXIT-BE-008 | Implemented | SQL-scoped, read-only count and page with plate/card search and sanction totals. | Active | Production-sized plan and contention check |
| EXIT-BE-009 | Implemented | Hardware and ACK enabled by default. Keep explicit software mode. | Modes, Hardware | Verify installed overrides and firmware |
| EXIT-BE-010 | Implemented | Validate effective Frontend/Backend options and expose them to authorized clients. | Modes, Camera | Coordinated client rollout |
| EXIT-BE-011 | Implemented | Eligible authenticated Backend capture authorizes without a logged-in cashier. | Camera, Hardware | Sender, QR decision and physical acceptance |
| EXIT-BE-012 | Partially implemented | Separate device scheme, revocation, hashed keys, gate/parking/IP binding and fail-closed capture. | Camera | Verify and provision real sender credentials for both directions |
| EXIT-BE-013 | Implemented | Durable external IDs, fresh eligibility checks and reservation protection. | Camera, Hardware | Verify stable sender IDs and lane behavior |
| EXIT-BE-014 | Implemented | Persist operation source and device receipt. Preserve null exit actor on hardware events. | Camera | Monitor receipt growth and retention |
| EXIT-BE-015 | Implemented | Revalidate all four command types under the controller mapping lock. | Dispatch, Hardware | Exercise configuration cutover on staging |
| EXIT-BE-016 | Implemented | Evaluate issued subscriber tickets using ticket snapshots and common financial rules. | Active, Camera, Finance | Site subscriber data check |

## D. Root cause and resolution

| Prior behavior and cause | Resolution and evidence |
|---|---|
| A JWT could outlive gate occupancy. Several handlers trusted role and gate claims alone. | `OperationalGateAccess.ResolveAsync` checks SQL ownership, grant and session, database permission and JWT permission. `ParkingGate.UpdateGateInfo` releases a displaced grant. `AuthorizeGateOperationHandler.Handle` repeats the check inside the write transaction before replay or reservation. `ExitPricingAccess.GateAsync` covers quotes and sanctions. |
| Connection information could be read without a matching gate. Global identity lookups and a missing gate in eligibility could disclose or select foreign tickets. | `GateController.GetConnectionInfo` and the query handler check the selected gate. Text, QR, vehicle and card specifications constrain parking before selecting. `TicketExitEligibilityService.EvaluateAsync` and `AuthorizeGateOperation.InParkingAsync` verify the entry gate's parking system. `GateOperationService.Visible` checks history including archive. |
| Hubs trusted every connection and broadcast payloads. Logout did not revoke membership in a reusable group. | `NotificationAudience.ConnectAsync` controls membership. `ResolveAsync` reconstructs valid recipients from SQL on delivery. Each cashier group belongs to a single grant. The parking-wide event carries no record. |
| The entrance-only balance omitted sanctions. Joining sanctions by transaction ID as though it were a ticket would lose history. | `GateOutstandingBalanceHandler.Handle` reuses `FinancialSources.Query` and separates transaction identity from ticket reference. `ConfirmParkingSettlement` remains the write path. |
| The old list could not provide the requested active-only SQL page and aggregate contract. | `GetTicketInsideParkV2QueryHandler.Handle` counts and pages a shared scoped projection with correlated exclusions and sums. It leaves V1 available. |
| The shipped software switch overrode the typed hardware default. The camera flow relied on a reported IP and a connected client. An incoming GUID alone could not stop repeat hardware attempts. | `LprExitOptions.Valid` rejects incompatible settings. `LprDeviceAuthentication.HandleAuthenticateAsync` establishes a distinct identity. `ProcessLprCaptureHandler.Handle` records a receipt and authorizes through the shared operation handler atomically. |
| A controller could change after authorization and before publish. A hardware exit notification could incorrectly use the ticket creator as its actor. | `GateOperationRecoveryService.DispatchAsync` coordinates with configuration writes. `MappingValidAsync` runs before claim. `GateOperation.RejectDispatch` releases reservations. `TicketArchiveService.CompleteAsync` reports only the actual operation actor. |
| Subscriber quotation depended on current membership data after admission. | `CalculateSalaryForSubscriberCommandHandler.Handle` resolves the issued subscriber ticket and applies shared exit eligibility. No renewal or new membership check is performed on exit. |

## E. Changed files

Tests use the existing shared workflow fixture. **Sessions**, **Active** and **Balance** refer to `ExitPageIntegrationTests.cs`. **Modes** includes its configuration theory and `SoftwareExitIntegrationTests.cs`. **Realtime** and **Dispatch** refer to `ExitRealtimeAndDispatchTests.cs`. **Camera** refers to `LprExitIntegrationTests.cs`. **Finance** includes Finance, overnight, pricing, settlement and entry regressions. **Hardware** includes the existing gate lifecycle, protocol, MQTT, software and entrance suites. Paths below are relative to the repository root.

| File paths | Purpose and changes | Verification |
|---|---|---|
| [`NPark.Tests/ExitPageIntegrationTests.cs`](../NPark.Tests/ExitPageIntegrationTests.cs) | Exercise grant loss, role, SQL, pagination, terminal states, assessed vs paid amounts, mixed handover and pricing modes. | Sessions, Active, Balance, Modes |
| [`NPark.Tests/ExitRealtimeAndDispatchTests.cs`](../NPark.Tests/ExitRealtimeAndDispatchTests.cs) | Exercise JWT negotiation, WebSocket delivery, logout, reconnect, dashboard separation and four mapping failures. | Realtime, Dispatch |
| [`NPark.Tests/LprExitIntegrationTests.cs`](../NPark.Tests/LprExitIntegrationTests.cs) | Exercise spoofing, denied persistence, exact eligibility, authenticated concurrent observations, recovery and simulated ACK. | Camera |
| [`NPark.Tests/ParkingWorkflowIntegrationTests.cs`](../NPark.Tests/ParkingWorkflowIntegrationTests.cs) | Extend fixture for device and gate grants, SignalR and SQL capture. | All suites |
| [`NPark.Tests/EntranceMqttIntegrationTests.cs`](../NPark.Tests/EntranceMqttIntegrationTests.cs)<br>[`NPark.Tests/EntryPageIntegrationTests.cs`](../NPark.Tests/EntryPageIntegrationTests.cs)<br>[`NPark.Tests/PricingWorkflowIntegrationTests.cs`](../NPark.Tests/PricingWorkflowIntegrationTests.cs)<br>[`NPark.Tests/SoftwareExitIntegrationTests.cs`](../NPark.Tests/SoftwareExitIntegrationTests.cs) | Update regressions for device or gate identity, current permissions and explicit software settings. | Finance, Hardware, Modes |
| [`docs/API_CONTRACT_CHANGES.md`](../docs/API_CONTRACT_CHANGES.md)<br>[`docs/FRONTEND_INTEGRATION.md`](../docs/FRONTEND_INTEGRATION.md)<br>[`docs/MQTT_GATE_PROTOCOL.md`](../docs/MQTT_GATE_PROTOCOL.md)<br>[`docs/EXIT_CAPTURE_RECEIPTS.sql`](../docs/EXIT_CAPTURE_RECEIPTS.sql)<br>[`docs/TEST_RESULTS.md`](../docs/TEST_RESULTS.md)<br>[`docs/EXIT_BACKEND_REPORT.md`](../docs/EXIT_BACKEND_REPORT.md) | Supply contracts, Angular checklist, dispatch and release notes, migration SQL and execution evidence. | Documentation and SQL rehearsal |
| [`NPark.Api/Controllers/GateController.cs`](../NPark.Api/Controllers/GateController.cs) | Authorize connection data, command history and recovery with gate scope and supervisor checks. | Sessions, Dispatch |
| [`NPark.Api/Controllers/TicketController.cs`](../NPark.Api/Controllers/TicketController.cs) | Expose authenticated read-only active V2 and prevent response caching. | Active, Sessions |
| [`NPark.Api/Controllers/FinanceController.cs`](../NPark.Api/Controllers/FinanceController.cs) | Prevent caching of the gate balance. | Balance |
| [`NPark.Api/Controllers/LprSignalRController.cs`](../NPark.Api/Controllers/LprSignalRController.cs) | Require LprDevice and return 202 for an in-progress capture operation. | Camera |
| [`NPark.Api/Hubs/LprHub.cs`](../NPark.Api/Hubs/LprHub.cs)<br>[`NPark.Api/Program.cs`](../NPark.Api/Program.cs)<br>[`NPark.Api/RealTime/NotificationsHub.cs`](../NPark.Api/RealTime/NotificationsHub.cs)<br>[`NPark.Api/RealTime/RealtimeNotifier.cs`](../NPark.Api/RealTime/RealtimeNotifier.cs)<br>[`NPark.Api/Services/LprSignalRNotifier.cs`](../NPark.Api/Services/LprSignalRNotifier.cs)<br>[`NPark.Api/Services/MqttCaptureSignalRNotifier.cs`](../NPark.Api/Services/MqttCaptureSignalRNotifier.cs)<br>[`NPark.Application/Abstraction/IRealtimeNotificationClient.cs`](../NPark.Application/Abstraction/IRealtimeNotificationClient.cs)<br>[`NPark.Application/Abstraction/IRealtimeNotifier.cs`](../NPark.Application/Abstraction/IRealtimeNotifier.cs)<br>[`NPark.Api/RealTime/NotificationAudience.cs`](../NPark.Api/RealTime/NotificationAudience.cs)<br>[`NPark.Application/Services/FinancialNotificationBehavior.cs`](../NPark.Application/Services/FinancialNotificationBehavior.cs) | Register authenticated hubs and server grant groups, target notifications and refresh reads after successful changes. | Realtime, Camera, Balance |
| [`NPark.Api/appsettings.json`](../NPark.Api/appsettings.json)<br>[`NPark.Application/Bootstrap/Bootstrap.cs`](../NPark.Application/Bootstrap/Bootstrap.cs)<br>[`NPark.Infrastructure/Bootstrap/Bootstrap.cs`](../NPark.Infrastructure/Bootstrap/Bootstrap.cs)<br>[`NPark.Application/Options/LprExitOptions.cs`](../NPark.Application/Options/LprExitOptions.cs) | Register guards, notification behavior, JWT hub transport, LPR identity and validated default modes. | Modes, Sessions, Realtime, Camera |
| [`NPark.Application/Feature/ParkingSystemConfigurationManagement/Query/GetOperationalConfiguration/GetOperationalConfigurationQuery.cs`](../NPark.Application/Feature/ParkingSystemConfigurationManagement/Query/GetOperationalConfiguration/GetOperationalConfigurationQuery.cs)<br>[`NPark.Application/Feature/TicketsManagement/Query/GetTicketForExitGate/GetTicketForExitGateQueryHandler.cs`](../NPark.Application/Feature/TicketsManagement/Query/GetTicketForExitGate/GetTicketForExitGateQueryHandler.cs)<br>[`NPark.Domain/Entities/ParkingGate.cs`](../NPark.Domain/Entities/ParkingGate.cs)<br>[`NPark.Application/Services/OperationalGateAccess.cs`](../NPark.Application/Services/OperationalGateAccess.cs) | Centralize live grant validation, invalidate displaced ownership and secure operational reads. | Sessions, Finance |
| [`NPark.Application/Feature/Finance/FinanceAccess.cs`](../NPark.Application/Feature/Finance/FinanceAccess.cs)<br>[`NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/ColletByCachierCommandHandler.cs`](../NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/ColletByCachierCommandHandler.cs)<br>[`NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/VerifyBasePayment.cs`](../NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/VerifyBasePayment.cs) | Check current authorization for quote, payment, settlement and verification. | Sessions, Finance |
| [`NPark.Application/Feature/Finance/GateOutstandingBalance.cs`](../NPark.Application/Feature/Finance/GateOutstandingBalance.cs)<br>[`NPark.Application/Feature/Finance/ParkingSettlements.cs`](../NPark.Application/Feature/Finance/ParkingSettlements.cs) | Join sanction snapshots by transaction ID, project subtotals and lock selected base tickets before settlement. | Balance, Finance |
| [`NPark.Application/Feature/GateManagement/Query/GetGateConnectionInfo/GetGateConnectionInfoQueryHandler.cs`](../NPark.Application/Feature/GateManagement/Query/GetGateConnectionInfo/GetGateConnectionInfoQueryHandler.cs)<br>[`NPark.Application/Feature/GateManagement/Query/GetGateConnectionInfo/GetGateConnectionInfoQueryResponse.cs`](../NPark.Application/Feature/GateManagement/Query/GetGateConnectionInfo/GetGateConnectionInfoQueryResponse.cs)<br>[`NPark.Application/Feature/GateManagement/Query/GetGateConnectionInfo/ParkingGateConnectionInfoReaderSpec.cs`](../NPark.Application/Feature/GateManagement/Query/GetGateConnectionInfo/ParkingGateConnectionInfoReaderSpec.cs) | Constrain the gate projection, sanitize the URL and expose gate type and effective settings. | Sessions, Camera |
| [`NPark.Infrastructure/Services/Token/LprDeviceAuthentication.cs`](../NPark.Infrastructure/Services/Token/LprDeviceAuthentication.cs) | Validate the configured device identity, key digest and binding claims. | Camera |
| [`NPark.Application/Feature/LprSignalRManagement/Command/VehicleDetected/LprVehicleDetectedCommand.cs`](../NPark.Application/Feature/LprSignalRManagement/Command/VehicleDetected/LprVehicleDetectedCommand.cs)<br>[`NPark.Application/Feature/LprSignalRManagement/Command/VehicleDetected/LprVehicleDetectedCommandHandler.cs`](../NPark.Application/Feature/LprSignalRManagement/Command/VehicleDetected/LprVehicleDetectedCommandHandler.cs)<br>[`NPark.Application/Feature/LprSignalRManagement/Command/VehicleDetected/LprVehicleDetectedCommandResponse.cs`](../NPark.Application/Feature/LprSignalRManagement/Command/VehicleDetected/LprVehicleDetectedCommandResponse.cs)<br>[`NPark.Application/Feature/LprSignalRManagement/Command/VehicleDetected/LprVehicleDetectedCommandValidator.cs`](../NPark.Application/Feature/LprSignalRManagement/Command/VehicleDetected/LprVehicleDetectedCommandValidator.cs)<br>[`NPark.Application/Feature/LprSignalRManagement/Command/VehicleDetected/ProcessLprCapture.cs`](../NPark.Application/Feature/LprSignalRManagement/Command/VehicleDetected/ProcessLprCapture.cs) | Validate input and device scope, persist and deduplicate captures, authorize eligible hardware exits and notify after commit. | Camera, Dispatch |
| [`NPark.Application/Feature/MqttNetworkManagement/MqttCaptureDetectedResponse.cs`](../NPark.Application/Feature/MqttNetworkManagement/MqttCaptureDetectedResponse.cs)<br>[`NPark.Application/Feature/MqttNetworkManagement/ProcessMqttExitPacket/ProcessMqttExitPacketCommand.cs`](../NPark.Application/Feature/MqttNetworkManagement/ProcessMqttExitPacket/ProcessMqttExitPacketCommand.cs)<br>[`NPark.Application/Feature/MqttNetworkManagement/ProcessMqttExitPacket/ProcessMqttExitPacketCommandHandler.cs`](../NPark.Application/Feature/MqttNetworkManagement/ProcessMqttExitPacket/ProcessMqttExitPacketCommandHandler.cs)<br>[`NPark.Infrastructure/Services/Mqtt/MqttNetworkSubscriberService.cs`](../NPark.Infrastructure/Services/Mqtt/MqttNetworkSubscriberService.cs) | Check topic and controller mapping, pass internal gate context and route the QR result to its gate. | Camera, Hardware |
| [`NPark.Application/Feature/TicketsManagement/Query/GetTicketInsideParkV2/GetTicketInsideParkV2Query.cs`](../NPark.Application/Feature/TicketsManagement/Query/GetTicketInsideParkV2/GetTicketInsideParkV2Query.cs) | Implement paged SQL inventory and aggregate projection. | Active |
| [`NPark.Application/Feature/TicketsManagement/Command/CalculateSalaryForSubscriber/CalculateSalaryForSubscriberCommandHandler.cs`](../NPark.Application/Feature/TicketsManagement/Command/CalculateSalaryForSubscriber/CalculateSalaryForSubscriberCommandHandler.cs)<br>[`NPark.Application/Services/TicketExitEligibilityService.cs`](../NPark.Application/Services/TicketExitEligibilityService.cs) | Use issued subscriber identity and common parking, payment and validity checks. | Active, Camera, Finance |
| [`NPark.Application/Feature/TicketsManagement/Command/ScanQrCode/ScanQrCodeCommandHandler.cs`](../NPark.Application/Feature/TicketsManagement/Command/ScanQrCode/ScanQrCodeCommandHandler.cs)<br>[`NPark.Application/Feature/TicketsManagement/Command/ValidateExitByText/TicketByCardNumberSpecification.cs`](../NPark.Application/Feature/TicketsManagement/Command/ValidateExitByText/TicketByCardNumberSpecification.cs)<br>[`NPark.Application/Feature/TicketsManagement/Command/ValidateExitByText/TicketByVehicleNumberSpecification.cs`](../NPark.Application/Feature/TicketsManagement/Command/ValidateExitByText/TicketByVehicleNumberSpecification.cs)<br>[`NPark.Application/Feature/TicketsManagement/Command/ValidateExitByText/ValidateExitByTextCommand.cs`](../NPark.Application/Feature/TicketsManagement/Command/ValidateExitByText/ValidateExitByTextCommand.cs)<br>[`NPark.Application/Feature/TicketsManagement/Command/ValidateExitByText/ValidateExitByTextCommandHandler.cs`](../NPark.Application/Feature/TicketsManagement/Command/ValidateExitByText/ValidateExitByTextCommandHandler.cs)<br>[`NPark.Application/Feature/TicketsManagement/Query/ValidateExitByVehicleNumber/ValidateExitByVehicleNumberQueryHandler.cs`](../NPark.Application/Feature/TicketsManagement/Query/ValidateExitByVehicleNumber/ValidateExitByVehicleNumberQueryHandler.cs) | Scope live and historical matching to the authorized parking system before ambiguity detection. | Sessions, Active, Camera |
| [`NPark.Application/Services/GateOperationService.cs`](../NPark.Application/Services/GateOperationService.cs)<br>[`NPark.Infrastructure/Services/Mqtt/ParkingEventProcessingService.cs`](../NPark.Infrastructure/Services/Mqtt/ParkingEventProcessingService.cs) | Separate actors, authorize replay, require gate-scoped history and preserve source identity. | Sessions, Camera, Hardware |
| [`NPark.Application/Feature/ParkingSystemConfigurationManagement/Command/Update/UpdateParkingConfigurationCommand.cs`](../NPark.Application/Feature/ParkingSystemConfigurationManagement/Command/Update/UpdateParkingConfigurationCommand.cs)<br>[`NPark.Application/Feature/ParkingSystemConfigurationManagement/Command/Update/UpdateParkingConfigurationCommandHandler.cs`](../NPark.Application/Feature/ParkingSystemConfigurationManagement/Command/Update/UpdateParkingConfigurationCommandHandler.cs)<br>[`NPark.Application/Services/GateOperationTransitions.cs`](../NPark.Application/Services/GateOperationTransitions.cs)<br>[`NPark.Application/Services/IEntryLock.cs`](../NPark.Application/Services/IEntryLock.cs)<br>[`NPark.Domain/Entities/GateOperation.cs`](../NPark.Domain/Entities/GateOperation.cs)<br>[`NPark.Domain/Resource/ErrorMessage.ar.resx`](../NPark.Domain/Resource/ErrorMessage.ar.resx)<br>[`NPark.Domain/Resource/ErrorMessage.resx`](../NPark.Domain/Resource/ErrorMessage.resx)<br>[`NPark.Infrastructure/Services/EntryLock.cs`](../NPark.Infrastructure/Services/EntryLock.cs)<br>[`NPark.Infrastructure/Services/Mqtt/GateOperationRecoveryService.cs`](../NPark.Infrastructure/Services/Mqtt/GateOperationRecoveryService.cs) | Synchronize mapping edits and dispatch, validate the reservation, fail before send and localize the reason. Persist operation origin. | Dispatch, Hardware |
| [`NPark.Application/Services/TicketArchiveService.cs`](../NPark.Application/Services/TicketArchiveService.cs)<br>[`NPark.Application/Shared/Dto/TicketExitedNotification.cs`](../NPark.Application/Shared/Dto/TicketExitedNotification.cs) | Report the actual nullable exit actor with source. | Camera, Finance |
| [`NPark.Infrastructure/Configuration/ParkingWorkflowConfiguration.cs`](../NPark.Infrastructure/Configuration/ParkingWorkflowConfiguration.cs)<br>[`NPark.Infrastructure/Migrations/NParkDBContextModelSnapshot.cs`](../NPark.Infrastructure/Migrations/NParkDBContextModelSnapshot.cs)<br>[`NPark.Domain/Entities/LprCaptureReceipt.cs`](../NPark.Domain/Entities/LprCaptureReceipt.cs)<br>[`NPark.Infrastructure/Configuration/LprCaptureReceiptConfiguration.cs`](../NPark.Infrastructure/Configuration/LprCaptureReceiptConfiguration.cs)<br>[`NPark.Infrastructure/Migrations/20261216192346_ExitCaptureReceipts.Designer.cs`](../NPark.Infrastructure/Migrations/20261216192346_ExitCaptureReceipts.Designer.cs)<br>[`NPark.Infrastructure/Migrations/20261216192346_ExitCaptureReceipts.cs`](../NPark.Infrastructure/Migrations/20261216192346_ExitCaptureReceipts.cs) | Map receipts, nullable origin, indexes and foreign key. Generate the additive migration and model metadata. | Camera, migration rehearsal |

## F. API contract changes

Use the [endpoint matrix and JSON examples](API_CONTRACT_CHANGES.md#operational-authorization) as part of this report. The [balance](API_CONTRACT_CHANGES.md#outstanding-balance-for-both-gate-types), [active page](API_CONTRACT_CHANGES.md#active-tickets-v2) and [capture and operation examples](API_CONTRACT_CHANGES.md#device-capture-and-operation-identity) include types, optional fields and identity rules.

- GET `/api/Gate/{gateId}/connection-info` adds gateType, lprAutomationMode and enableExitGateMqtt. GET `/api/Finance/gate-outstanding-balance` adds category totals and a transaction category. GET `/api/Ticket/TicketsInsideParkV2?searchText=ABC&pageNumber=1&pageSize=25` returns a paginated logical inventory. Existing entry and V1 routes remain.
- POST `/api/lpr-signalr/vehicle-detected` now requires a separate device credential, accepts optional externalCaptureId and returns a capture disposition. POST `/api/Ticket/ExitTicket` retains ticketId and optional requestId. Operations add source and captureId. GET `/api/Gate/operations/{operationId}` is the recovery read.
- A 202 means Pending, Published or Acknowledged. A 200 may represent a business denial or terminal hardware failure. Require a matching Completed and archived exit. A 401 can be an empty challenge, 403 denies scope, 404 can hide a foreign resource, 409 identifies conflict or contention and 422 identifies invalid inputs. The [Finance V2 handover](FINANCE_V2_HANDOVER.md) covers original payment verification, settlement payloads and exact request replay.

## G. SignalR integration

Both `/hubs/notifications` and `/hubs/lpr` require JWT authentication. Supply the live gate token via accessTokenFactory. Query-string access_token is recognized only on hub paths when an Authorization header is absent. Close on authentication expiry. No client joins or global broadcasts. Delivery resolves the current database grant. In-flight data already sent before revocation cannot be withdrawn.

The [event table and connection example](FRONTEND_INTEGRATION.md#authentication-and-events) define all arguments and scopes. GateOperationStatusChanged, LPR and MQTT detail stay with the originating gate. TicketAdded and TicketExited have an additional authorized dashboard audience, with automatic entries excluded from that dashboard event. GateBalanceChanged has no arguments and targets the gate. ActiveTicketsChanged has no arguments and targets exit groups in the parking system. Financial invalidations follow successful transaction processing. Notifications are best effort. They cannot prove payment or authorize movement.

## H. Database and migration report

[Migration 20261216192346_ExitCaptureReceipts](../NPark.Infrastructure/Migrations/20261216192346_ExitCaptureReceipts.cs) follows `20261216150105_EntryPageIntegrity`. The [idempotent SQL](EXIT_CAPTURE_RECEIPTS.sql) covers that single step. No financial, occupancy, ticket, command sequence, RowVersion, settlement or reservation key changes. Existing GateOperations gain nullable `Source nvarchar(24)`. Historical nulls remain unattributed.

| LprCaptureReceipts columns | Storage and purpose |
|---|---|
| CaptureId, DeviceId, ExternalId | GUID primary key matching capture identity, case-sensitive nvarchar(64) authenticated sender, optional external GUID |
| GateId, ParkingId, ControllerId | Gate GUID and integer parking and nullable controller snapshots |
| PlateHash, ReceivedAtUtc, Mode | SHA-256 of the normalized UTF-16LE plate, 64 hex characters, UTC datetime2 receipt time and nvarchar(16) automation mode |
| Disposition, ReasonCode | nvarchar(32) outcome and nullable nvarchar(100) reason |
| TicketId, OperationId, DuplicateOf, LastReplayAtUtc | Nullable GUID references and most recent external replay UTC datetime2. OperationId references GateOperations with delete restricted. Ticket and raw capture identities survive movement to archive. |

A filtered unique index covers (DeviceId, ExternalId) for non-null IDs. An index on (DeviceId, GateId, PlateHash, ReceivedAtUtc) supports recent readings. The foreign key has an OperationId index. No uniqueness on plate. Existing raw capture retention and archives remain intact. Receipts are separate durable evidence. A stable-ID replay updates the last replay timestamp rather than adding a new receipt. The hash is linkable and should be protected like plate data. Model parity and a double SQL application were checked on separate LocalDB test data. Measure long-term growth before adopting any purge policy that could break replay protection.

## I. Security review

1. A cashier grant requires current role and permission in both JWT and SQL, correct gate type, assignment, owner, OccupancyId and SessionId matching OccupancySessionId. Transactional writes take the existing cashier then gate locks. A replacement grant invalidates the old one. Supervisor handover uses CollectTickets without cashier occupancy. A background ACK or archive completion needs no new login.
2. Gate routes compare the request to the selected gate. Validation constrains the ticket's entry parking configuration before detecting ambiguity. Exit authorization independently checks live or archived ownership. A reservation at another gate cannot expose its operation ID through validation. Camera URL user information, query and fragment are removed. Review any site that embeds secrets in URL paths.
3. Hub names come from the server. SQL resolves current gate, role, permission and grant on delivery. Dashboard access requires Admin and ViewMembershipFinance. Operational subscribers need GetTickets. Reconnect and client cleanup remain necessary.
4. A user token or IP alone cannot impersonate LprDevice. Keys are checked with a fixed-time digest comparison. Disabled, duplicate, missing and misbound identities fail closed. The gate, parking configuration, unique reported IP, controller mapping and exact plate are validated before automatic operation creation. MQTT QR retains its own internal path and depends on broker security. Public DTOs cannot select a hardware actor.
5. No device key, JWT or raw plate is needed in the new structured operation logs. Redact access_token in proxy, IIS, application diagnostics and tracing. Use TLS from the first request. Device keys are bearer credentials. A compromised sender can submit other readings for its assigned gate. Revoke immediately and audit receipts.

**Additional findings.** High priority outside this scope, the existing [membership report authorization finding](API_CONTRACT_CHANGES.md#route-matrix) warrants separate access review. The prior contract notes missing authorization on three membership reports. Restrict exposure and add role tests separately. It does not block review of the exit code. Existing dependency advisories and the package fallback in [verification](TEST_RESULTS.md) need separate dependency triage before production. Independent search and details permissions received no changes or sign-off.

## J. Financial integrity review

Base keys use (Base, ticket ID) across pending, issued and archived states. A sanction uses (Sanction, transaction ID), even when multiple sanctions refer to one ticket. The transaction snapshot supplies its historical display data. ReferenceId supplies the ticket lifecycle. The original payment cashier, gate, time and business date survive exit. A hardware operation carries a nullable actor and cannot transfer ownership of a receipt.

The gate balance includes positive outstanding payments from all dates at the receiving gate. Existing entrance scope remains base only. Exclude assessments, membership, NoCharge and settled records. Keep ambiguous or unattributed evidence visible for review and outside the eligible total. Employee filtering affects only transaction details and their subtotal. Totals and page share one serializable read. The active page uses recorded prices, distinguishable uncalculated base, and paid positive non-assessed sanctions capped at recorded sanctions. No read performs repricing.

Finance V2 remains the sole new-client parking handover path. Preview reserves nothing. Confirmation checks owner, gate, selected keys, amount, prior settlement and original request fingerprint. It locks base ticket keys in order, and receipt recovery reuses the request ID. Cashier base verification and identical sanction replay recover lost responses. Authorization checks the current business date, base evidence, sanctions, reservation and entry before exit. It never collects money, renews membership or extends a date. A confirmed overnight payment is a separate action.

## K. Concurrency and recovery review

- Backend discovery reads only a candidate lock key. The serializable capture command revalidates scope and locks the normalized vehicle, optional external request and candidate ticket before authoritative ticket lookup. A changed unique candidate fails closed with Lpr.Busy. No ticket or more than one yields a recorded business denial. The vehicle lock precedes serializable receipt lookup to avoid a duplicate-reader lock inversion.
- A matching external ID reuses its receipt. Changing identity data conflicts. New IDs and unkeyed readings can proceed immediately after payment or a terminal attempt. The five-second setting does not block exit evaluation. Without a stable sender ID transport retries can be indistinguishable from fresh readings.
- The database transaction includes the required raw Backend capture, receipt, authorization, ticket reservation and controller reservation. Commit verification is preserved. A persistence failure produces no independent publish. Existing filtered unique indexes arbitrate other workers. Only conflicting reservations and completed exits prevent a second execution on those grounds. Terminal failures remain history. Live eligibility and mapping checks still apply.
- Hardware dispatch uses a per-operation lock plus the shared mapping lock through publication. A changed mapping fails before claim and releases reservations. An unclaimed operation may dispatch inside its original deadline. Claimed or published work is never retransmitted by recovery. QoS 1 can still redeliver a frame. Firmware must honor command correlation. An in-window success ACK releases the controller, then archive completion releases the ticket. Failed, TimedOut and Unknown release both. Reconciliation records evidence only.
- A new authenticated capture can start another eligible attempt after failure, timeout or unknown delivery without a cashier session or reconciliation. Exact replays cannot. Intentional cashier actions use fresh request IDs. The existing QR policy remains separate. The archive worker retries committed ACK completion without transmitting a command. The original cashier can log out after acceptance. SQL locks coordinate participating processes. They cannot protect against out-of-band configuration edits or prove physical movement.

## L. Original test results

**206 passed, 0 failed, 0 skipped after a group rerun.** The first final-build pass had 205 successes and one LocalDB model lock failure during database creation. All 27 cases in the affected group passed on the same build on rerun. A case-sensitive comparison against discovery found exactly 206 unique names and IDs. The API and test projects built with warnings and zero errors. EF found no pending model changes. See [execution log, commands, interim failures and coverage limits](TEST_RESULTS.md#exit-page-backend-v2). All controller interactions used test clients and isolated loopback brokers. There was no physical relay, deployed sender, live IIS, Angular acceptance or production data verification. A passing suite is evidence for the tested scenarios. It does not certify real hardware, every scheduling permutation or a production topology.

## M. Pending decisions

| Decision or dependency | Current behavior | Required before activation |
|---|---|---|
| Direct MQTT QR | Existing legitimate QR execution remains possible alongside Backend LPR. Both compete for one ticket reservation. | Product and operations must specify whether to retain, restrict or disable direct QR. LPR exclusivity is **blocked**. |
| External sender | Device scheme and configuration implemented. Empty registration denies captures including entrance. | Confirm sender support for HTTPS, headers, key rotation, replay IDs and gate mapping, or provide a trusted authenticated adapter. Test both directions before cutover. |
| Fresh authenticated observations · resolved | A new eligible observation may start a separate operation after terminal failure. No retransmission or timer. | Verify the risk of repeat physical movement after uncertain delivery. |
| Site topology and records | Local SignalR groups and durable SQL receipts. | Validate the supported worker topology, protected broker and receipt storage capacity. Agree on retention before any future deletion. No additional pricing or settlement rule is proposed. |

## N. Frontend handover

Use [EXIT-FE-001 through EXIT-FE-014](FRONTEND_INTEGRATION.md#angular-implementation-checklist) for the required coordinated Angular changes. Gate-type guards and authenticated reconnect come first. Add the gate balance, Supervisor Finance V2 handover, ActiveTicketsBlockComponent, ActiveTicketDetailsComponent and server paging/search. Separate Frontend capture submission from Backend observation. Track original request, operation, command string, ticket, gate, origin and capture independently. Isolate payment recovery and exit actions. Validate the complete sanction receipt. Refresh the two authoritative reads after the documented commit events. Recheck pending IDs after reconnect. No Jira work or Angular files were created.

## O. Deployment and rollback

1. **Keep unattended production activation disabled.** Inventory every effective IIS, environment, secret-provider and JSON override. Confirm device and QR policy, client compatibility, registered gate types, unique LPR IPs and canonical controller IDs 1–65535. Check the automatic-entry and button-lock allowlists. Test real firmware in a controlled staging lane with the site operator. No worker should use a development broker or a shared test credential.
2. **Quiesce all ingress and workers.** Record unclaimed, claimed, Published and Acknowledged operations and their deadlines. Let acknowledged work finish where possible. Reconcile uncertain movement physically. Disable overlapping IIS recycling and stop all processes sharing the database before the mode or version change.
3. **Migrate once.** Take a verified backup and check EF history. For an EntryPageIntegrity database review and apply the attached SQL with one designated migrator. Apply earlier upgrades in order if needed. Verify one history row, Source, the receipt table, foreign key and indexes. Base `Database:ApplyMigrationsOnStartup` remains false. Development and Testing explicitly set true. Respect the environment's effective setting. Avoid concurrent migration and worker startup.
4. **Set the mode pair on every instance.** Source defaults are `LprExit__AutomationMode=Backend`, `LprExit__DuplicateCaptureWindowSeconds=5` (1–3600), `GateOperation__EnableExitGateMqtt=true`, `GateOperation__RequireAcknowledgment=true`, `DispatchWaitTimeoutSeconds=10`, `AckTimeoutSeconds=3` and `RecoveryIntervalSeconds=2` under GateOperation. Development and Testing inherit the mode pair unless overridden. Frontend permits Hardware or explicit Software. Backend requires Hardware. Invalid combinations fail startup. Switching to Frontend alone does not turn off direct MQTT QR execution.
5. **Provision both entrance and exit senders.** Supply the following configuration shape from a protected provider. The identifiers are examples. No device is provisioned in source. A device ID must be unique, stable and case-sensitive. Use a separate high-entropy secret per sender. Distribute the actual key out of band. Keep only SHA-256 hex digests of the exact UTF-8 header text in API configuration.

```text
LprAuthentication__Devices__0__Id=example-exit-camera
LprAuthentication__Devices__0__GateId=10000000-0000-0000-0000-000000000002
LprAuthentication__Devices__0__ParkingSystemConfigurationId=1
LprAuthentication__Devices__0__Enabled=true
LprAuthentication__Devices__0__KeyHashes__0=<64 hex digits from protected provider>
```

The sender transmits X-Lpr-Device (1–64 characters) and X-Lpr-Key (32–256 characters). For example, encode 32 random bytes as hex and hash the resulting text. Add KeyHashes__1 for planned rotation, switch the sender, then remove the old digest. For compromise disable the registration and refresh every instance immediately. Recycle for environment overrides. Verify rejection of the old credential. Never copy device secrets into Angular, source, request logs or this report.

6. **Configure transport and hosting.** Require HTTPS at ingress, trusted forwarding, approved origins, IIS WebSockets and a continuously running worker. Redact query tokens and sensitive headers. Configure Mqtt__Host, Port, ClientId, Username, Password and UseTls through deployment settings. The base MQTT transport settings alone do not provide a production security boundary. Require broker identity checks, TLS, restricted topic ACLs and stable distinct client sessions. See [protocol and dispatch](MQTT_GATE_PROTOCOL.md#exit-v2-dispatch-and-automation). Enable the proper ACK subscriptions before accepting requests. Ensure workers agree on configuration. Use one notification host or validate a SignalR backplane and transport affinity. This branch adds no cross-host event bus.
7. **Coordinate startup.** Deploy the compatible client and sender together with the API. Before opening ingress verify fresh check-in, revoked grant denial, device denial, both gate types, ACK readiness, scoped hub delivery, accounting and original-ID recovery. Monitor capture reasons, lock conflicts, stale mappings, archive backlog, command timeouts and credential failures. Keep physical acceptance separate from simulator evidence.

**Rollback** requires quiescence again. Preserve the additive schema, receipts, operation history and financial records. Keep a compatible secured API if reverting to assisted Frontend mode. Software confirmation requires explicit approval and a matched Frontend setting. Switching mode does not undo completed exits. A previous binary can bypass sender authentication, grant checks and duplicate protections. Do not expose it to live traffic without compensating controls. EF Down removes audit data. Avoid a schema downgrade after use. Prefer a forward fix or a coordinated restore with financial and physical reconciliation.

## P. Final recommendation

**Original review status.** The initial delivery was ready for partial backend review with documented production blockers. See the corrected recommendation above. Independent review should prioritize actor isolation, ticket and controller locking, replay protection, the migration and recovery behavior. This report grants no merge or production approval.
