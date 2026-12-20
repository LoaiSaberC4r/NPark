# Dashboard V2 integration contract

NPARK-BE-DASHBOARD-04 · `codex/npark-be-dashboard-04` · 20 December 2026. The backend and Angular cutover must ship together. See the [legacy parity matrix](DASHBOARD_V2_PARITY.md), [implementation and release report](DASHBOARD_V2_REPORT.md), [migration guide](FRONTEND_INTEGRATION.md) and [run evidence](TEST_RESULTS.md). An overview is a snapshot. Only the server can authorize an entry.

## Access and protocol

Use bearer authentication. The 22 retained dashboard reads share `/api/Dashboard/v2/`. The finance explorer boundary also supports operational callers.

| Caller | Reads and scope |
|---|---|
| Admin | Admin role plus `ViewMembershipFinance` in the token and database for global Payments and EmployeeBalances. Dashboard, settlement explorer and dashboard details additionally require `GetTickets` and `ReadMembershipHistory`. Financial profiles also require `Read`. Enforce the destination's permission for configuration or plan lookup. |
| Gate supervisor | Current Supervisor role, valid token gate and operational `CollectTickets` grant for parking at that payment gate. Parking receipt lines are restricted to the collecting supervisor. `SettleMemberships` in token and database adds membership activity at that gate. |
| Office supervisor | Supervisor with `SettleMemberships` and **no gate claim** sees office membership fees and applicable settlements only. An invalid or removed gate cannot turn into office authority. |
| Cashier | No dashboard, profile or finance explorers. Continue the authorized gate balance widget and existing entry, exit and payment workflows. |

Explicit unauthorized gate or category requests can return 403. Filtering by a foreign source, cashier or settlement ID inside a scoped explorer cannot bypass its predicate. An empty authorized result reveals no foreign totals. Supervisor navigation omits administrative details. Reauthorize every target, including direct ID lookups. No claim in a descriptor grants access.

Dates, IDs and amounts use these conventions throughout.

- D means `from` and `to` are inclusive Cairo dates (`YYYY-MM-DD`), or supply both `fromUtc` and `toUtc` as ISO instants. Lower bounds are inclusive and upper instants exclusive. Send UTC with Z. Use one convention per request. A lone business date means one day. Section defaults are today. Entries, operations, all-ticket lists, payment and settlement explorers and History default to all dates. Ticket event views and Creation/Renewal default to today. A maximum of 366 inclusive business days applies, with hourly series limited to 31. Supported years start in 1901 and end in 9998.
- G means `granularity` is Auto, Hourly, Daily, Weekly or Monthly. Auto selects hourly for one day, daily for 2–31, weekly for 32–90 and monthly thereafter. Weeks start Monday. Edges are clipped. Cairo clock changes can produce 23 or 25 real hours. Previous periods use the preceding equal number of business dates for whole days and equal elapsed time for partial intervals.
- P means `pageNumber` starts at 1, `pageSize` defaults to 25 with a maximum of 100, `sortBy` uses the route's allowlist and `sortDirection` is Asc or Desc. Default order is descending except timeline. Identifiers break ties. Empty pages retain counts. Do not use page length as the total.
- F means D plus `paymentGateId`, `cashierId`, `supervisorId`, `paymentCategory` (Base, Sanction, Membership) and `customerType` (Visitor, Subscriber, Unknown), plus `missingCashier`, `missingPaymentGate` and `missingSupervisor`. Use true to select a null key and false for non-null. IDs are GUIDs. Amounts are decimal EGP, enum values are names, booleans are JSON booleans. Command IDs are decimal strings. Use a decimal-safe display library. Never calculate a financial total from a page.
- Unknown, repeated or incompatible fields, out-of-bounds paging, invalid dates or sort names return HTTP 400 ProblemDetails. 401 requires authentication. 403 means insufficient privileges. 404 applies to missing detail IDs. A valid empty list returns 200. Treat a failed section as unavailable. A new request should replace only its own section.

## Inventory

All 22 paths use the dashboard policy above. Fields marked partial are constrained by source evidence. Payload names in the table describe `DashboardResponse.data`, not additional wrappers. Paged responses carry `pagination` beside `data`.

| ID | GET path | Query | Data and limitations |
|---|---|---|---|
| 01 | overview | Live, ignores from/to | capacity, occupancy, tickets, operations. Physical occupancy and durable admission commitments |
| 02 | traffic/summary | D, gateId, customerType | issuedTickets, missingIssuanceTimes, confirmedEntries, completedExits, totalMovements, byCustomer, duration, comparison, insideBeforePeriod |
| 03 | finance/summary | F | revenue, paymentCohort, breakdown, settlementActivity, sanctions, membershipPayments, topCashier, topSupervisor, topSanctionSupervisor and all-date outstanding totals |
| 04 | memberships/summary | D | live.memberships, live.subscriberVehiclesInside, period.lifecycle, period.membershipRevenue, period.expirationEvents unavailable |
| 05 | gates/summary | D | Busiest gate, MQTT state and gates array including idle gates. Partial controller evidence |
| 06 | traffic/trends | D, G, gateId, customerType | granularity and points with counts and two drill-downs |
| 07 | traffic/heatmap | D, gateId, customerType, movementType All/Entry/Exit | hourly, weekdays, cells, peakEntryHour, peakExitHour, peakTotalHour, peakTrafficDay |
| 08 | occupancy/history | D, G | opening, closing, peak, average, points. Historical capacity statistics unavailable |
| 09 | finance/trends | F, G | granularity, points with values, payments, settlements, categories and comparison |
| 10 | memberships/analytics | D, G | breakdown by plan, lifecycle points, subscriberEntries, subscriberExits, subscribersInside, expirationTrend unavailable |
| 11 | tickets | P plus ticket filters below | Session array discriminated by recordType |
| 12 | entry-requests | D, P plus request filters | Entry request array |
| 13 | gate-operations | D, P plus operation filters | Operation array |
| 14 | memberships | P plus membership filters | Membership array or lifecycle event array |
| 15 | alerts | D, P sorted by occurredAtUtc | System alerts first, then dated exceptions. Active items are independent of D |
| 16 | activity | D, P sorted by occurredAtUtc | Timestamped event array |
| 17 | tickets/{ticketId} | GUID | ticket, hasCard, payments, operations, attachmentIds, captureIds |
| 18 | tickets/{ticketId}/timeline | P sorted by occurredAtUtc | Chronological event array across all attempts |
| 19 | entry-requests/{id} | GUID | Request with navigation to attempts, payments, gate and any issued ticket or membership |
| 20 | gate-operations/{id} | GUID | Operation with navigation to gate and available request/ticket |
| 21 | gates/{id} | D | Same as 05 with one matching gate |
| 22 | memberships/{id} | GUID | membership and vehiclesInside, plus paged history, payments, settlements and ticket links |

### Other resources

| Resource | GET path | Status and policy |
|---|---|---|
| Payments | /api/Finance/payments/explorer | Retained under FinanceAccess. F and P plus money filters |
| Settlements | /api/Finance/settlements/explorer | Retained under FinanceAccess. Receipt lines or grouped receipts |
| EmployeeBalances | /api/Finance/balances | Current all-date open groups or explicitly dated payment groups with current state |
| Employee | /api/User/{id}/financial-profile | Retained with expanded all-date totals, dashboard grants plus Read |
| Gate widget | /api/Finance/gate-outstanding-balance | Retained. Operational gate grant, live outstanding balance |
| Parking history | /api/Finance/settlements | Retained. Originating supervisor at original gate, modern parking batches |
| Receipt and recovery | /api/Finance/settlements/{id} and /api/Finance/settlements/by-request/{requestId} | Retained. Same supervisor and gate ownership, existing receipt body |
| ParkingConfiguration | /api/ParkingConfiguration/Get | Existing configuration permission |
| Plan | /api/PricingSchema/GetAll | Existing pricing permission. Use pricingSchemeId |
| Membership ledger | /api/ParkingMemberships/{id}/History and /api/ParkingMemberships/transactions | Existing ReadMembershipHistory and ViewMembershipFinance policies |
| Membership receipt | /api/ParkingMemberships/settlements/{id} | Existing membership settlement authority |
| Media | Authorized ticket and capture references only | Bounded IDs. No file paths, camera credentials or card numbers |

POST `/api/Finance/settlements/preview` and POST `/api/Finance/settlements` retain the parking supervisor selection, validation, expected total and idempotent confirmation contract. Membership settlement remains independent. See [command and receipt schemas](FINANCE_V2_HANDOVER.md).

| Removed GET | Replacement |
|---|---|
| `/api/Dashboard` | Load 01–10 and 15–16 by section, then navigate to 11–14 and 17–22 |
| `/api/Finance/payments` | Payments |
| `/api/Finance/unsettled` | Payments with `settlementStatus=Unsettled` |
| `/api/Finance/employees` | EmployeeBalances. For open payments confirmed in D, send view=Period, D and settlementStatus=Unsettled |

## Admission decisions

The admission scope is the gate's `ParkingSystemConfigurationId`. The supported installation has a single configuration. Manual visitors, subscribers, hardware events, fresh retries and pre-upgrade entry authorizations take the transaction-owned SQL lock `NPark:Entry:admission:{id}` before making a new commitment. The gate operation and related state commit together. A replay returns the existing outcome. Updating the singleton configuration takes the same lock. Shrinking it preserves occupants, payments and outstanding operations and blocks new admissions until a slot opens.

| Event | Capacity effect |
|---|---|
| Prepared request or payment only | No slot yet |
| Ticket-backed Entry operation Pending or Published | One durable reservation, including across restarts |
| Correlated successful hardware ACK | Move to Inside, even before ticket creation. Successor ticket keeps the same identity and count |
| Failed, TimedOut or Unknown | Release the reservation. Keep the payment and audit evidence. A fresh attempt needs a new capacity check |
| Successful exit ACK or completed software exit | Release occupied space. A failed exit leaves the occupant inside. Archiving preserves the original ticket ID |

Timeout and unknown outcomes cannot prove physical movement. Inspect GateTimedOut and GateUnknown alerts for the selected period and the underlying operation. Terminal commands are never retransmitted. Late ACKs do not change the business outcome. Existing logs are evidence where available. There is no new reconciliation requirement or sensor feed.

For new admissions, HTTP 409 ProblemDetails carries `errors[].code`. `ParkingFull` means all slots are committed. `EntryCapacityBusy` means lock acquisition failed. `EntryCapacityUnavailable` means capacity cannot be established. Missing configuration or null slots yield NotConfigured, nonpositive slots Invalid, multiple configurations or facility mismatch Unavailable. Earlier invalid gate or configuration checks can reject the request first. Hardware events record the failure without dispatch. Unavailable capacity produces null capacity-dependent metrics, `isCapacityConfigured=false` and a warning. **The provisional policy blocks new attempts in those cases. Operations must approve that policy before release.**

Example of `overview.data.capacity` when physical space remains but another entry has already reserved it.

```json
{
  "totalCapacity": 10, "vehiclesInside": 9, "reservedEntrySlots": 1,
  "occupiedAndReservedSlots": 10, "availablePhysicalSpaces": 1, "availableAdmissionSlots": 0,
  "occupancyPercentage": 90, "isCapacityConfigured": true, "isFull": true,
  "isOverCapacity": false, "overCapacityCount": 0, "capacityStatus": "Full"
}
```

## Response and routing

Dashboard, explorer, balance and profile responses use `DashboardResponse<T>`. Each section has its own `data` schema, plus `metadata`, typed `appliedFilters`, `navigation`, nullable `pagination`, nullable `totalAmount`, nullable `totals` and nullable `quality`. OpenAPI describes alternative data shapes for historical sessions, membership events, sanction tickets and receipt groups. Use the requested view to select the shape. The older command and receipt APIs keep their own contracts.

Metadata includes `generatedAtUtc`, `businessTimeZone`, `scope` (Live, Period, Mixed, AsOf or AllDates), `dateBasis`, `accessScope` (Global, Gate or Office), nullable `scopeGateId`, nullable `range` with fromUtc/toUtc, `dataStatus` (Complete, Partial or Unavailable), `warnings` and `legacyFallbackCount`. Snapshot membership, occupancy, current operation state and outstanding totals stay independent of period selection. AsOf uses appliedFilters.asOfUtc. AllDates includes eligible older evidence.

Use `navigation[key]` or the inline `drillDown`, `entryDrillDown`, `exitDrillDown`, `payments` or `settlements`. A DrillDown contains a resource enum, optional path ID, scope, dateBasis and typed filters. Only filters become query parameters. Drop null filters, URL-encode each value, reset pageNumber to 1 and retain the parent route and original appliedFilters for back navigation. Resolve IDs through the same authenticated HTTP client. Disable unavailable destinations. Resource mappings are Tickets → 11, EntryRequests → 12, GateOperations → 13, Memberships → 14, Ticket → 17, Timeline → 18, EntryRequest → 19, GateOperation → 20, Gate → 21, Membership → 22, Overview → 01, Gates → 05 and the other resources above. No Angular URL is encoded by the API.

For example, `GET /api/Dashboard/v2/tickets?view=Inside&pageSize=1` can return this abbreviated snapshot.

```json
{
  "metadata": {
    "generatedAtUtc": "2026-11-25T10:00:00Z",
    "businessTimeZone": "Africa/Cairo",
    "scope": "Live", "dateBasis": "State", "accessScope": "Global", "scopeGateId": null, "range": null, "dataStatus": "Complete",
    "warnings": [], "legacyFallbackCount": 0
  },
  "pagination": { "pageNumber": 1, "pageSize": 1, "totalItems": 2, "totalPages": 2 },
  "appliedFilters": { "view": "Inside", "pageNumber": 1, "pageSize": 1 },
  "data": [{
    "ticketId": "2bbf67dd-5608-4efa-91d0-f5d75d809238",
    "recordType": "PendingEntryRequest", "ticketCode": null,
    "entryRequestId": "c4198188-7665-401d-9739-575333b74136",
    "lifecycleStatus": "AwaitingIssuance",
    "drillDown": { "resource": "EntryRequest", "scope": "Live", "dateBasis": "State", "id": "c4198188-7665-401d-9739-575333b74136", "filters": {} }
  }],
  "navigation": {}, "totalAmount": null, "quality": null
}
```

For `GET /api/Dashboard/v2/finance/summary?from=2026-11-25` a payment may still be outstanding while a supervisor settles yesterday's payments. This excerpt shows the separate dates.

```json
{
  "data": {
    "baseRevenue": 15, "sanctionRevenue": 0, "membershipRevenue": 0,
    "totalConfirmedRevenue": 15, "transactionCount": 1,
    "paymentCohort": [{"state":"Unsettled","amount":15,"transactionCount":1}],
    "settlementActivity": {"amount":20,"settlementCount":1}
  },
  "navigation": {
    "baseRevenue": {"resource":"Payments","scope":"Period","dateBasis":"ConfirmedAtUtc","filters":{
      "paymentCategory":"Base","fromUtc":"2026-11-24T22:00:00Z","toUtc":"2026-11-25T22:00:00Z"
    }}
  }
}
```

## Explorer fields and joins

**Tickets.** `view` accepts All (issued ticket rows, default), Inside, Active, Unconfirmed, Issued, ConfirmedEntries, CompletedExits, Overnight, ExpiredExitValidity, LongStay, PendingExit and ExitAwaitingArchive. Only Issued, ConfirmedEntries and CompletedExits support D, weekday (Sunday through Saturday) and hourOfDay (0–23). For these three views gateId has a fixed role, entry for issuance and entry traffic, exit for completed exits. Other views require gateRole Entry/Exit/Payment with gateId. The optional `asOfUtc` belongs to Inside only. For current Inside, `enteredBeforeUtc` is a strict entry-time upper bound. It cannot accompany asOfUtc. Historical membership links require an original persisted request. Historical rows show the current storage type, entry evidence, occupancy and elapsed minutes as of that instant. Omit current financial filters there.

Other filters are ticketId, membershipId, customerType, cashierId, basePaymentStatus (Legacy, Unpaid, Paid, NoCharge), settlementStatus (Settled, Unsettled, Unresolved), minimumDurationMinutes inclusive, maximumDurationMinutes exclusive and search. Search accepts GUID, exact code, exact authorized card lookup and normalized plate substring. Sort by eventTime (default), durationMinutes or ticketId. Cashier, gateRole Payment and settlement filters on this list refer to the base payment. Use Payments for individual sanctions.

A Session has ticketId, recordType (Ticket, ArchivedTicket, PendingEntryRequest), ticketCode?, entryRequestId?, vehicleNumber?, customerType, membershipId?, entryGateId, exitGateId?, entryEmployeeId, exitEmployeeId?, entryOperationId?, exitOperationId?, startDate with Cairo offset, entryConfirmedAtUtc?, issuedAtUtc?, exitConfirmedAtUtc?, archivedAtUtc?, legacyEntry, legacyExit, validExitDate?, pricingMode? (Enter/Exit), basePrice, basePaymentStatus, basePaymentCashierId?, basePaymentGateId?, basePaymentConfirmedAtUtc?, confirmedBaseAmount, confirmedSanctionAmount, totalCustomerPayments, settlementStatus?, baseSettlementId?, lifecycleStatus, inside, durationMinutes? and drillDown. Legacy flags identify local time fallbacks. Lifecycle states are Archived, ExitAwaitingArchive, AwaitingIssuance, Unconfirmed, PendingExit and Inside. A reserved GUID on a pending row is not proof of issuance. Follow the row's drillDown. API 17 keeps the same ID after archive. Previews are capped at 10 each. Navigate by ticketId to payments, sanctions, settlements and operations for complete paged records.

**Entry requests.** Views are All, Pending, InProgress, AcknowledgedAwaitingIssuance, PaidUnissued, AttemptFailed and Issued. Use status Prepared/InProgress/Acknowledged/AttemptFailed/Issued, gateId, cashierId, customerType, ticketId, membershipId, paymentConfirmed, resourcesReserved and search (request/ticket ID, normalized vehicle or exact card). Date basis is createdAtUtc. Sort by createdAtUtc, completedAtUtc or baseAmount. A row returns id, ticketId, vehicleNumber?, membershipId?, gateId, userId, controllerId, status, pricingMode, pricingSchemeId?, baseAmount, paymentConfirmedAtUtc?, settledBy?, settlementId?, resourcesReserved, currentOperationId?, createdAtUtc, completedAtUtc? and lprCaptureId?. Use payment links for current settlement status after conversion. The request also links to its user, attempts, current operation and any known settlement. Operation details link back to the responsible user when recorded. Employee links require Read.

**Operations.** Filter by status Pending/Published/Acknowledged/Completed/Failed/TimedOut/Unknown, operationType Entry/Exit/Manual/LockCardButton, completionMode Hardware/Software, gateId, controllerId, ticketId, entryRequestId, userId, errorCode and resourcesReserved. Optional view is All, Pending, AwaitingPersistence, ReservedEntries, PendingExit, ExitAwaitingArchive, HardwareOutcomes or Latency. The two exit views select only the correlated operation for the matching active ticket. D supports dateBasis Created (default), Outcome, Acknowledged, Completed or Published. Sort by createdAtUtc or commandId. Rows expose id, commandId, operationType, completionMode, status, gateId, controllerId, ticketId?, entryRequestId?, userId?, errorCode?, ackStatusCode?, createdAtUtc, dispatchStartedAtUtc?, publishedAtUtc?, acknowledgedAtUtc?, completedAtUtc?, reservedControllerId?, reservedTicketId?, reconciledAtUtc?, reconciledBy?, retryCount, source?, ackLatencyMs? and durationSeconds?. The reservation fields represent current state. Historical release times are unavailable.

**Memberships.** Filter by membershipId, pricingSchemeId and search. Current record views are All, Active, Expired, Upcoming, ExpiringToday, ExpiringTomorrow, ExpiringWithin7Days or ExpiringWithin30Days. Search by name, normalized vehicle or exact card. Sort by endDate, name or createdAt. Rows have id, name, pricingSchemeId, plan, vehicleNumber, createdAt, endDate and status. Event views Creation, Renewal and History support D, name search and date sorting. Event rows have id, membershipId, action, pricingSchemeId, pricingSchemeName, performedAtUtc, performedByUserId, periodStart, endDate, paymentId? and amount?. Use the history ID to keep repeat renewals distinct.

**Money.** Filter by F, ticketId or membershipId, settlementId, sourceRecordId, settlementStatus, unattributed, office, parkingOnly, action Creation/Renewal or pricingSchemeId. Sort by date or amount. Payments also support ambiguous and undated (use undated=true without D). Settlement rows are always Settled and reference the actual receipt. A Money row has sourceRecordId, referenceId (ticket or membership), category, source? (PendingEntry, Ticket, Archive, Sanction, Membership), entryRequestId?, cashierId?, paymentGateId?, supervisorId?, settlementId?, settlementStatus, pricingMode?, confirmedAtUtc?, businessDate?, dateQuality, settledAtUtc?, amount, ambiguous, unattributed, office, customerType, action?, pricingSchemeId? and links to payment?, settlement?, related?, entryRequest?, cashier?, supervisor? and gate?. A base sourceRecordId is the reserved TicketId throughout the lifecycle. Always pair an ID with its category. The explorer's totalAmount sums all matching lines.

Settlements default to view=Lines. Use view=Receipts for settlementCount. This returns settlementId, settledAtUtc, supervisorId, lineCount, amount and drillDown. Totals and lineCount reflect the applied filters. Follow drillDown for the filtered lines, fullReceipt for all authorized lines, includedPayments for all surviving authorized payments in that receipt (includedPaymentCount and includedPaymentAmount) and supervisor for an authorized employee profile. A missing historical source can leave only immutable receipt evidence. On Tickets with view=ConfirmedEntries use missingIssuance=true to investigate missing issuance timestamps. Duration links use invalidDuration and legacyDuration to isolate missing, negative or fallback evidence.

**Events and alerts.** Events carry eventId, eventType, occurredAtUtc, entityType, entityId, gateId?, userId?, status?, evidence, amount?, currency? and drillDown. Event types include EntryRequestCreated, EntryConfirmed, TicketIssued, ExitConfirmed, TicketArchived, CustomerPaymentConfirmed, SanctionPaymentConfirmed, SupervisorSettlementCompleted, MembershipCreated, MembershipRenewed, GateFailed, GateTimedOut and GateUnknown. Timeline adds OperationCreated, ExitAttempt, CommandPublished, HardwareAcknowledged, ExitAcknowledged, SoftwareExitCompleted and ExitValidityRenewed when a confirmed penalty period exists. Event status is the current operation outcome where applicable. Timestamps are never inferred from the latest validity date. Alert fields are alertId, alertType, severity (Warning/Critical), title, reasonCode, occurredAtUtc?, detectedAtUtc, relatedEntityType, relatedEntityId?, classification (Historical/Current) and drillDown. Use reasonCode for localization and alertId for deduplication.

**Balances and profiles.** `balances` takes P with `sortBy=amount` (default) or `cashierId`, F, `view`, `settlementStatus`, `office`, `parkingOnly`, `action`, `pricingSchemeId`, `ambiguous` and `unattributed`. Date rules depend on the view below. Each row has cashierId?, paymentGateId?, baseCount, baseAmount, sanctionCount, sanctionAmount, membershipCount, membershipAmount, transactionCount, totalAmount and drillDown. pagination.totalItems counts groups. Each row adds cashierName?, gateNumber?, settledCount/Amount, unsettledCount/Amount and unresolvedCount/Amount. Its link preserves the view’s confirmation period and state, including explicit null keys. For example, `/api/Finance/payments/explorer?settlementStatus=Unsettled&missingCashier=true&missingPaymentGate=true&parkingOnly=true`. Financial profiles return id, name, roleId, role, transactionCount, confirmedRevenue, outstandingCount, outstandingAmount, settledAmount, unresolvedAmount and supervisorReceipts with individual links.

**Quality and conflicts.** For financial responses with quality, `undatedCount` and `undatedAmount` describe missing payment confirmation evidence, including excluded records across all dates with the same dimensions on dated customer reads. `ambiguousCount` and `ambiguousAmount` refer to the selected population. Preserve flags and warnings. Use `undated=true` without dates. Do not combine an ID with its missing flag set true, `office=true` with a gate or parking category, a ticket with a membership, or Unsettled with a settlement ID. Receipt views accept only settled evidence.

## Financial populations

Authorize the actor and apply all accepted filters before counting, grouping or paging. All monetary values are EGP. The calculations use `FinancialSources.Query` for customer payments and persisted parking and membership settlement evidence for receipts.

| Request | Time basis and result |
|---|---|
| Payments without view | Money[] by confirmedAtUtc. Omit D for all dates. A positive eligible undated record remains visible there |
| Payments with `paymentCategory=Sanction&view=SanctionTickets` | SanctionTicketRow[] grouped in SQL by original ticketId. Each has transactionCount, amount, lastConfirmedAtUtc?, payments and ticket?. Sort by latest date or summed amount then ticket ID. Omitting the category or mixing categories returns 400 |
| Balances with no view or `view=Current` | All-date outstanding only. Date parameters or a different settlementStatus return 400. Scope AllDates, basis State |
| Balances with `view=Period` | D required. Payments confirmed in D grouped by cashier and payment gate. Optional settlementStatus selects their state at read time. Scope Period, basis ConfirmedAtUtc |
| Settlements with `view=Lines` or omitted | Immutable Money[] by settledAtUtc, even if a source is gone |
| Settlements with `view=Receipts` | ReceiptRow[] grouped by settlementId. The filtered line count and amount are the targets of drillDown. The fullReceipt link removes line filters. includedPayments can be null when no payment can be resolved |

**FinancialTotals.** Payments, Balances, Settlements and financial profiles return `totals`. Fields are `transactionCount`, `totalAmount`, `groupCount?`, `isSettlementActivity`, `confirmedRevenue?`, `receiptAmount?` and six pairs named `baseCount/baseAmount`, `sanctionCount/sanctionAmount`, `membershipCount/membershipAmount`, `settledCount/settledAmount`, `unsettledCount/unsettledAmount` and `unresolvedCount/unresolvedAmount`. Each partition sums independently to transactionCount and totalAmount. Only receipt populations populate receiptAmount. They return null confirmedRevenue and all lines are settled. Grouped pages have `pagination.totalItems = totals.groupCount`. Other pages count lines. Empty later pages keep all aggregates, including the underlying transaction count.

**Time and attribution.** `pricingMode` is Enter, Exit or null. `dateQuality` is Confirmed or MissingConfirmation. Only confirmedAtUtc supplies a Cairo businessDate. Unattributed indicates missing employee or a parking payment without a payment gate. A membership without a gate is an office fee. Ambiguous flags contradictory financial evidence. A settlement line uses source and pricing mode captured on the receipt. Its payment link resolves a current authorized source by category, source ID, reference and settlement. Related opens the current ticket, archive by original ID, membership or available entry request. EntryRequest is independent of ticket availability. A missing source or entity can produce PaymentSourceUnavailable or RelatedEntityUnavailable. Supervisor rows omit administrative links. Financial IDs alone grant no detail access.

**Daily collection.** POST `/api/Ticket/CollectDailyTickets` still collects base payments at the authorized gate for its pricing mode. Confirmed payments use the current Cairo day. Only without a confirmation, eligible active records use local StartDate. Archived records use EndDate for exit pricing and StartDate otherwise. This fallback is internal to the command. Ambiguous rows block the batch with Ticket.DuplicateHistory. Older open payments remain available to scoped review and explicit preview. No source timestamp is backfilled. Modern preview and receipt item pricing and confirmation fields are preserved.

## KPI and navigation matrix

Use the returned descriptors for the specified resource. Paged resources use the global Admin policy above unless a different permission is listed. Sum and count refer to the whole filtered set in the response transaction. Every date filter applies to the source event indicated in the table.

### Admission, occupancy and traffic

| Source and key | Formula and evidence | Destination |
|---|---|---|
| 01 totalCapacity, isCapacityConfigured, capacityStatus | Exactly one positive ParkingSystemConfigurations.AllowedParkingSlots. Missing/null is NotConfigured, multiple configurations Unavailable. Unlimited has no supported meaning | ParkingConfiguration with Read |
| 01 vehiclesInside | Confirmed active Sessions plus correlated successful hardware entry ACKs awaiting issuance, excluding confirmed exits and archives | 11 Inside |
| 01 visitors, subscribers, unknown | Inside grouped by stored IsSubscriber or pending SubscriberId. No join to today's subscriber list | 11 Inside and customerType |
| 01 availablePhysicalSpaces, occupancyPercentage | max(capacity − inside, 0) and 100 × inside / capacity rounded to two places without a cap | 11 Inside and configuration |
| 01 reservedEntrySlots | Pending or Published ticket-backed Entry operations | 13 ReservedEntries |
| 01 occupiedAndReservedSlots | inside + reserved | .inside and .reserved links to 11 and 13 |
| 01 availableAdmissionSlots, isFull, isOverCapacity, overCapacityCount | max(capacity − combined, 0), combined ≥ capacity, combined > capacity, max(combined − capacity, 0). Status Available below 80% committed, NearlyFull from 80%, Full at capacity, OverCapacity above | 01 components and configuration |
| 01 activeTickets | Current Tickets rows, including tickets pending exit or confirmation | 11 Active |
| 01 overnightVehicles | Inside with entry before current business midnight | 11 Overnight |
| 01 expiredExitValidity | Inside and ValidExitDate earlier than current Cairo date | 11 ExpiredExitValidity |
| 01 longStayVehicles | Inside with elapsed minutes at least longStayMinutes | 11 LongStay |
| 01 unconfirmedTickets | Current ticket with no successful entry evidence | 11 Unconfirmed |
| 01 awaitingPersistence | Successful entry/exit ACK, operation still Acknowledged | 13 AwaitingPersistence |
| 01 pendingEntries, entriesAwaitingHardware | Prepared or InProgress requests, and InProgress subset | 12 Pending, InProgress |
| 01 entriesAwaitingCompletion | Acknowledged request whose current entry operation has status Acknowledged, code 0 and timestamp, no successor | 12 AcknowledgedAwaitingIssuance |
| 01 paidUnissuedEntries, failedEntries | Positive payment with confirmation and no issuance, or latest attempt failed | 12 PaidUnissued, AttemptFailed |
| 01 pendingExits, exitsAwaitingArchive | Active ticket with pending/published exit, or confirmed exit awaiting archive | 13 PendingExit or ExitAwaitingArchive. The same keys with `.tickets` open 11 |
| 02 insideBeforePeriod | Current Inside with entry before D, retaining entry gate and customer filters | 11 Inside with enteredBeforeUtc and gateRole=Entry when filtered |
| 02 issuedTickets | Issued requests with CompletedAtUtc in D linked to a live or archived ticket. Missing issuance evidence is flagged for entries seen in D | 11 Issued, entry gate |
| 02 confirmedEntries | EntryConfirmedAtUtc or successful correlated ACK in D | 11 ConfirmedEntries, entry gate |
| 02 completedExits | Archived sessions with physical ACK time or software confirmation time in D, independent of archival completion | 11 CompletedExits, exit gate |
| 02 totalMovements, byCustomer | Entries plus exits, also split by classification at entry | Both movement links with optional customerType |
| 01/02 duration | End minus entry in UTC minutes. Live uses now, completed uses confirmed exit. Count, arithmetic mean, median of center one or two, nearest-rank P90, max, invalidCount and legacyFallbackCount. Negative or absent samples excluded | 11 Inside or CompletedExits. Band links use [0,60), [60,240), [240,1440) and [1440,∞) minutes |
| 02/09 comparison | current, previous, current − previous and 100 × difference / previous. Null percentage for zero previous | Matching current and previous links |
| 06 points | Entries, exits and sum within clipped bucket timestamps | 11 both event views for returned UTC interval |
| 07 cells, hourly, weekdays, peaks | Sum movements by weekday/hour. Average divides by observed real hour occurrences, or observed dates for weekdays. MaximumSpecificHour is the highest single real-hour total. Partial hours count once. Fall-back hours count separately. Ties use first observation, peaks without activity are null | 11 movement links with weekday/hourOfDay or peak day boundaries. Only the selected direction has a link |
| 08 opening, closing, peak, average | Sessions present just before start, then entries minus exits at each event instant. Simultaneous changes grouped. Peak includes opening. Average integrates vehicle count over elapsed milliseconds. A current-day series stops at generatedAtUtc, future-only periods are Unavailable | 11 Inside with asOfUtc for opening, closing and peak. Use the interval's series for the average |
| 08 historicalCapacity, peakPercentage, minutesFull, minutesAboveWarning | Null because configuration changes have no authoritative effective-date series | None |

The session source gives an archive precedence over an active duplicate, and either successor precedence over the request. SQL Server converts legacy Cairo StartDate only for Legacy confirmation status, and uses local EndDate if archival evidence lacks an exit operation. These fields are estimates. Look for legacyEntry and legacyExit. Operation correlation uses ticket ID, type and outcome. Manual opens generate no traffic. A failed exit leaves occupancy intact. An ACK awaiting archive removes the vehicle from Inside before it contributes to completed traffic. Sensor counts, missing movement history and earlier membership IDs cannot be reconstructed. Alias-free zero activity means no qualifying recorded events. It does not establish that a controller was reachable.

### Financial reconciliation and membership

| Source and key | Formula and time basis | Destination |
|---|---|---|
| 03/09 totalConfirmedRevenue, transactionCount | Sum of three positive payment categories, count of lines. FinancialSources deduplicates pending, active and archived payment versions before filtering. Confirmation time in D | Payments with F |
| 03/09 baseRevenue, sanctionRevenue, membershipRevenue | Confirmed base by stable ticket ID, individual paid TicketExceedTransactions, positive MembershipTransactions | Payments with paymentCategory |
| 03 visitorRevenue, subscriberParkingRevenue | Visitor lines or subscriber parking lines excluding membership fees | Payments customerType, parkingOnly for subscriber parking |
| 03 newMembershipPayments, renewalPayments, officePayments | Fees with Creation or Renewal action, or membership fees without a gate | Payments action or office |
| 03 unattributedRevenue, ambiguousCount | Missing employee or missing non-office payment gate, and count of FinancialSources ambiguity flags. Dimensions overlap revenue | Payments unattributed or ambiguous |
| 03 paymentCohort | At read time divide D payments into Settled (receipt), Unsettled (open) or Unresolved (settled flag without receipt). Amounts and counts sum to the cohort including unresolved | Payments with settlementStatus |
| 03/09 settlementActivity.amount, settlementCount, settlements | Receipt-line sum and distinct settlement IDs by SettledAtUtc in D. Legacy parking receipts use business CollectedAt converted to UTC | Settlements, scope by supervisorId, cashierId, paymentCategory, paymentGateId or settlementId |
| 03 breakdown and settlementActivity.breakdown | Each of byCategory, byCustomer, byCashier, byPaymentGate, byOffice, bySupervisor, bySettlementState partitions its own parent into key, count and amount. A missing key is a distinct group | Inline drillDown to Payments or Settlements using the exact dimensions, including null-key filters |
| 03 excludedUndatedAllDates, excludedUndatedAmount | Same dimensions, missing confirmation timestamp, no date limit | Payments undated |
| 03 outstandingCount, outstandingAmount | All-date Unsettled payments for the same dimensions, independent of D | Payments Unsettled |
| 03 sanctions | Distinct original tickets, transaction count, revenue, revenue per ticket and per transaction. Zero denominators yield null. By-state rows carry counts and amounts | Payments SanctionTickets for tickets, Payments Sanction for lines, plus state-specific links |
| 03 membershipPayments | Creation and renewal payment counts, state amounts and counts. Lifecycle includes free changes separately | Payments by action or Membership and state |
| 03 topCashier | Customer payments by cashier in D | Payments with cashierId |
| 03 topSupervisor and topSanctionSupervisor | Receipt lines in D by supervisor, all categories or sanction only. Leaders rank by amount, count and ID and exclude missing IDs | Settlements with supervisorId and any category filter |
| 03 periodByCashier | Authorized cashier and payment-gate groups confirmed in D | EmployeeBalances view=Period with exact UTC bounds |
| 03 currentCashierBalances | All-date open payments grouped by employee and attributed gate with counts and amounts by category | EmployeeBalances, then Employee or Payments with cashierId and Unsettled |
| 09 points | Same revenue and settlement rules restricted to each bucket | Payments, category links and Settlements for UTC bounds |
| 04 live.memberships | Count ParkingMemberships records. Active when CreatedAt ≤ local now < EndDate. Expired when EndDate ≤ local now. Upcoming when CreatedAt is future | 14 All, Active, Expired, Upcoming |
| 04 ExpiringToday, ExpiringTomorrow, ExpiringWithin7Days, ExpiringWithin30Days | Active records with end on the named day or in the first 7/30 local dates including today. Windows are cumulative | 14 matching view |
| 04 period.lifecycle, 10 lifecycle | Creation and Renewal events in MembershipHistory by PerformedAtUtc. A free renewal counts and contributes no payment | 14 Creation or Renewal for D, bucket or pricingSchemeId |
| 04 period.membershipRevenue, 10 confirmedRevenue | MembershipTransactions by PaymentConfirmedAtUtc. Use the linked history plan snapshot for financial attribution | Payments with Membership category, action or pricingSchemeId |
| 10 breakdown | Configured Subscription pricing schemes including zero-count plans. Current active population uses current plan. Events use historical plan IDs | 14 Active, Creation, Renewal, and Payments by plan |
| 04/10 subscriberVehiclesInside, subscribersInside, subscriberEntries, subscriberExits | Inside now or traffic in D with the stored subscriber flag | 11 Inside, ConfirmedEntries, CompletedExits with Subscriber |
| 04/10 expirationEvents, expirationTrend | Null. Current EndDate is overwritten by renewals and is not an expiration event ledger | None |

Dated revenue excludes undated payment evidence. The finance summary reports `excludedUndatedAllDates` separately. Use the undated, all-date Payments explorer for investigation. Settlement activity uses immutable parking detail amounts and membership receipt lines. The customer payment gate is independent of entry and exit. Office fees have no gate. A paymentGateId filter excludes them and suppresses their navigation link. A supervisor filter on payments narrows the cohort to receipts associated with that supervisor, whereas on settlement activity it selects that supervisor's settlement lines. Historical flags can be incomplete. Ambiguity does not create additional revenue. Current balance totals may include older undated open items.

### Gate monitoring, exceptions and events

| Source and key | Evidence and time basis | Destination |
|---|---|---|
| 05/21 busiestGate | Highest combined entries and completed exits, tie by gate number then ID. Null for no movements | Two movement links, reconcile their sum |
| 05/21 revenue by category | Confirmations by payment gate and state. supervisors lists receipt activity in D for that gate and category | Payments state links and supervisor-specific Settlements links |
| 05/21 gateId, gateNumber, gateType, controllerId | ParkingGate, Entrance/Exit, canonical decimal ControlIp only. No camera IPs or controller credentials | Gate by ID, operations by gateId |
| 05/21 currentOperation, reservations, controllerReserved | Latest ticket/controller reservation and count now, including acknowledged tickets awaiting completion | 13 gateId and resourcesReserved |
| 05/21 mqttAckSubscriptionReady, controllerStatus, lastAckUtc, lastSuccessfulAckUtc | Runtime ACK subscriber readiness is broker evidence only. Latest correlated hardware ACK by current controller and latest successful code 0. Missing mapping Unavailable, old evidence Stale, otherwise Unknown | 05 and 13 ackEvidence or gate operations |
| 05/21 confirmedEntries, completedExits, revenue | Traffic by directional gate, payment amounts by payment gate and category | 11 event links or Payments by paymentGateId |
| 05/21 outcomes | Count by status in D. Outcome timestamp is completion then ACK then unreconciled terminal audit stamp. Omit undated outcomes. Pending/Published belong to live monitoring | 13 dateBasis Outcome, gateId, status |
| 05/21 hardware.successRate | Successful hardware ACKs in Acknowledged/Completed divided by successes plus Failed and TimedOut. Unknown is separate, software and pending excluded. Manual and lock commands count as operations | 13 HardwareOutcomes, same D |
| 05/21 latency | Count, mean and max milliseconds between dispatch and received nonnegative hardware ACK evidence, including rejection codes | 13 Latency, same D |
| 15 current alerts | Capacity anomalies, missing or ambiguous capacity, broker subscription down, unknown/stale controller evidence, delayed completion, overdue operations, expired validity, long stays, paid unissued and unresolved financial evidence | Supplied detail, payment, gates or configuration link |
| 15 historical alerts | Failed, timed out or unknown outcomes by D, repeated failures/timeouts in D by gate | 20 operation or 21 gate for that period |
| 16/18 activity | Reliable timestamped events, one base payment identity through storage transitions, settlement by receipt. Timeline settlement amount is the ticket portion | Supplied related record link |

Dashboard settings use the `Dashboard` configuration section. Proposed defaults requiring operational sign-off are LongStayMinutes 1440, StaleMinutes 60, CompletionDelaySeconds 30 and RepeatedFailures 3 per selected period. GateOperation.DispatchWaitTimeoutSeconds and AckTimeoutSeconds govern overdue alerts, using publication time then dispatch start. An overdue alert never advances a command. The model has no reliable controller online/offline protocol or arbitrary late-ACK log. Publishing a heartbeat cannot establish controller connectivity. A terminal timestamp may be absent after reconciliation. Audit stamps use the persistence clock.

## Synchronization and Angular handover

Connect with the authenticated JWT to `/hubs/notifications`. The server selects the group on connect and rechecks the eligible user IDs before sending. Do not call JoinGroup. Keep TicketAdded, TicketExited, GateOperationStatusChanged, ActiveTicketsChanged and GateBalanceChanged handlers intact. Add a DashboardInvalidated handler. A typical hint is shown below.

```json
{"eventId":"eef60266-47d1-4ee0-a59a-fc25ec10020e","occurredAtUtc":"2026-11-25T10:01:00Z","affectedSections":["Gates","Alerts"]}
```

| Source | Sections invalidated |
|---|---|
| Entry request, ticket, archive or sanction | Overview, Traffic, Gates, Alerts, Finance, CashierBalances, Memberships, Activity |
| Gate operation including ACK, failure, timeout and unknown | Gates, Overview, Alerts, Traffic, Memberships, Activity |
| Parking settlement batch or line | Finance, CashierBalances, Activity, Alerts plus changed source dependencies |
| Membership, history, fee or settlement | Memberships, Gates, Finance, CashierBalances, Activity, Alerts |
| Pricing scheme | Memberships |
| Parking configuration | Overview, Gates, Alerts |
| Gate mapping | Overview, Gates, Alerts, Finance, CashierBalances |
| ACK subscription connect/disconnect | Gates, Alerts |

These hints carry no amounts, identities or raw payloads. Successful saves are queued after commit, coalesced and sent by a background worker. Delivery is best effort within the process. No replay or durable cross-node feed exists. Reload visible sections on reconnect, login change, tab resume and periodic refresh. Refresh when dates or thresholds roll over even without a write. Mark inactive charts stale and reload on demand. Keep a request generation per section and filter signature, cancel older reads and discard late responses. Compare generatedAtUtc and current totalItems with the parent snapshot, showing a changed-data indicator where appropriate. Keep filters, paging and originating breadcrumb separately for each resource. A drill-down is a new snapshot. Never retry a business command from a read, notification, reconnect or alert.
