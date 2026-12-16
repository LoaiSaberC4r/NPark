# File inventory

## NPARK-HPR-001 · Pricing hierarchy

71 files relative to `85be2532281f9148829280e1d9b92d0bd3e46579`. Paths are relative to the repository root.

### NPark.Domain

| File | Purpose |
|---|---|
| [`NPark.Domain/Entities/PricingScheme.cs`](../NPark.Domain/Entities/PricingScheme.cs) | Assign and detach matching categories without altering tariff factories or calculations. |
| [`NPark.Domain/Entities/PricingSchemeCategory.cs`](../NPark.Domain/Entities/PricingSchemeCategory.cs) | Define a single-level audited category, validate its name and type, and allow renames. |
| [`NPark.Domain/Resource/ErrorMessage.ar.resx`](../NPark.Domain/Resource/ErrorMessage.ar.resx) | Provide Arabic translations of the hierarchy errors. |
| [`NPark.Domain/Resource/ErrorMessage.resx`](../NPark.Domain/Resource/ErrorMessage.resx) | Add localized English hierarchy errors. |

### NPark.Application

| File | Purpose |
|---|---|
| [`NPark.Application/Feature/ParkingMembershipsManagement/Query/GetActiveMembership/GetActiveMembershipQueryResponse.cs`](../NPark.Application/Feature/ParkingMembershipsManagement/Query/GetActiveMembership/GetActiveMembershipQueryResponse.cs) | Expose current plan and category fields in the active report. |
| [`NPark.Application/Feature/ParkingMembershipsManagement/Query/GetAll/GetAllParkingMembershipQueryResponse.cs`](../NPark.Application/Feature/ParkingMembershipsManagement/Query/GetAll/GetAllParkingMembershipQueryResponse.cs) | Expose current plan and category fields in the membership list. |
| [`NPark.Application/Feature/ParkingMembershipsManagement/Query/GetInactiveMembership/GetInactiveMembershipQueryResponse.cs`](../NPark.Application/Feature/ParkingMembershipsManagement/Query/GetInactiveMembership/GetInactiveMembershipQueryResponse.cs) | Expose current plan and category fields in the inactive report. |
| [`NPark.Application/Feature/ParkingMembershipsManagement/Query/GetMembershipExpireNextSevenDays/GetMembershipExpireNextSevenDaysQueryResponse.cs`](../NPark.Application/Feature/ParkingMembershipsManagement/Query/GetMembershipExpireNextSevenDays/GetMembershipExpireNextSevenDaysQueryResponse.cs) | Expose current plan and category fields in the expiring report. |
| [`NPark.Application/Feature/PricingSchemaManagement/Command/Add/AddPricingSchemaCommand.cs`](../NPark.Application/Feature/PricingSchemaManagement/Command/Add/AddPricingSchemaCommand.cs) | Carry optional assignment through a transactional Subscription or Exit create. |
| [`NPark.Application/Feature/PricingSchemaManagement/Command/Add/AddPricingSchemaCommandHandler.cs`](../NPark.Application/Feature/PricingSchemaManagement/Command/Add/AddPricingSchemaCommandHandler.cs) | Resolve the type, categorize the new leaf and flush in the unit of work. |
| [`NPark.Application/Feature/PricingSchemaManagement/Command/Add/AddPricingSchemaCommandValidation.cs`](../NPark.Application/Feature/PricingSchemaManagement/Command/Add/AddPricingSchemaCommandValidation.cs) | Reject empty IDs and defer scope-sensitive uniqueness to the transactional handler. |
| [`NPark.Application/Feature/PricingSchemaManagement/Command/CreateEnterPriceSchema/CreateEnterPriceSchemaCommand.cs`](../NPark.Application/Feature/PricingSchemaManagement/Command/CreateEnterPriceSchema/CreateEnterPriceSchemaCommand.cs) | Carry category ID into the transaction and return current category ID and name. |
| [`NPark.Application/Feature/PricingSchemaManagement/Command/CreateEnterPriceSchema/CreateEnterPriceSchemaCommandHandler.cs`](../NPark.Application/Feature/PricingSchemaManagement/Command/CreateEnterPriceSchema/CreateEnterPriceSchemaCommandHandler.cs) | Apply scoped uniqueness, persist the Entrance leaf and return its parent metadata. |
| [`NPark.Application/Feature/PricingSchemaManagement/Command/CreateEnterPriceSchema/CreateEnterPriceSchemaCommandValidator.cs`](../NPark.Application/Feature/PricingSchemaManagement/Command/CreateEnterPriceSchema/CreateEnterPriceSchemaCommandValidator.cs) | Validate a supplied UUID and the trimmed name length. |
| [`NPark.Application/Feature/PricingSchemaManagement/Command/CreateEnterPriceSchema/EnterPriceSchemaByNameSpec.cs`](../NPark.Application/Feature/PricingSchemaManagement/Command/CreateEnterPriceSchema/EnterPriceSchemaByNameSpec.cs) | Limit the legacy name predicate to other standalone Entrance tariffs. |
| [`NPark.Application/Feature/PricingSchemaManagement/Command/Update/UpdatePricingSchemaCommand.cs`](../NPark.Application/Feature/PricingSchemaManagement/Command/Update/UpdatePricingSchemaCommand.cs) | Track category field presence independently of its nullable value. |
| [`NPark.Application/Feature/PricingSchemaManagement/Command/Update/UpdatePricingSchemaCommandHandler.cs`](../NPark.Application/Feature/PricingSchemaManagement/Command/Update/UpdatePricingSchemaCommandHandler.cs) | Apply the effective category and financial edits in one transaction. |
| [`NPark.Application/Feature/PricingSchemaManagement/Command/Update/UpdatePricingSchemaCommandValidator.cs`](../NPark.Application/Feature/PricingSchemaManagement/Command/Update/UpdatePricingSchemaCommandValidator.cs) | Reject the empty UUID while allowing omission and explicit null. |
| [`NPark.Application/Feature/PricingSchemaManagement/PricingSchemeRules.cs`](../NPark.Application/Feature/PricingSchemaManagement/PricingSchemeRules.cs) | Resolve a same-type parent, enforce effective name scope and preserve standalone edits. |
| [`NPark.Application/Feature/PricingSchemaManagement/Query/GetAll/GetAllPricingSchemaQuery.cs`](../NPark.Application/Feature/PricingSchemaManagement/Query/GetAll/GetAllPricingSchemaQuery.cs) | Accept optional category and standalone filters. |
| [`NPark.Application/Feature/PricingSchemaManagement/Query/GetAll/GetAllPricingSchemaQueryHandler.cs`](../NPark.Application/Feature/PricingSchemaManagement/Query/GetAll/GetAllPricingSchemaQueryHandler.cs) | Reject contradictory filters and empty category IDs. |
| [`NPark.Application/Feature/PricingSchemaManagement/Query/GetAll/GetAllPricingSchemaQueryResponse.cs`](../NPark.Application/Feature/PricingSchemaManagement/Query/GetAll/GetAllPricingSchemaQueryResponse.cs) | Expose current category ID and name on each pricing row. |
| [`NPark.Application/Feature/PricingSchemaManagement/Query/GetEnterPriceSchemasForSelection/GetEnterPriceSchemasForSelectionQuery.cs`](../NPark.Application/Feature/PricingSchemaManagement/Query/GetEnterPriceSchemasForSelection/GetEnterPriceSchemasForSelectionQuery.cs) | Request typed Entrance projection rows for flat or grouped selection. |
| [`NPark.Application/Feature/PricingSchemaManagement/Query/GetEnterPriceSchemasForSelection/GetEnterPriceSchemasForSelectionQueryHandler.cs`](../NPark.Application/Feature/PricingSchemaManagement/Query/GetEnterPriceSchemasForSelection/GetEnterPriceSchemasForSelectionQueryHandler.cs) | Run one cancellable selection projection for Entrance leaves. |
| [`NPark.Application/Feature/PricingSchemaManagement/Query/GetEnterPriceSchemasForSelection/GetEnterPriceSchemasForSelectionSpec.cs`](../NPark.Application/Feature/PricingSchemaManagement/Query/GetEnterPriceSchemasForSelection/GetEnterPriceSchemasForSelectionSpec.cs) | Order Entrance leaves and project parent fields for tree mode using the existing eligibility predicate. |
| [`NPark.Application/Feature/PricingSchemaManagement/Query/GetOrderSchema/GetOrderSchemaQueryResponse.cs`](../NPark.Application/Feature/PricingSchemaManagement/Query/GetOrderSchema/GetOrderSchemaQueryResponse.cs) | Add nullable category fields to the existing flat tier DTO. |
| [`NPark.Application/Feature/PricingSchemaManagement/Query/GetPricingSchema/GetPricingSchemaQuery.cs`](../NPark.Application/Feature/PricingSchemaManagement/Query/GetPricingSchema/GetPricingSchemaQuery.cs) | Request typed Subscription projection rows for flat or grouped selection. |
| [`NPark.Application/Feature/PricingSchemaManagement/Query/GetPricingSchema/GetPricingSchemaQueryHandler.cs`](../NPark.Application/Feature/PricingSchemaManagement/Query/GetPricingSchema/GetPricingSchemaQueryHandler.cs) | Run one cancellable selection projection for Subscription leaves. |
| [`NPark.Application/Feature/PricingSchemaManagement/Query/GetRepeatedPricingSchema/GetRepeatedPricingSchemaQuery.cs`](../NPark.Application/Feature/PricingSchemaManagement/Query/GetRepeatedPricingSchema/GetRepeatedPricingSchemaQuery.cs) | Request typed Exit projection rows for flat or grouped selection. |
| [`NPark.Application/Feature/PricingSchemaManagement/Query/GetRepeatedPricingSchema/GetRepeatedPricingSchemaQueryHandler.cs`](../NPark.Application/Feature/PricingSchemaManagement/Query/GetRepeatedPricingSchema/GetRepeatedPricingSchemaQueryHandler.cs) | Run one cancellable selection projection for Exit leaves. |
| [`NPark.Application/Feature/PricingSchemaManagement/Query/PricingSelection.cs`](../NPark.Application/Feature/PricingSchemaManagement/Query/PricingSelection.cs) | Partition projected rows into typed, nonempty groups and standalone leaves in memory. |
| [`NPark.Application/Feature/PricingSchemeCategoryManagement/Command/Add/AddPricingCategoryCommand.cs`](../NPark.Application/Feature/PricingSchemeCategoryManagement/Command/Add/AddPricingCategoryCommand.cs) | Validate and create an empty typed category in a serializable transaction. |
| [`NPark.Application/Feature/PricingSchemeCategoryManagement/Command/Delete/DeletePricingCategoryCommand.cs`](../NPark.Application/Feature/PricingSchemeCategoryManagement/Command/Delete/DeletePricingCategoryCommand.cs) | Check references and delete only an empty category inside the transaction. |
| [`NPark.Application/Feature/PricingSchemeCategoryManagement/Command/Update/UpdatePricingCategoryCommand.cs`](../NPark.Application/Feature/PricingSchemeCategoryManagement/Command/Update/UpdatePricingCategoryCommand.cs) | Validate rename, exclude the current ID and guard type immutability. |
| [`NPark.Application/Feature/PricingSchemeCategoryManagement/Query/GetAll/GetPricingCategoriesQuery.cs`](../NPark.Application/Feature/PricingSchemeCategoryManagement/Query/GetAll/GetPricingCategoriesQuery.cs) | Validate the optional filter and project ordered parents and child counts. |
| [`NPark.Application/Feature/PricingSchemeCategoryManagement/Shared/PricingCategoryRules.cs`](../NPark.Application/Feature/PricingSchemeCategoryManagement/Shared/PricingCategoryRules.cs) | Share the management DTO, localized validation, duplicate checks and named SQL constraint mapping. |
| [`NPark.Application/Specifications/ParkingMembershipSpecification/GetActiveMembershipSpecification.cs`](../NPark.Application/Specifications/ParkingMembershipSpecification/GetActiveMembershipSpecification.cs) | Project the current plan and category without changing filters for the active report. |
| [`NPark.Application/Specifications/ParkingMembershipSpecification/GetInactiveMembershipSpecification.cs`](../NPark.Application/Specifications/ParkingMembershipSpecification/GetInactiveMembershipSpecification.cs) | Project the current plan and category without changing filters for the inactive report. |
| [`NPark.Application/Specifications/ParkingMembershipSpecification/GetMembershipExpireNextSevenDaysSpecification.cs`](../NPark.Application/Specifications/ParkingMembershipSpecification/GetMembershipExpireNextSevenDaysSpecification.cs) | Project the current plan and category without changing filters for the expiring report. |
| [`NPark.Application/Specifications/ParkingMembershipSpecification/GetParkingMembershipWithPriceSchemaSpec.cs`](../NPark.Application/Specifications/ParkingMembershipSpecification/GetParkingMembershipWithPriceSchemaSpec.cs) | Project the current plan and category without changing filters for the membership list. |
| [`NPark.Application/Specifications/PricingSchemaSpecification/GetAllPricingSchemaSpecification.cs`](../NPark.Application/Specifications/PricingSchemaSpecification/GetAllPricingSchemaSpecification.cs) | Filter before pagination and project nullable classification. |
| [`NPark.Application/Specifications/PricingSchemaSpecification/GetOrderSchemaSpecificaiton.cs`](../NPark.Application/Specifications/PricingSchemaSpecification/GetOrderSchemaSpecificaiton.cs) | Project category metadata alongside the saved global position. |
| [`NPark.Application/Specifications/PricingSchemaSpecification/GetPricingSchemaQuerySpecification.cs`](../NPark.Application/Specifications/PricingSchemaSpecification/GetPricingSchemaQuerySpecification.cs) | Order Subscription leaves and project parent fields for tree mode using the existing eligibility predicate. |
| [`NPark.Application/Specifications/PricingSchemaSpecification/GetRepeatedPricingSchemaSpecification.cs`](../NPark.Application/Specifications/PricingSchemaSpecification/GetRepeatedPricingSchemaSpecification.cs) | Order Exit leaves and project parent fields for tree mode using the existing eligibility predicate. |

### NPark.Api

| File | Purpose |
|---|---|
| [`NPark.Api/Attribute/PricingSelectionAttribute.cs`](../NPark.Api/Attribute/PricingSelectionAttribute.cs) | Describe both selection response shapes and view choices in OpenAPI. |
| [`NPark.Api/Contracts/EnterPriceSchemas/CreateEnterPriceSchemaRequest.cs`](../NPark.Api/Contracts/EnterPriceSchemas/CreateEnterPriceSchemaRequest.cs) | Bind the optional Entrance category ID. |
| [`NPark.Api/Controllers/ParkingMembershipsController.cs`](../NPark.Api/Controllers/ParkingMembershipsController.cs) | Protect current membership lists and reports against exception text in unexpected failures. |
| [`NPark.Api/Controllers/PricingResultMapping.cs`](../NPark.Api/Controllers/PricingResultMapping.cs) | Preserve shared status, codes and retry semantics while replacing internal exception text with a localized message. |
| [`NPark.Api/Controllers/PricingSchemaController.cs`](../NPark.Api/Controllers/PricingSchemaController.cs) | Forward Entrance category selection and map the optional view to a typed array or tree. |
| [`NPark.Api/Controllers/PricingSchemeCategoryController.cs`](../NPark.Api/Controllers/PricingSchemeCategoryController.cs) | Expose four permission-checked category operations with Result mapping. |
| [`NPark.Api/Program.cs`](../NPark.Api/Program.cs) | Register the pricing-specific Swagger operation filter. |

### NPark.Infrastructure

| File | Purpose |
|---|---|
| [`NPark.Infrastructure/Configuration/PricingSchemeCategoryConfiguration.cs`](../NPark.Infrastructure/Configuration/PricingSchemeCategoryConfiguration.cs) | Map the parent table, valid types and type-scoped name index. |
| [`NPark.Infrastructure/Configuration/PricingSchemeConfiguration.cs`](../NPark.Infrastructure/Configuration/PricingSchemeConfiguration.cs) | Enforce the composite FK, restrictive deletion and filtered leaf uniqueness. |
| [`NPark.Infrastructure/Migrations/20261216111533_AddPricingSchemeHierarchy.Designer.cs`](../NPark.Infrastructure/Migrations/20261216111533_AddPricingSchemeHierarchy.Designer.cs) | Capture the migration target model for EF. |
| [`NPark.Infrastructure/Migrations/20261216111533_AddPricingSchemeHierarchy.cs`](../NPark.Infrastructure/Migrations/20261216111533_AddPricingSchemeHierarchy.cs) | Add the nullable relationship and parent storage with an explicit Down path. |
| [`NPark.Infrastructure/Migrations/NParkDBContextModelSnapshot.cs`](../NPark.Infrastructure/Migrations/NParkDBContextModelSnapshot.cs) | Track the resulting model for subsequent migrations. |

### NPark.Tests

| File | Purpose |
|---|---|
| [`NPark.Tests/MembershipMigrationTests.cs`](../NPark.Tests/MembershipMigrationTests.cs) | Seed through the historical schema and retain finance assertions before checking the latest model. |
| [`NPark.Tests/ParkingWorkflowIntegrationTests.cs`](../NPark.Tests/ParkingWorkflowIntegrationTests.cs) | Allow an optional SQL interceptor in the test host to count selection reads. |
| [`NPark.Tests/PricingHierarchyConcurrencyTests.cs`](../NPark.Tests/PricingHierarchyConcurrencyTests.cs) | Exercise direct SQL guards and competing writes, moves and deletes. |
| [`NPark.Tests/PricingHierarchyDomainTests.cs`](../NPark.Tests/PricingHierarchyDomainTests.cs) | Exercise all three types, domain invariants, Arabic lookup and JSON field presence. |
| [`NPark.Tests/PricingHierarchyFinancialTests.cs`](../NPark.Tests/PricingHierarchyFinancialTests.cs) | Check actual tickets, subscriber entry, membership validity, reports, replay and unchanged exit quotes. |
| [`NPark.Tests/PricingHierarchyHttpTests.cs`](../NPark.Tests/PricingHierarchyHttpTests.cs) | Test authorization, CRUD, filters, scoped naming, JSON contracts, Swagger, one-query selection and safe error responses under simulated read failures. |
| [`NPark.Tests/PricingHierarchyMigrationTests.cs`](../NPark.Tests/PricingHierarchyMigrationTests.cs) | Verify a populated upgrade, repeated deployment, data preservation and disposable rollback. |
| [`NPark.Tests/PricingSchemeMigrationTests.cs`](../NPark.Tests/PricingSchemeMigrationTests.cs) | Read only the columns available at the historical pricing milestone. |

### docs

| File | Purpose |
|---|---|
| [`docs/API_CONTRACT_CHANGES.md`](../docs/API_CONTRACT_CHANGES.md) | Document routes, status codes, permissions, examples and naming semantics. |
| [`docs/CHANGED_FILES.md`](../docs/CHANGED_FILES.md) | Inventory the implementation and explain each file. |
| [`docs/DATABASE_MIGRATION.md`](../docs/DATABASE_MIGRATION.md) | Describe preflight, backup, schema changes, deployment and rollback limits. |
| [`docs/FRONTEND_INTEGRATION.md`](../docs/FRONTEND_INTEGRATION.md) | Map verified Angular consumers to typed trees and confirmation-safe integration. |
| [`docs/PRICING_SCHEME_HIERARCHY.md`](../docs/PRICING_SCHEME_HIERARCHY.md) | Summarize implementation, decisions, risks and release evidence. |
| [`docs/PRICING_SCHEME_HIERARCHY.sql`](../docs/PRICING_SCHEME_HIERARCHY.sql) | Supply the idempotent SQL Server delta from the finance baseline. |
| [`docs/TEST_RESULTS.md`](../docs/TEST_RESULTS.md) | Record commands, test coverage, environment and observed verification results. |

## NPARK-LPR-001 vehicle numbers

| File or entry point | Change and reason |
| --- | --- |
| `VehicleNumberNormalizer.cs` | Shared display and comparison methods preserve distinct identities while giving clients consistent spacing. |
| `VehicleNumberComparison.cs`, `VehicleNumberComparisonConfiguration.cs`, `NParkDBContext.cs` | Compose reusable exact and substring predicates and translate stored values with SQL Server built-ins and a binary collation. |
| `LprVehicleDetectedCommandHandler.cs`, `LprCapture.cs`, `GateOperationService.cs` | Display the formatted value through HTTP and SignalR, store raw data and match recent captures across legacy and new key formats. `LprCaptureArchive.cs` continues copying the raw and persisted derived fields. |
| `MemberShipExistByVehicleNumberQueryHandler.cs`, `MemberShipExistByVehicleNumberSpec.cs`, `MemberShipExistQueryHandler.cs`, `GetCardSummaryByIdSpec.cs` | Use exact plate matching. The dedicated handler now executes its specification. The general lookup and summary retain their card predicates. |
| `SubscriberEligibilityService.cs`, `GetActiveSubscriberTicketSpec.cs` | Share the plate comparison across entry preparation, explicit retry and B2 eligibility. Preserve validity checks, ambiguity rejection and card and national ID conflict checks. |
| `PendingEntryRequest.cs`, `EntryPreparationService.cs` | Use a collation-safe encoded key for new reservations and fresh attempts. Legacy raw snapshots support conflict checks inside the serializable preparation transaction. |
| `TicketByVehicleNumberSpecification.cs`, `ValidateExitByTextCommandHandler.cs` | Apply exact matching in both exit routes and pass the original text into the plate fallback. QR and card lookup keep their original preprocessing and precedence. |
| `SearchTicketSpecification.cs`, `SearchTicketArchiveSpecification.cs`, `SearchTicketQuerySpecification.cs`, `GetTicketDetailsSpecification.cs`, `GetParkingMembershipWithPriceSchemaSpec.cs` | Apply normalized substring matching to the plate predicates for active tickets, archives, admin ticket details and membership lists. |
| `TicketReportSpec.cs`, `ActiveTicketReportSpec.cs`, `ArchivedTicketReportSpec.cs` | Apply normalized substring matching to the vehicle field. The audit found only vehicle projections in the cashier and supervisor collection reports and transaction records. |
| `VehicleNumberNormalizerTests.cs`, `VehicleNumberIntegrationTests.cs`, `EntranceMqttIntegrationTests.cs`, `AcknowledgedEntryIntegrationTests.cs` | Exercise Unicode and punctuation, SQL translation, API lookup, ambiguity, reporting, legacy keys, MQTT isolation, concurrency and the ACK lifecycle. |
| `API_CONTRACT_CHANGES.md`, `FRONTEND_INTEGRATION.md`, `TEST_RESULTS.md`, `CHANGED_FILES.md` | Record compatibility, verification and deployment considerations. |

### Deployment and existing data

There is no schema or data migration. Membership, ticket, and report queries read the original plate columns. Recent LPR matching uses the raw plate within the existing gate, controller and duplicate-window predicates. Existing captures and archives retain the old key values, and new captures store the shared comparison key.

The reservation index retains its existing filter, uniqueness and column length. New subscriber reservation keys use a fixed ASCII prefix longer than the legacy 20-character membership plate limit, followed by four hex digits per normalized UTF-16 code unit. This keeps distinct identities separate under the index's existing collation. The original reservation plate is used to detect equivalent legacy reservations even when their persisted keys differ. The serializable transaction, existing unique indexes, and row versions continue to protect payment, subscriber, card, capture, and ticket identity. A legacy failed request gets the new derived key when a fresh attempt starts. Reserved legacy rows remain in place.

Use a coordinated cutover for the entry-writing instances so they all apply the same conflict checks. Before reverting to an older build, allow outstanding entry attempts and the configured capture duplicate window to complete through the normal workflow. The query requires SQL Server 2017 or later for `TRANSLATE`. The schema snapshot and `Database:ApplyMigrationsOnStartup` remain applicable. [SQL Server TRANSLATE documentation](https://learn.microsoft.com/en-us/sql/t-sql/functions/translate-transact-sql).

To inspect pre-existing equivalent active reservations, run this read-only preflight in the approved environment. Review any returned counts with operations before rollout. Existing conflicts are neither merged nor released.

```sql
DECLARE @Whitespace nvarchar(25) =
    NCHAR(9) + NCHAR(10) + NCHAR(11) + NCHAR(12) + NCHAR(13) + NCHAR(32) +
    NCHAR(133) + NCHAR(160) + NCHAR(5760) +
    NCHAR(8192) + NCHAR(8193) + NCHAR(8194) + NCHAR(8195) + NCHAR(8196) + NCHAR(8197) +
    NCHAR(8198) + NCHAR(8199) + NCHAR(8200) + NCHAR(8201) + NCHAR(8202) +
    NCHAR(8232) + NCHAR(8233) + NCHAR(8239) + NCHAR(8287) + NCHAR(12288);

WITH ReservedPlates AS (
    SELECT REPLACE(TRANSLATE([VehicleNumber] COLLATE Latin1_General_100_BIN2,
        N'abcdefghijklmnopqrstuvwxyz' + @Whitespace,
        N'ABCDEFGHIJKLMNOPQRSTUVWXYZ' + REPLICATE(N' ', 25)),
        N' ', N'') COLLATE Latin1_General_100_BIN2 AS PlateKey
    FROM dbo.PendingEntryRequests
    WHERE ResourcesReserved = 1 AND SubscriberId IS NOT NULL
), DuplicatePlates AS (
    SELECT COUNT_BIG(*) AS Reservations
    FROM ReservedPlates
    WHERE PlateKey <> N''
    GROUP BY PlateKey
    HAVING COUNT_BIG(*) > 1
)
SELECT COUNT_BIG(*) AS ConflictingPlateGroups, COALESCE(SUM(Reservations), 0) AS ReservationsInConflict
FROM DuplicatePlates;
```

## ACK-based ticket issuance

| File | Change | Reason |
| --- | --- | --- |
| `BuildingBlock.Domain/Exceptions/ExceptionToErrorMapper.cs` | Maps SQL failures to a safe infrastructure error | Keep raw SQL errors out of response and pipeline message text |
| `NPark.Api/Controllers/TicketController.cs` | Routes AddTicket, status and fresh attempt responses | Return committed ticket data or asynchronous status with `Location` |
| `NPark.Application/Bootstrap/Bootstrap.cs` | Registers entry services | Resolve preparation, reads and completion in the existing pipeline |
| `AddTicketCommand.cs`, `AddTicketCommandValidation.cs`, `AddTicketCommandResponse.cs` | Define request identity and issuance status | Preserve the multipart and final issuance fields while entries are asynchronous |
| `AddTicketCommandHandler.cs`, `PrepareManualEntry.cs`, removed `PersistIssuedTicket.cs` | Stage uploads, check replay, prepare the request and authorize its attempt | Store payment and files before dispatch and defer ticket creation |
| `EntryRequestActions.cs`, `EntryRequestReader.cs` | Read status and authorize idempotent fresh attempts | Recover lost responses and control retry scope |
| `IssueAutomaticVisitorTicket.cs`, `ParkingEventProcessingService.cs` | Prepare automatic entry and retain legacy event processing | Require the same ACK lifecycle for visitor pickup |
| `EntryPreparationService.cs`, `SubscriberEligibilityService.cs` | Validate current gate, card, membership and identity reservations | Protect concurrent requests and keep the original ticket identity |
| `GateOperationService.cs`, `GateOperationTransitions.cs`, `EntryCompletionService.cs` | Correlate entry attempts, record outcomes and materialize confirmed tickets | Reuse existing dispatch and transactional recovery |
| `TicketIssuanceService.cs`, `GateOperationNotifier.cs`, `TicketAddedNotification.cs`, `GateOperationRecoveryService.cs`, `GateAckSubscriber.cs` | Preserve ACK receipt time and produce printable results and gate-scoped notifications after commit | Recover the final result and correlate events safely |
| `PendingEntryRequest.cs`, `Ticket.cs`, `GateOperation.cs`, `ParkingHardwareEvent.cs` | Store entry, attempt, attachment and payment snapshots and issue with the reserved ID | Keep stable state across failed attempts and completion recovery |
| `ParkingWorkflowConfiguration.cs`, `NParkDBContext.cs`, `20261201143440_AddAcknowledgedEntryTicketIssuance*.cs`, `NParkDBContextModelSnapshot.cs` | Map entry requests and add durable constraints and guarded migration | Enforce reservations and preserve history on upgrade |
| `LprCaptureArchiveService.cs` | Skips reserved captures | Retain capture evidence through completion |
| `FinancialSettlementService.cs`, `TicketCollectionTransactionTicket.cs`, `TicketCollectionItemSource.cs`, `EntryPaymentSummary.cs` | Settle pre-issuance cash using the original source ID | Preserve settlement through issuance and prevent duplicate accounting |
| `GetUncollectedEnterTicketsQuery.cs`, `GetUncollectedEnterTicketsQueryHandler.cs`, the two removed query-local uncollected ticket specifications, `EntranceCashierTicketsReportResponse.cs`, `GetEntranceCashierTicketsReportQueryHandler.cs` | Include paid requests in entrance and cashier reporting and reuse settlement selection criteria | Keep failed or abandoned paid entries auditable and align unsettled totals with settlement |
| `SupervisorCollectionsReportResponse.cs`, `GetSupervisorCollectionsReportQueryHandler.cs`, `DashboardService.cs` | Include pre-issuance payments and deduplicate against issued rows | Keep supervisor totals and dashboard revenue accurate |
| `ErrorMessage.resx`, `ErrorMessage.ar.resx` | Localize entry errors | Show actionable English and Arabic messages |
| `AcknowledgedEntryIntegrationTests.cs`, `EntranceMqttIntegrationTests.cs`, `OvernightPenaltyIntegrationTests.cs`, `ParkingWorkflowIntegrationTests.cs`, `PricingWorkflowIntegrationTests.cs` | Exercise the new lifecycle and preserve pricing and exit regression assertions | Verify SQL concurrency, payment integrity, migrations and MQTT correlation |
| `ACK_BASED_TICKET_ISSUANCE.md`, `API_CONTRACT_CHANGES.md`, `FRONTEND_INTEGRATION.md`, `MQTT_GATE_PROTOCOL.md`, `DATABASE_MIGRATION.md`, `FINANCIAL_SETTLEMENT.md`, `TEST_RESULTS.md`, `CHANGED_FILES.md` | Record the backend workflow, rollout and verification | Support the separate Angular handoff and operational recovery |

## Pricing system separation

| File | Change | Reason |
| --- | --- | --- |
| [PricingSchemaController.cs](../NPark.Api/Controllers/PricingSchemaController.cs) | Applies the Create permission to dedicated Entrance creation | Protect the alternate pricing creation route |
| [AddParkingMembershipCommandHandler.cs](../NPark.Application/Feature/ParkingMembershipsManagement/Command/Add/AddParkingMembershipCommandHandler.cs) | Checks Subscription and calculates expiry before mutation | Reject incompatible plans without partial membership changes |
| [UpdateParkingMembershipCommandHandler.cs](../NPark.Application/Feature/ParkingMembershipsManagement/Command/Update/UpdateParkingMembershipCommandHandler.cs) | Checks Subscription and calculates expiry before mutation | Reject incompatible plans without partial membership changes |
| [UpdateParkingConfigurationCommand.cs](../NPark.Application/Feature/ParkingSystemConfigurationManagement/Command/Update/UpdateParkingConfigurationCommand.cs) | Retires the global tariff from the configuration flow | Allow Entrance and Exit configuration without a scheme |
| [UpdateParkingConfigurationCommandHandler.cs](../NPark.Application/Feature/ParkingSystemConfigurationManagement/Command/Update/UpdateParkingConfigurationCommandHandler.cs) | Retires the global tariff from the configuration flow | Allow Entrance and Exit configuration without a scheme |
| [UpdateParkingConfigurationCommandValidator.cs](../NPark.Application/Feature/ParkingSystemConfigurationManagement/Command/Update/UpdateParkingConfigurationCommandValidator.cs) | Retires the global tariff from the configuration flow | Allow Entrance and Exit configuration without a scheme |
| [GetSystemConfigurationQueryResponse.cs](../NPark.Application/Feature/ParkingSystemConfigurationManagement/Query/GetSystemConfiguration/GetSystemConfigurationQueryResponse.cs) | Retires the global tariff from the configuration flow | Allow Entrance and Exit configuration without a scheme |
| [AddPricingSchemaCommand.cs](../NPark.Application/Feature/PricingSchemaManagement/Command/Add/AddPricingSchemaCommand.cs) | Applies category-specific write contracts and validation | Reject incompatible or category-changing pricing requests |
| [AddPricingSchemaCommandHandler.cs](../NPark.Application/Feature/PricingSchemaManagement/Command/Add/AddPricingSchemaCommandHandler.cs) | Applies category-specific write contracts and validation | Reject incompatible or category-changing pricing requests |
| [AddPricingSchemaCommandValidation.cs](../NPark.Application/Feature/PricingSchemaManagement/Command/Add/AddPricingSchemaCommandValidation.cs) | Applies category-specific write contracts and validation | Reject incompatible or category-changing pricing requests |
| [AddOrderSchemaCommand.cs](../NPark.Application/Feature/PricingSchemaManagement/Command/AddOrderSchema/AddOrderSchemaCommand.cs) | Uses the existing transactional command abstraction | Roll back partial order replacements |
| [AddOrderSchemaCommandHandler.cs](../NPark.Application/Feature/PricingSchemaManagement/Command/AddOrderSchema/AddOrderSchemaCommandHandler.cs) | Locks and replaces the order within the transaction pipeline | Make validation and replacement atomic under concurrent writes |
| [AddOrderSchemaCommandValidation.cs](../NPark.Application/Feature/PricingSchemaManagement/Command/AddOrderSchema/AddOrderSchemaCommandValidation.cs) | Checks the requested positions and scheme IDs | Reject malformed orders before replacement |
| [CreateEnterPriceSchemaCommand.cs](../NPark.Application/Feature/PricingSchemaManagement/Command/CreateEnterPriceSchema/CreateEnterPriceSchemaCommand.cs) | Uses the Entrance category for creation, validation or response | Preserve the dedicated Entrance pricing contract |
| [CreateEnterPriceSchemaCommandHandler.cs](../NPark.Application/Feature/PricingSchemaManagement/Command/CreateEnterPriceSchema/CreateEnterPriceSchemaCommandHandler.cs) | Uses the Entrance category for creation, validation or response | Preserve the dedicated Entrance pricing contract |
| [CreateEnterPriceSchemaCommandValidator.cs](../NPark.Application/Feature/PricingSchemaManagement/Command/CreateEnterPriceSchema/CreateEnterPriceSchemaCommandValidator.cs) | Uses the Entrance category for creation, validation or response | Preserve the dedicated Entrance pricing contract |
| [EnterPriceSchemaByNameSpec.cs](../NPark.Application/Feature/PricingSchemaManagement/Command/CreateEnterPriceSchema/EnterPriceSchemaByNameSpec.cs) | Uses the Entrance category for creation, validation or response | Preserve the dedicated Entrance pricing contract |
| [UpdatePricingSchemaCommand.cs](../NPark.Application/Feature/PricingSchemaManagement/Command/Update/UpdatePricingSchemaCommand.cs) | Applies category-specific write contracts and validation | Reject incompatible or category-changing pricing requests |
| [UpdatePricingSchemaCommandHandler.cs](../NPark.Application/Feature/PricingSchemaManagement/Command/Update/UpdatePricingSchemaCommandHandler.cs) | Applies category-specific write contracts and validation | Reject incompatible or category-changing pricing requests |
| [UpdatePricingSchemaCommandValidator.cs](../NPark.Application/Feature/PricingSchemaManagement/Command/Update/UpdatePricingSchemaCommandValidator.cs) | Applies category-specific write contracts and validation | Reject incompatible or category-changing pricing requests |
| [PricingSchemeRules.cs](../NPark.Application/Feature/PricingSchemaManagement/PricingSchemeRules.cs) | Centralizes category, flag, amount and duration validation | Keep creation and update rules consistent |
| [GetAllPricingSchemaQuery.cs](../NPark.Application/Feature/PricingSchemaManagement/Query/GetAll/GetAllPricingSchemaQuery.cs) | Adds category filtering, stable ordering or the category response field | Return filtered pages and counts |
| [GetAllPricingSchemaQueryHandler.cs](../NPark.Application/Feature/PricingSchemaManagement/Query/GetAll/GetAllPricingSchemaQueryHandler.cs) | Adds category filtering, stable ordering or the category response field | Return filtered pages and counts |
| [GetAllPricingSchemaQueryResponse.cs](../NPark.Application/Feature/PricingSchemaManagement/Query/GetAll/GetAllPricingSchemaQueryResponse.cs) | Adds category filtering, stable ordering or the category response field | Return filtered pages and counts |
| [GetEnterPriceSchemasForSelectionQuery.cs](../NPark.Application/Feature/PricingSchemaManagement/Query/GetEnterPriceSchemasForSelection/GetEnterPriceSchemasForSelectionQuery.cs) | Uses or exposes the authoritative category for pricing selection | Keep selector options compatible with their workflow |
| [GetEnterPriceSchemasForSelectionSpec.cs](../NPark.Application/Feature/PricingSchemaManagement/Query/GetEnterPriceSchemasForSelection/GetEnterPriceSchemasForSelectionSpec.cs) | Uses or exposes the authoritative category for pricing selection | Keep selector options compatible with their workflow |
| [GetOrderSchemaQueryResponse.cs](../NPark.Application/Feature/PricingSchemaManagement/Query/GetOrderSchema/GetOrderSchemaQueryResponse.cs) | Exposes category on saved Exit Order items | Give pricing clients consistent order data |
| [GetPricingSchemaQueryResponse.cs](../NPark.Application/Feature/PricingSchemaManagement/Query/GetPricingSchema/GetPricingSchemaQueryResponse.cs) | Uses or exposes the authoritative category for pricing selection | Keep selector options compatible with their workflow |
| [GetRepeatedPricingSchemaQueryResponse.cs](../NPark.Application/Feature/PricingSchemaManagement/Query/GetRepeatedPricingSchema/GetRepeatedPricingSchemaQueryResponse.cs) | Uses or exposes the authoritative category for pricing selection | Keep selector options compatible with their workflow |
| [AddTicketCommandHandler.cs](../NPark.Application/Feature/TicketsManagement/Command/Add/AddTicketCommandHandler.cs) | Requires the selected scheme to be Entrance | Protect per-ticket base payment classification |
| [CalculateSalaryCommandHandler.cs](../NPark.Application/Feature/TicketsManagement/Command/CalculateSalary/CalculateSalaryCommandHandler.cs) | Validates and reads the complete ordered pricing configuration | Fail safely on incompatible data and preserve valid fees |
| [OrderPriceSchemaSpec.cs](../NPark.Application/Specifications/OrderPriceSchemaSpecification/OrderPriceSchemaSpec.cs) | Validates and reads the complete ordered pricing configuration | Fail safely on incompatible data and preserve valid fees |
| [ParkingMembershipByIdForUpdateSpec.cs](../NPark.Application/Specifications/ParkingMembershipSpecification/ParkingMembershipByIdForUpdateSpec.cs) | Loads the membership and its attachments without the old tariff | Read the selected tariff once during updates |
| [GetParkingSystemConfigurationSpecification.cs](../NPark.Application/Specifications/ParkingSystemConfigurationSpec/GetParkingSystemConfigurationSpecification.cs) | Retires the global tariff from the configuration flow | Allow Entrance and Exit configuration without a scheme |
| [GetAllPricingSchemaSpecification.cs](../NPark.Application/Specifications/PricingSchemaSpecification/GetAllPricingSchemaSpecification.cs) | Adds category filtering, stable ordering or the category response field | Return filtered pages and counts |
| [GetOrderSchemaSpecificaiton.cs](../NPark.Application/Specifications/PricingSchemaSpecification/GetOrderSchemaSpecificaiton.cs) | Exposes category on saved Exit Order items | Give pricing clients consistent order data |
| [GetPricingSchemaQuerySpecification.cs](../NPark.Application/Specifications/PricingSchemaSpecification/GetPricingSchemaQuerySpecification.cs) | Uses or exposes the authoritative category for pricing selection | Keep selector options compatible with their workflow |
| [GetRepeatedPricingSchemaSpecification.cs](../NPark.Application/Specifications/PricingSchemaSpecification/GetRepeatedPricingSchemaSpecification.cs) | Uses or exposes the authoritative category for pricing selection | Keep selector options compatible with their workflow |
| [OrderPricingSchema.cs](../NPark.Domain/Entities/OrderPricingSchema.cs) | Requires a valid Exit scheme and positive position | Protect the order domain relationship |
| [ParkingMemberships.cs](../NPark.Domain/Entities/ParkingMemberships.cs) | Requires a Subscription plan when assigning pricing | Protect the membership domain relationship |
| [ParkingSystemConfiguration.cs](../NPark.Domain/Entities/ParkingSystemConfiguration.cs) | Removes tariff selection and clears old references on update | Stop using the obsolete global tariff |
| [PricingScheme.cs](../NPark.Domain/Entities/PricingScheme.cs) | Adds category-specific factories, updates and pricing invariants | Keep classification immutable and legacy fields consistent |
| [PricingSchemeType.cs](../NPark.Domain/Enums/PricingSchemeType.cs) | Defines stable Entrance, Subscription and Exit values | Represent business purpose independently of PriceType |
| [ErrorMessage.ar.resx](../NPark.Domain/Resource/ErrorMessage.ar.resx) | Adds localized category and configuration errors | Return pricing failures using existing localization |
| [ErrorMessage.resx](../NPark.Domain/Resource/ErrorMessage.resx) | Adds localized category and configuration errors | Return pricing failures using existing localization |
| [OrderPricingSchemaConfiguration.cs](../NPark.Infrastructure/Configuration/OrderPricingSchemaConfiguration.cs) | Enforces unique positive order positions | Prevent inconsistent persisted Exit Order positions |
| [PricingSchemeConfiguration.cs](../NPark.Infrastructure/Configuration/PricingSchemeConfiguration.cs) | Maps, indexes and constrains PricingSchemeType and related fields | Enforce valid historical and new pricing rows |
| [20261201132947_SeparatePricingSchemeTypes.Designer.cs](../NPark.Infrastructure/Migrations/20261201132947_SeparatePricingSchemeTypes.Designer.cs) | Scaffolds and records the new EF model | Keep EF model and SQL migration history aligned |
| [20261201132947_SeparatePricingSchemeTypes.cs](../NPark.Infrastructure/Migrations/20261201132947_SeparatePricingSchemeTypes.cs) | Backfills safe classifications and guards conflicting rows | Keep EF model and SQL migration history aligned |
| [NParkDBContextModelSnapshot.cs](../NPark.Infrastructure/Migrations/NParkDBContextModelSnapshot.cs) | Scaffolds and records the new EF model | Keep EF model and SQL migration history aligned |
| [EntranceMqttIntegrationTests.cs](../NPark.Tests/EntranceMqttIntegrationTests.cs) | Seeds subscription pricing through the new domain API | Preserve subscriber-lock and MQTT entry regression coverage |
| [OvernightPenaltyIntegrationTests.cs](../NPark.Tests/OvernightPenaltyIntegrationTests.cs) | Uses a valid Subscription tariff in the existing fixture | Keep overnight and sanction regressions valid |
| [ParkingWorkflowIntegrationTests.cs](../NPark.Tests/ParkingWorkflowIntegrationTests.cs) | Uses typed tariffs and the tariff-free configuration API | Keep financial and gate workflow fixtures valid |
| [PricingSchemeDomainTests.cs](../NPark.Tests/PricingSchemeDomainTests.cs) | Tests factories, duration policy and category invariants | Guard domain methods directly |
| [PricingSchemeMigrationTests.cs](../NPark.Tests/PricingSchemeMigrationTests.cs) | Tests SQL Server backfill, conflicts, approvals and rollback | Verify preservation and idempotency on disposable databases |
| [PricingWorkflowIntegrationTests.cs](../NPark.Tests/PricingWorkflowIntegrationTests.cs) | Tests HTTP, membership, issuance, order replacement and configuration | Prove the rules work through application and HTTP entry points |
| [API_CONTRACT_CHANGES.md](../docs/API_CONTRACT_CHANGES.md) | Adds endpoints, examples, permissions and error codes | Give clients the exact pricing API contract |
| [CHANGED_FILES.md](../docs/CHANGED_FILES.md) | Lists pricing changes by file | Show scope and purpose for review |
| [DATABASE_MIGRATION.md](../docs/DATABASE_MIGRATION.md) | Adds backfill, approvals and rollback procedures | Prepare a reviewed schema transition |
| [FRONTEND_INTEGRATION.md](../docs/FRONTEND_INTEGRATION.md) | Adds Angular handoff and acceptance checks | Coordinate a future frontend task |
| [PRICING_SCHEME_TYPES_PREFLIGHT.sql](../docs/PRICING_SCHEME_TYPES_PREFLIGHT.sql) | Reports legacy tariff candidates and conflicting references | Let database operators review without modifying data |
| [PRICING_SYSTEM_SEPARATION.md](../docs/PRICING_SYSTEM_SEPARATION.md) | Records business rules and implementation | Document the release and concurrency strategy |
| [TEST_RESULTS.md](../docs/TEST_RESULTS.md) | Records the actual commands and outcomes | Make verification reproducible |

## Added

- `NPark.Api/Contracts/GateOperationHttp.cs` — API, gate authorization, configuration or SignalR
- `NPark.Application/Feature/TicketsManagement/Command/Add/PersistIssuedTicket.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Options/ParkingWorkflowOptions.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Services/FinancialSettlementService.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Services/GateOperationService.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Services/GateOperationTransitions.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Services/GatePacketCodec.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Services/OvernightPenaltyPolicy.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Services/ParkingBusinessClock.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Services/TicketArchiveService.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Services/TicketExitEligibilityService.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Services/TicketSanctionsSpec.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Services/WorkflowMessages.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Domain/Entities/GateOperation.cs` — Persistent domain state or localized workflow errors
- `NPark.Domain/Entities/OvernightPenaltyCoverage.cs` — Persistent domain state or localized workflow errors
- `NPark.Domain/Enums/TicketLifecycle.cs` — Persistent domain state or localized workflow errors
- `NPark.Infrastructure/Configuration/ParkingWorkflowConfiguration.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Infrastructure/Migrations/20261124122834_ParkingFinancialIntegrityV2.Designer.cs` — SQL Server schema, historical backfill or deployment script
- `NPark.Infrastructure/Migrations/20261124122834_ParkingFinancialIntegrityV2.cs` — SQL Server schema, historical backfill or deployment script
- `NPark.Infrastructure/NParkDesignTimeDbContextFactory.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Infrastructure/Services/Mqtt/GateAckSubscriber.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Infrastructure/Services/Mqtt/GateOperationRecoveryService.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Infrastructure/Services/TransactionCommitVerifier.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Tests/GateProtocolTests.cs` — Automated protocol, migration or workflow verification
- `NPark.Tests/LegacyMigrationTests.cs` — Automated protocol, migration or workflow verification
- `NPark.Tests/NPark.Tests.csproj` — Automated protocol, migration or workflow verification
- `NPark.Tests/ParkingWorkflowIntegrationTests.cs` — Automated protocol, migration or workflow verification
- `docs/API_CONTRACT_CHANGES.md` — Integration, release or verification documentation
- `docs/CHANGED_FILES.md` — Integration, release or verification documentation
- `docs/DATABASE_MIGRATION.md` — Integration, release or verification documentation
- `docs/FINANCIAL_SETTLEMENT.md` — Integration, release or verification documentation
- `docs/FRONTEND_INTEGRATION.md` — Integration, release or verification documentation
- `docs/MQTT_GATE_PROTOCOL.md` — Integration, release or verification documentation
- `docs/NPARK_FINANCIAL_INTEGRITY_V2.sql` — SQL Server schema, historical backfill or deployment script
- `docs/NPARK_FINANCIAL_INTEGRITY_V2_PREFLIGHT.sql` — SQL Server schema, historical backfill or deployment script
- `docs/NPARK_REFACTORING_V2.md` — Integration, release or verification documentation
- `docs/TEST_RESULTS.md` — Integration, release or verification documentation

## Modified

- `BuildingBlock.Api/ProblemDetailsMapping.cs` — Shared result, transaction, repository, cache or media behavior
- `BuildingBlock.Application/Abstraction/IMediatorCommandQuery.cs` — Shared result, transaction, repository, cache or media behavior
- `BuildingBlock.Application/Abstraction/Media/IMediaService.cs` — Shared result, transaction, repository, cache or media behavior
- `BuildingBlock.Application/Behaviors/CacheBehavior.cs` — Shared result, transaction, repository, cache or media behavior
- `BuildingBlock.Application/Behaviors/ExceptionMappingBehavior.cs` — Shared result, transaction, repository, cache or media behavior
- `BuildingBlock.Application/Behaviors/ResilienceBehavior.cs` — Shared result, transaction, repository, cache or media behavior
- `BuildingBlock.Application/Behaviors/TransactionBehavior.cs` — Shared result, transaction, repository, cache or media behavior
- `BuildingBlock.Domain/Results/Result.cs` — Shared result, transaction, repository, cache or media behavior
- `BuildingBlock.Infrastracture/Bootstrap/DependencyInjection.cs` — Shared result, transaction, repository, cache or media behavior
- `BuildingBlock.Infrastracture/Repositories/EfUnitOfWork.cs` — Shared result, transaction, repository, cache or media behavior
- `BuildingBlock.Infrastracture/Service/MediaService.cs` — Shared result, transaction, repository, cache or media behavior
- `NPark.Api/Contracts/OpenGateRequest.cs` — API, gate authorization, configuration or SignalR
- `NPark.Api/Controllers/GateController.cs` — API, gate authorization, configuration or SignalR
- `NPark.Api/Controllers/TicketController.cs` — API, gate authorization, configuration or SignalR
- `NPark.Api/RealTime/NotificationsHub.cs` — API, gate authorization, configuration or SignalR
- `NPark.Api/RealTime/RealtimeNotifier.cs` — API, gate authorization, configuration or SignalR
- `NPark.Api/appsettings.json` — API, gate authorization, configuration or SignalR
- `NPark.Application/Abstraction/IRealtimeNotificationClient.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Abstraction/IRealtimeNotifier.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Bootstrap/Bootstrap.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/GateManagement/Command/OpenGate/OpenGateCommand.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/GateManagement/Command/OpenGate/OpenGateCommandHandler.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/MqttNetworkManagement/MqttCaptureDetectedResponse.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/MqttNetworkManagement/ProcessMqttExitPacket/ProcessMqttExitPacketCommand.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/MqttNetworkManagement/ProcessMqttExitPacket/ProcessMqttExitPacketCommandHandler.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/Reports/Query/GetEntranceCashierTicketsReport/EntranceCashierTicketsReportResponse.cs` — Supervisor or operational reporting
- `NPark.Application/Feature/Reports/Query/GetEntranceCashierTicketsReport/GetEntranceCashierInsideTicketsSpec.cs` — Supervisor or operational reporting
- `NPark.Application/Feature/Reports/Query/GetEntranceCashierTicketsReport/GetEntranceCashierTicketsReportQueryHandler.cs` — Supervisor or operational reporting
- `NPark.Application/Feature/Reports/Query/GetSupervisorCollectionReport/GetSupervisorCollectionReportQuery.cs` — Supervisor or operational reporting
- `NPark.Application/Feature/Reports/Query/GetSupervisorCollectionReport/GetSupervisorCollectionReportQueryHandler.cs` — Supervisor or operational reporting
- `NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetActiveTicketCollectionsSpec.cs` — Supervisor or operational reporting
- `NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetArchivedTicketCollectionsSpec.cs` — Supervisor or operational reporting
- `NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetPendingExceedCollectionsSpec.cs` — Supervisor or operational reporting
- `NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetSupervisorCollectionsReportQueryHandler.cs` — Supervisor or operational reporting
- `NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/GetSupervisorExceedCollectionsSpec.cs` — Supervisor or operational reporting
- `NPark.Application/Feature/Reports/Query/GetSupervisorCollectionsReport/SupervisorCollectionsReportResponse.cs` — Supervisor or operational reporting
- `NPark.Application/Feature/TicketExceedTransactionsManagement/Command/CollectTicketExceedTransaction/CollectTicketExceedTransactionCommand.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketExceedTransactionsManagement/Command/CollectTicketExceedTransaction/CollectTicketExceedTransactionCommandHandler.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketExceedTransactionsManagement/Command/CollectTicketExceedTransaction/UncollectedTicketExceedTransactionsByGateSpec.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketExceedTransactionsManagement/Command/Create/CreateTicketExceedTransactionCommand.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketExceedTransactionsManagement/Command/Create/CreateTicketExceedTransactionCommandHandler.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketExceedTransactionsManagement/Command/Create/CreateTicketExceedTransactionCommandValidation.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketsManagement/Command/Add/AddTicketCommandHandler.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Command/Add/AddTicketCommandResponse.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Command/CalculateSalary/CalculateSalaryCommand.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketsManagement/Command/CalculateSalary/CalculateSalaryCommandHandler.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketsManagement/Command/CalculateSalary/CalculateSalaryCommandResponse.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketsManagement/Command/CalculateSalaryForSubscriber/CalculateSalaryForSubscriberCommandHandler.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketsManagement/Command/CollectDailyTicket/CollectDailyTicketCommandHandler.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketsManagement/Command/CollectDailyTicket/CollectDailyTicketResponse.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketsManagement/Command/CollectEnterTickets/CollectEnterTicketsCommand.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketsManagement/Command/CollectEnterTickets/CollectEnterTicketsCommandHandler.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketsManagement/Command/CollectEnterTickets/UncollectedArchivedEnterTicketsByGateSpec.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketsManagement/Command/CollectEnterTickets/UncollectedEnterTicketsByGateSpec.cs` — Payment, pricing or administrative settlement
- `NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/ColletByCachierCommand.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Command/ColletByCachier/ColletByCachierCommandHandler.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Command/ExitTicket/ExitTicketCommand.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Command/ExitTicket/ExitTicketCommandHandler.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Command/ScanQrCode/ScanQrCodeCommandHandler.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Command/ValidateExitByText/ValidateExitByTextCommand.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Command/ValidateExitByText/ValidateExitByTextCommandHandler.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Command/ValidateExitByText/ValidateExitByTextCommandResponse.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Query/GetEntryTicketForAdmin/GetEntryTicketForAdminQueryHandler.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Query/GetExitTicketForAdmin/GetExitTicketForAdminQueryHandler.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Query/GetExitTicketForAdmin/GetExitTicketForAdminQueryResponse.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Query/GetTicketForEntryGate/GetTicketForEntryGateQueryHandler.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Query/GetTicketForEntryGate/GetTicketForEntryGateQueryResponse.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Query/GetTicketForExitGate/GetTicketForExitGateQueryHandler.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Query/GetTicketInsidePark/GetTicketInsideParkQueryHandler.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Query/ValidateExitByVehicleNumber/ValidateExitByVehicleNumberQueryHandler.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Feature/TicketsManagement/Query/ValidateExitByVehicleNumber/ValidateExitByVehicleNumberQueryResponse.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Specifications/TicketSpecification/GetAllTicketsEntryForTodaySpecification.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Specifications/TicketSpecification/GetAllTicketsExitForTodaySpecification.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Specifications/TicketSpecification/GetTicketInsideParkSpecification.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Specifications/TicketSpecification/TicketsCreatedTodayForEntryGateSpec.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Application/Specifications/TicketSpecification/TicketsCreatedTodayForExitGateSpec.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Domain/Entities/Ticket.cs` — Persistent domain state or localized workflow errors
- `NPark.Domain/Entities/TicketArchive.cs` — Persistent domain state or localized workflow errors
- `NPark.Domain/Entities/TicketCollectionTransactionLine.cs` — Persistent domain state or localized workflow errors
- `NPark.Domain/Entities/TicketCollectionTransactionTicket.cs` — Persistent domain state or localized workflow errors
- `NPark.Domain/Entities/TicketExceedTransaction.cs` — Persistent domain state or localized workflow errors
- `NPark.Domain/Enums/TicketCollectionItemSource.cs` — Persistent domain state or localized workflow errors
- `NPark.Domain/Enums/TicketCollectionTransactionType.cs` — Persistent domain state or localized workflow errors
- `NPark.Domain/Resource/ErrorMessage.ar.resx` — Persistent domain state or localized workflow errors
- `NPark.Domain/Resource/ErrorMessage.resx` — Persistent domain state or localized workflow errors
- `NPark.Infrastructure/Bootstrap/Bootstrap.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Infrastructure/Configuration/TicketArchiveConfiguration.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Infrastructure/Configuration/TicketCollectionTransactionLineConfiguration.cs` — Payment, pricing or administrative settlement
- `NPark.Infrastructure/Configuration/TicketCollectionTransactionTicketConfiguration.cs` — Payment, pricing or administrative settlement
- `NPark.Infrastructure/Configuration/TicketConfiguration.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Infrastructure/Configuration/TicketExceedTransactionConfiguration.cs` — Payment, pricing or administrative settlement
- `NPark.Infrastructure/Migrations/NParkDBContextModelSnapshot.cs` — SQL Server schema, historical backfill or deployment script
- `NPark.Infrastructure/NParkDBContext.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Infrastructure/Services/DashboardService.cs` — Supervisor or operational reporting
- `NPark.Infrastructure/Services/Mqtt/MqttNetworkSubscriberService.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.Infrastructure/Services/MqttPublisher.cs` — Unified ticket lifecycle, gate correlation or recovery
- `NPark.sln` — Register the test project

## Removed

- `NPark.Application/DomaineEventHandler/ExitTicketDomainEventHandler.cs` — Replaced by the shared eligibility or acknowledged exit workflow
- `NPark.Application/Feature/TicketsManagement/Command/ExitTicketFromMqtt/ExitTicketFromMqttCommand/ExitTicketFromMqttCommand.cs` — Replaced by the shared eligibility or acknowledged exit workflow
- `NPark.Application/Feature/TicketsManagement/Command/ExitTicketFromMqtt/ExitTicketFromMqttCommand/ExitTicketFromMqttCommandHandler.cs` — Replaced by the shared eligibility or acknowledged exit workflow
- `NPark.Application/Feature/TicketsManagement/Command/ExitTicketFromMqtt/ExitTicketFromMqttCommand/ExitTicketFromMqttCommandValidator.cs` — Replaced by the shared eligibility or acknowledged exit workflow
- `NPark.Application/Feature/TicketsManagement/Query/ValidateExitByVehicleNumber/GetTodayTicketByVehicleNumberSpec.cs` — Replaced by the shared eligibility or acknowledged exit workflow
- `NPark.Domain/DomainEvent/ExitTicketDomainEvent.cs` — Replaced by the shared eligibility or acknowledged exit workflow

## Overnight penalty follow-up

### Added

- `NPark.Application/Services/SanctionCatalogSelection.cs`
- `NPark.Tests/OvernightPenaltyIntegrationTests.cs`

### Modified

- `BuildingBlock.Domain/Exceptions/ExceptionToErrorMapper.cs`
- `NPark.Api/appsettings.json`
- `NPark.Application/Bootstrap/Bootstrap.cs`
- `NPark.Application/Feature/TicketExceedTransactionsManagement/Command/Create/CreateTicketExceedTransactionCommand.cs`
- `NPark.Application/Feature/TicketExceedTransactionsManagement/Command/Create/CreateTicketExceedTransactionCommandHandler.cs`
- `NPark.Application/Feature/TicketExceedTransactionsManagement/Command/Create/CreateTicketExceedTransactionCommandValidation.cs`
- `NPark.Application/Feature/TicketsManagement/Command/CalculateSalary/CalculateSalaryCommandHandler.cs`
- `NPark.Application/Feature/TicketsManagement/Command/CalculateSalaryForSubscriber/CalculateSalaryForSubscriberCommand.cs`
- `NPark.Application/Feature/TicketsManagement/Command/CalculateSalaryForSubscriber/CalculateSalaryForSubscriberCommandHandler.cs`
- `NPark.Application/Feature/TicketsManagement/Command/ValidateExitByText/TicketByCardNumberSpecification.cs`
- `NPark.Application/Feature/TicketsManagement/Command/ValidateExitByText/ValidateExitByTextCommandHandler.cs`
- `NPark.Application/Options/ParkingWorkflowOptions.cs`
- `NPark.Application/Services/OvernightPenaltyPolicy.cs`
- `NPark.Application/Services/TicketExitEligibilityService.cs`
- `NPark.Domain/Entities/TicketExceedTransaction.cs`
- `NPark.Domain/Resource/ErrorMessage.ar.resx`
- `NPark.Domain/Resource/ErrorMessage.resx`
- `NPark.Infrastructure/Bootstrap/Bootstrap.cs`
- `NPark.Tests/ParkingWorkflowIntegrationTests.cs`
- `docs/API_CONTRACT_CHANGES.md`
- `docs/CHANGED_FILES.md`
- `docs/FINANCIAL_SETTLEMENT.md`
- `docs/FRONTEND_INTEGRATION.md`
- `docs/NPARK_REFACTORING_V2.md`
- `docs/TEST_RESULTS.md`

### Removed

The configured overnight sanction, policy mode, and obsolete eligibility reason were removed from the existing source and configuration files. This follow-up removed no files.

## NPARK-MQTT-001-002

Both repositories use `codex/mqtt-v111-entrance`. The backend starts from `a5ceb15b840180f8a55bd69652d185309dd8ca30`, and Angular starts from `3e78f72e6200a5a24ac3245a08d2dd6b4c65f2cc`.

### NPark backend

| Full path | Change | Purpose |
|---|---|---|
| `E:/NPark/ITC/NPark.Api/RealTime/RealtimeNotifier.cs` | Modified | Sends automatic TicketAdded events to the entrance gate's group. |
| `E:/NPark/ITC/NPark.Api/appsettings.json` | Modified | Defines LPR retention and disabled defaults for the new hardware features. |
| `E:/NPark/ITC/NPark.Application/Bootstrap/Bootstrap.cs` | Modified | Registers the shared subscriber and ticket services. |
| `E:/NPark/ITC/NPark.Application/Feature/LprSignalRManagement/Command/VehicleDetected/LprVehicleDetectedCommandHandler.cs` | Modified | Stores accepted captures, checks the camera source, and waits for Lock before notifying. |
| `E:/NPark/ITC/NPark.Application/Feature/TicketsManagement/Command/Add/AddTicketCommandHandler.cs` | Modified | Shares subscriber eligibility, visitor ticket construction, and ticket notifications. |
| `E:/NPark/ITC/NPark.Application/Feature/TicketsManagement/Command/Add/IssueAutomaticVisitorTicket.cs` | Added | Validates the event and creates the ticket and capture association in a serializable transaction. |
| `E:/NPark/ITC/NPark.Application/Options/EntranceIntegrationOptions.cs` | Added | Defines LPR, Lock, and automatic visitor options. |
| `E:/NPark/ITC/NPark.Application/Services/GateOperationService.cs` | Modified | Authorizes and correlates ticketless B2 and automatic B1 operations. |
| `E:/NPark/ITC/NPark.Application/Services/GatePacketCodec.cs` | Modified | Encodes B2 and selects the wire opcode by operation type. |
| `E:/NPark/ITC/NPark.Application/Services/ParkingBusinessClock.cs` | Modified | Safely converts an unambiguous firmware wall-clock timestamp. |
| `E:/NPark/ITC/NPark.Application/Services/ParkingEventPacketCodec.cs` | Added | Validates Schema 01 and 02 frames and encodes the storage ACK. |
| `E:/NPark/ITC/NPark.Application/Services/SubscriberEligibilityService.cs` | Added | Uses existing date and active-ticket rules for subscriber eligibility. |
| `E:/NPark/ITC/NPark.Application/Services/TicketIssuanceService.cs` | Added | Shares visitor initialization and TicketAdded notification construction. |
| `E:/NPark/ITC/NPark.Application/Shared/Dto/TicketAddedNotification.cs` | Modified | Adds the automatic issuance indicator. |
| `E:/NPark/ITC/NPark.Domain/Entities/GateOperation.cs` | Modified | Persists the automatic visitor operation marker. |
| `E:/NPark/ITC/NPark.Domain/Entities/LprCapture.cs` | Added | Models a received detection and guards its one-ticket association. |
| `E:/NPark/ITC/NPark.Domain/Entities/LprCaptureArchive.cs` | Added | Preserves the identity and history of an archived detection. |
| `E:/NPark/ITC/NPark.Domain/Entities/ParkingHardwareEvent.cs` | Added | Stores binary event identity, evidence, and durable progress. |
| `E:/NPark/ITC/NPark.Domain/Entities/Ticket.cs` | Modified | Assigns a visitor card while preserving the visitor's pricing and ticket state. |
| `E:/NPark/ITC/NPark.Domain/Enums/TicketLifecycle.cs` | Modified | Adds LockCardButton as persisted operation type 4. |
| `E:/NPark/ITC/NPark.Infrastructure/Bootstrap/Bootstrap.cs` | Modified | Validates options on startup and registers the archive and MQTT workers. |
| `E:/NPark/ITC/NPark.Infrastructure/Configuration/ParkingEntranceConfiguration.cs` | Added | Maps the entrance tables, indexes, and constraints. |
| `E:/NPark/ITC/NPark.Infrastructure/Migrations/20261125135033_AddLprAndParkingEventIntegration.cs` | Added | Creates the entrance tables and adds the visitor flag to GateOperations. |
| `E:/NPark/ITC/NPark.Infrastructure/Migrations/20261125135033_AddLprAndParkingEventIntegration.Designer.cs` | Added | Records the generated EF migration target model. |
| `E:/NPark/ITC/NPark.Infrastructure/Migrations/NParkDBContextModelSnapshot.cs` | Modified | Records the current EF model. |
| `E:/NPark/ITC/NPark.Infrastructure/NParkDBContext.cs` | Modified | Exposes the three new table sets. |
| `E:/NPark/ITC/NPark.Infrastructure/Options/MqttParkingEventsOptions.cs` | Added | Defines event subscription enablement and QoS settings. |
| `E:/NPark/ITC/NPark.Infrastructure/Services/Lpr/LprCaptureArchiveService.cs` | Added | Moves expired captures to the archive in bounded SQL transactions. |
| `E:/NPark/ITC/NPark.Infrastructure/Services/Mqtt/GateOperationRecoveryService.cs` | Modified | Applies feature and controller allowlists to pending automatic dispatch. |
| `E:/NPark/ITC/NPark.Infrastructure/Services/Mqtt/MqttParkingEventSubscriber.cs` | Added | Maintains the separate parking MQTT subscription and bounded binary intake. |
| `E:/NPark/ITC/NPark.Infrastructure/Services/Mqtt/ParkingEventProcessingService.cs` | Added | Recovers acknowledged events, authorizes B1, and records operation outcomes. |
| `E:/NPark/ITC/NPark.Infrastructure/Services/Mqtt/ParkingEventStorage.cs` | Added | Commits event data, checks replays, and publishes storage acknowledgments. |
| `E:/NPark/ITC/NPark.Tests/EntranceMqttIntegrationTests.cs` | Added | Exercises entrance processing with disposable SQL and MQTT simulation. |
| `E:/NPark/ITC/NPark.Tests/DatabaseStartupTests.cs` | Modified | Checks the full pending migration list on startup, cancellation, and disabled startup. |
| `E:/NPark/ITC/NPark.Tests/MqttGateIntegrationTests.cs` | Modified | Captures archive worker diagnostics in the SQL and MQTT fixture. |
| `E:/NPark/ITC/NPark.Tests/ParkingEventProtocolTests.cs` | Added | Verifies binary encoding and strict frame decoding. |
| `E:/NPark/ITC/NPark.Tests/ParkingWorkflowIntegrationTests.cs` | Modified | Supports entrance test configuration and records notification payloads. |
| `E:/NPark/ITC/docs/API_CONTRACT_CHANGES.md` | Modified | Documents additive HTTP and SignalR behavior. |
| `E:/NPark/ITC/docs/CHANGED_FILES.md` | Modified | Lists the changed files for both feature branches. |
| `E:/NPark/ITC/docs/FRONTEND_INTEGRATION.md` | Modified | Documents operation normalization and the passive ticket refresh. |
| `E:/NPark/ITC/docs/MQTT_GATE_PROTOCOL.md` | Modified | Documents wire frames, recovery, configuration, and deployment limits. |
| `E:/NPark/ITC/docs/TEST_RESULTS.md` | Modified | Records executed checks and outstanding verification. |

### NParkAngular

| Full path | Change | Purpose |
|---|---|---|
| `E:/NPark/Npark/NParkAngular/src/app/Domain/Gate/gate-operation.models.ts` | Modified | Normalizes LockCardButton, terminal status, and automatic entry metadata. |
| `E:/NPark/Npark/NParkAngular/src/app/Domain/Gate/gate-operation.models.spec.ts` | Added | Tests numeric and string Lock normalization and terminal SignalR behavior. |
| `E:/NPark/Npark/NParkAngular/src/app/Domain/OverView/dashboard-notifications.model.ts` | Modified | Models the automatic TicketAdded flag and ticket identity. |
| `E:/NPark/Npark/NParkAngular/src/app/Feature/Entry-Component/ticket-component.ts` | Modified | Refreshes same-gate automatic tickets without triggering a cashier action. |
