# Entry page backend implementation report

## A. Executive summary

The six approved backend changes protect cashier occupancy, known vehicle entry and the identity of previously paid requests. Operators can recover a lost response by client UUID. The entrance balance includes recorded cash across all dates. It uses the same Finance V2 sources as settlement to distinguish eligible payments from amounts requiring review. The Angular repository, printing, scanning, pricing hierarchy, QR and MQTT protocols are unchanged.

## B. Task matrix

| Task | Status | Behavior | Principal tests |
|---|---|---|---|
| ENTRY-BE-001 | Implemented | SQL-enforced single occupancy and session-bound release | Gate races, re-login, replay, stale logout, exit cashier and Supervisor isolation |
| ENTRY-BE-002 | Implemented | Access checks precede minimal structured 409 owner metadata | Real HTTP ProblemDetails, assignment, database role mismatch, missing owner and time |
| ENTRY-BE-003 | Implemented | Nullable four-field projection on the existing boolean lookup | Arabic and ASCII normalization, unknown, ambiguous, expired, public and restricted access |
| ENTRY-BE-004 | Implemented | All known vehicles share reservations, active ticket and paid-request checks | Concurrent manual and LPR entry, filtered uniqueness, subscriber changes, late ACK, delayed completion, paid retry and re-entry |
| ENTRY-BE-005 | Implemented | Client UUID read reuses the current operation and printable ticket response | Missing response, invalid IDs, gate and owner isolation, timeout, failure, completion and replay |
| ENTRY-BE-006 | Implemented | Current gate cash, full employee totals, review split and bounded detail | Multiple shifts, unattributed amounts, archive, pending issuance, settlement race and cashier denial |

## C. Changed files

| Responsibility | Paths |
|---|---|
| Public ProblemDetails metadata without serializing exception details | [`BuildingBlock.Api/ProblemDetailsMapping.cs`](../BuildingBlock.Api/ProblemDetailsMapping.cs)<br>[`BuildingBlock.Api/ProblemDetailsMappingMvc.cs`](../BuildingBlock.Api/ProblemDetailsMappingMvc.cs)<br>[`BuildingBlock.Domain/Results/Error.cs`](../BuildingBlock.Domain/Results/Error.cs) |
| Authentication, recovery and balance routes | [`NPark.Api/Controllers/AuthController.cs`](../NPark.Api/Controllers/AuthController.cs)<br>[`NPark.Api/Controllers/FinanceController.cs`](../NPark.Api/Controllers/FinanceController.cs)<br>[`NPark.Api/Controllers/TicketController.cs`](../NPark.Api/Controllers/TicketController.cs) |
| JWT generation and claim names | [`NPark.Application/Abstraction/IJwtProvider.cs`](../NPark.Application/Abstraction/IJwtProvider.cs)<br>[`NPark.Application/Abstraction/Security/ITokenReader.cs`](../NPark.Application/Abstraction/Security/ITokenReader.cs)<br>[`NPark.Infrastructure/Services/Token/JwtProvider.cs`](../NPark.Infrastructure/Services/Token/JwtProvider.cs) |
| Application services and SQL lock registration | [`NPark.Application/Bootstrap/Bootstrap.cs`](../NPark.Application/Bootstrap/Bootstrap.cs)<br>[`NPark.Infrastructure/Bootstrap/Bootstrap.cs`](../NPark.Infrastructure/Bootstrap/Bootstrap.cs) |
| Authoritative identity, gate grants, selection, logout and temporary Supervisor validation | [`NPark.Application/Feature/Auth/Command/LogOut/LogoutCommandHandler.cs`](../NPark.Application/Feature/Auth/Command/LogOut/LogoutCommandHandler.cs)<br>[`NPark.Application/Feature/Auth/Command/SelectGate/SelectGateCommandHandler.cs`](../NPark.Application/Feature/Auth/Command/SelectGate/SelectGateCommandHandler.cs)<br>[`NPark.Application/Feature/Auth/Command/SupervisorLogin/SupervisorLoginCommandHandler.cs`](../NPark.Application/Feature/Auth/Command/SupervisorLogin/SupervisorLoginCommandHandler.cs)<br>[`NPark.Application/Services/GateOccupancyService.cs`](../NPark.Application/Services/GateOccupancyService.cs)<br>[`NPark.Domain/Entities/ParkingGate.cs`](../NPark.Domain/Entities/ParkingGate.cs) |
| Minimal membership projection and response | [`NPark.Application/Feature/ParkingMembershipsManagement/Query/MemberShipExistByVehicleNumber/MemberShipExistByVehicleNumberQueryHandler.cs`](../NPark.Application/Feature/ParkingMembershipsManagement/Query/MemberShipExistByVehicleNumber/MemberShipExistByVehicleNumberQueryHandler.cs)<br>[`NPark.Application/Feature/ParkingMembershipsManagement/Query/MemberShipExistByVehicleNumber/MemberShipExistByVehicleNumberQueryResponse.cs`](../NPark.Application/Feature/ParkingMembershipsManagement/Query/MemberShipExistByVehicleNumber/MemberShipExistByVehicleNumberQueryResponse.cs)<br>[`NPark.Application/Feature/ParkingMembershipsManagement/Query/MemberShipExistByVehicleNumber/MemberShipExistByVehicleNumberSpec.cs`](../NPark.Application/Feature/ParkingMembershipsManagement/Query/MemberShipExistByVehicleNumber/MemberShipExistByVehicleNumberSpec.cs) |
| Entrance-only financial scope, employee aggregates and transaction detail | [`NPark.Application/Feature/Finance/FinanceAccess.cs`](../NPark.Application/Feature/Finance/FinanceAccess.cs)<br>[`NPark.Application/Feature/Finance/GateOutstandingBalance.cs`](../NPark.Application/Feature/Finance/GateOutstandingBalance.cs) |
| Transaction-owned user, gate and normalized vehicle locks | [`NPark.Application/Services/IEntryLock.cs`](../NPark.Application/Services/IEntryLock.cs)<br>[`NPark.Infrastructure/Services/EntryLock.cs`](../NPark.Infrastructure/Services/EntryLock.cs) |
| Shared manual, hardware and retry checks, paid conflict protection, subscriber validation and consistent status reads | [`NPark.Application/Feature/TicketsManagement/Command/Add/EntryRequestActions.cs`](../NPark.Application/Feature/TicketsManagement/Command/Add/EntryRequestActions.cs)<br>[`NPark.Application/Feature/TicketsManagement/Command/Add/IssueAutomaticVisitorTicket.cs`](../NPark.Application/Feature/TicketsManagement/Command/Add/IssueAutomaticVisitorTicket.cs)<br>[`NPark.Application/Feature/TicketsManagement/Command/Add/PrepareManualEntry.cs`](../NPark.Application/Feature/TicketsManagement/Command/Add/PrepareManualEntry.cs)<br>[`NPark.Application/Services/EntryPreparationService.cs`](../NPark.Application/Services/EntryPreparationService.cs)<br>[`NPark.Application/Services/EntryRequestReader.cs`](../NPark.Application/Services/EntryRequestReader.cs)<br>[`NPark.Application/Services/SubscriberEligibilityService.cs`](../NPark.Application/Services/SubscriberEligibilityService.cs)<br>[`NPark.Domain/Entities/PendingEntryRequest.cs`](../NPark.Domain/Entities/PendingEntryRequest.cs) |
| Arabic and English workflow messages | [`NPark.Domain/Resource/ErrorMessage.ar.resx`](../NPark.Domain/Resource/ErrorMessage.ar.resx)<br>[`NPark.Domain/Resource/ErrorMessage.resx`](../NPark.Domain/Resource/ErrorMessage.resx) |
| EF model, occupancy concurrency and filtered indexes | [`NPark.Infrastructure/Configuration/ParkingGateConfiguration.cs`](../NPark.Infrastructure/Configuration/ParkingGateConfiguration.cs)<br>[`NPark.Infrastructure/Configuration/ParkingWorkflowConfiguration.cs`](../NPark.Infrastructure/Configuration/ParkingWorkflowConfiguration.cs)<br>[`NPark.Infrastructure/Configuration/TicketArchiveConfiguration.cs`](../NPark.Infrastructure/Configuration/TicketArchiveConfiguration.cs)<br>[`NPark.Infrastructure/Configuration/TicketConfiguration.cs`](../NPark.Infrastructure/Configuration/TicketConfiguration.cs) |
| Upgrade, rollback, migration metadata and current model snapshot | [`NPark.Infrastructure/Migrations/20261216150105_EntryPageIntegrity.Designer.cs`](../NPark.Infrastructure/Migrations/20261216150105_EntryPageIntegrity.Designer.cs)<br>[`NPark.Infrastructure/Migrations/20261216150105_EntryPageIntegrity.cs`](../NPark.Infrastructure/Migrations/20261216150105_EntryPageIntegrity.cs)<br>[`NPark.Infrastructure/Migrations/NParkDBContextModelSnapshot.cs`](../NPark.Infrastructure/Migrations/NParkDBContextModelSnapshot.cs) |
| Gate, entry, membership, financial, migration and pricing regression coverage | [`NPark.Tests/AcknowledgedEntryIntegrationTests.cs`](../NPark.Tests/AcknowledgedEntryIntegrationTests.cs)<br>[`NPark.Tests/EntryPageIntegrationTests.cs`](../NPark.Tests/EntryPageIntegrationTests.cs)<br>[`NPark.Tests/MembershipMigrationTests.cs`](../NPark.Tests/MembershipMigrationTests.cs)<br>[`NPark.Tests/PricingHierarchyMigrationTests.cs`](../NPark.Tests/PricingHierarchyMigrationTests.cs)<br>[`NPark.Tests/PricingSchemeMigrationTests.cs`](../NPark.Tests/PricingSchemeMigrationTests.cs)<br>[`NPark.Tests/PricingWorkflowIntegrationTests.cs`](../NPark.Tests/PricingWorkflowIntegrationTests.cs)<br>[`NPark.Tests/VehicleNumberIntegrationTests.cs`](../NPark.Tests/VehicleNumberIntegrationTests.cs) |
| API, rollout and frontend handover | [API_CONTRACT_CHANGES.md](API_CONTRACT_CHANGES.md), [DATABASE_MIGRATION.md](DATABASE_MIGRATION.md), [FRONTEND_INTEGRATION.md](FRONTEND_INTEGRATION.md) |
| Diagnostics, upgrade and evidence | [ENTRY_PREFLIGHT.sql](ENTRY_PREFLIGHT.sql), [ENTRY_PAGE_INTEGRITY.sql](ENTRY_PAGE_INTEGRITY.sql), [TEST_RESULTS.md](TEST_RESULTS.md), this report |

## D. Database changes

[Migration and rollback runbook](DATABASE_MIGRATION.md#entry-page-integrity) covers `20261216150105_EntryPageIntegrity`. Two nullable gate session fields, one unique filtered owner index, two payment-gate indexes and one unreserved positive request index are added. SQL errors 51110 and 51111 stop inconsistent upgrades. No owner is inferred and no record is released or rewritten. Existing active tickets can contain duplicates that require manual review. The migration leaves those records untouched. The existing filtered reservation index now covers both ticket types. All writers must use the upgraded preparation path.

## E. API contracts

The [method, request and JSON reference](API_CONTRACT_CHANGES.md#entry-page-backend--entry-be-001-through-entry-be-006) is part of this report. It lists status codes, nullable fields, error payloads and compatibility rules.

| Endpoint | Result |
|---|---|
| `POST /api/auth/CheckGate` | `{gateId}` returns the existing token DTO. 409 `Gate.Occupied` adds gate ID, number, nullable owner and UTC start. 409 `Gate.UserAlreadyOccupiesAnotherGate` identifies the caller's gate. |
| `POST /api/auth/Logout` | `{}` returns 204. The matching owner and grant are required for a release. |
| `POST /api/auth/SuperVisorLogin` | Supervisor credentials, gate number and type return a scoped token with no occupancy rights. |
| `GET /api/ParkingMemberships/IsMemberShip?VehicleNumber=...` | 200 `{isExist,summary}`. A unique match with `GenerateTicket` supplies name, card number, stored vehicle and expiration. |
| `POST /api/Ticket/AddTicketV2`, `POST /api/Ticket/AddTicket`, `POST /api/Ticket/EntryRequests/{entryRequestId}/Attempts` | Existing multipart creation and JSON attempt bodies. 200/202 entry response or 409 for active, reserved or unresolved paid identities. |
| `GET /api/Ticket/EntryRequests/by-client-request/{clientRequestId}` | 200 existing entry response. Unknown and inaccessible records share 404 `EntryRequestNotFound`. The original ID-based status route remains available. |
| `GET /api/Finance/gate-outstanding-balance` | Optional matching `gateId`, `employeeUserId`, `pageNumber`, `pageSize`. 200 EGP totals, employee groups and filtered detail. 403 `Finance.Forbidden` or 422 `Finance.InvalidFilter`. |

## F. Security and concurrency

Gate selection takes transaction-owned SQL application locks by cashier then gate, checks the current database role and assignment, and signs the JWT before saving. Re-login replaces the release grant. A stale logout cannot release another session. Temporary Supervisor authentication checks the Supervisor role. The balance path validates current permission, role and entrance scope, including the active grant for a cashier. General finance and settlement authorization remain separate.

Vehicle locks, serializable transactions, binary plate comparison and the existing unique reservation key cover all supported entry paths. The pending payment stays attached to its original ticket identity through failure and retry. ACK holds the entry reservation through atomic issuance. Terminal failures release controller reservations. The recovery GET joins the correlated request and operation under repeatable read and performs no writes or physical commands. POST fingerprint checking is unchanged. The balance reads SQL employee aggregates and paginated detail in one serializable transaction. The Finance V2 source query resolves precedence and persisted settlement evidence before the employee filter.

## G. Test results

**All 186 discovered cases passed with zero failures and zero skips.** The Release build returned zero errors and 51 warnings. See [commands, cases, failures and reruns](TEST_RESULTS.md#entry-page-backend-verification) for the Release build, SQL Server, MQTT simulation, migration rehearsal and complete suite.

## H. Frontend handover

The [six integration items](FRONTEND_INTEGRATION.md#entry-page-integration) cover selection and logout, conflict display, membership summary, duplicate handling, recovery and cash. Preserve the client UUID before submission. A transient 404 can race a commit. Keep payment and issuance independent. Read the balance again after a payment or settlement, since there is no new balance event.

## I. Risks and decisions for review

- Anonymous membership callers retain the existing boolean. Only authenticated ticket generators receive personal display fields. An ambiguous match has no summary. Admin and Supervisor gate context does not consume cashier occupancy.
- A pre-upgrade cashier must reselect the existing gate. A new login of the same cashier can resume that gate without resetting the start time. Wrong assignments and non-cashier legacy occupancies require administrative review.
- Plate-less workflows cannot guarantee identity of the physical vehicle. The new protection covers supported API and hardware entry writers. Direct SQL, mixed old/new writers, historic duplicates and unresolved legacy payments require the preflight and coordinated rollout.
- Known entrance payments missing a cashier remain visible for review. A payment with no recorded payment gate cannot be attributed to a specific gate. Explicit Exit pricing stays outside the entrance read.
- Only isolated data and a loopback broker were used. Target data, production query cardinalities, production SQL permissions and physical equipment remain unverified. Review the existing build warnings separately.

## J. Review readiness

Branch `fix/entry-page-backend-improvements` starts at reviewed master `3b671da98c1eae1aadae01f57ba41d3acb6899f5`. The implementation and tests are in `f17f07647b36514dec2e89aac1f43cc94c4ac799`. The brief's repository and the configured NileTronixRepositories remote resolved to the same master commit at inspection. The implementation is ready for code review. Deployment still requires approval. No push, merge, deployment or production migration was performed.
