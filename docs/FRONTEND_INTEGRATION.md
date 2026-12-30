# Angular integration

## When the API is starting

Check anonymous `GET /health/ready` for business availability. A 200 with `status: Ready` means login, normal API calls and SignalR connections can proceed under their existing authorization rules. `GET /health/live` can return 200 throughout startup and after an initialization failure.

- On HTTP 503 with `reasonCode: DatabaseNotReady`, wait for the `Retry-After` interval in seconds (also `retryAfterSeconds`, default 5) before checking readiness again. The server retries connectivity independently. Keep the current session and avoid automatically replaying payment, ticket or gate commands.
- On HTTP 503 with `reasonCode: DatabaseInitializationFailed`, stop automatic polling and contact the operator. The server provides no retry estimate.

Business requests use [Problem Details](API_CONTRACT_CHANGES.md#database-startup-readiness) for these responses. No client change is required to trigger recovery.

## Locally printed Dispenser V2 tickets

- Keep all 26 uppercase hexadecimal characters. The printed ten-character reference can repeat across lanes. Never use it to reconstruct a QR.
- Send the text unchanged to `POST /api/Ticket/validate-exit-by-text`. For `POST /api/Ticket/ScanTicket`, hex-decode the text and Base64-encode all 13 bytes. For example, `000000016B020065016B2BAA33` becomes `AAAAAWsCAGUBayuqMw==`. Preserve Base64 case. Existing five-byte QR, card, subscriber and plate input remains supported.
- Handle `DispenserV2TicketNotSynchronized` from the text result, MQTT capture error or ScanTicket 409 ProblemDetails. Show “Ticket has not synchronized yet. Rescan after synchronization.” Keep payment, manual ticket creation and gate actions disabled for this result. Escalate a persistent failure to the site operator. Treat `TicketArchived` as closed.
- A V2 TicketAdded message can have no entry request ID. Refresh occupancy and active tickets. The controller has already printed and initiated entry. Do not print a new QR or request entrance opening. Use the server-provided QR image on sanctioned ticket reprints.
- Use existing exit eligibility, quotes, payment confirmation, sanction renewal, idempotency keys, and gate status handling. Keep the exit reader controller separate from the entrance controller encoded on the paper. A fresh exit attempt uses a fresh request ID.

See [API details](API_CONTRACT_CHANGES.md) and [installation requirements](DISPENSER_V2_INTEGRATION.md). This release contains no Angular changes.

## Entrance memberships and whole-drawer handover

NPARK-BE-MEMBERSHIP-05 supersedes earlier selected-payment instructions for migrated gates. The [API inventory](API_CONTRACT_CHANGES.md) includes complete fields, examples and recovery codes. The [rollout report](MEMBERSHIP_GATE_SETTLEMENT_REPORT.md) describes the release switch. Angular, printing and hardware implementation remain separate.

### Cashier workflow

1. Obtain a new login after permission seeding. Select the entrance with the current cashier session and use the resulting gate JWT. Require the matching membership permissions independently of administration and finance. A login-only token cannot perform these operations. Clear private data and reacquire the gate on 403.
2. Search with `GET /api/ParkingMemberships/GetAll`. Keep `cardNumber` a nullable string everywhere, including forms, scans and summaries. Render null as unassigned. Never parse it as a number. Keep `vehicleNumber` required. The public existence booleans do not prove identity or eligibility.
3. Select a Subscription leaf through `GET /api/PricingSchema/GetWithoudPagination`. Continue using multipart Add and JSON Renew with the exact quote. Omit card on a cardless purchase. Keep the accepted price, duration and Cairo expiration unmodified. Require explicit full payment for a positive plan. Preserve request ID, original actor and gate and the exact payload including ordered files until a receipt is recovered. Retry the same operation only. A cashier cannot use the global ledger for recovery.
4. PUT the full editable profile with a new card to assign or replace it. Omit the card to retain its value. No removal action exists. Refresh after 204. On duplicate UID or active identity conflict, resolve the conflicting record before retrying. Do not issue a gate operation, charge, renew or reprint as a side effect of editing.
5. For a cardless subscriber, send the unambiguous vehicle with `isSubscriber=true`. Submit both identifiers only when they match. Preserve the existing ACK, duplicate-entry and ticket recovery workflow. At exit use vehicle lookup and the ticket-based quote, sanctions and exit flow. Keep card-only controls unavailable when there is no card.

### Supervisor workflow for migrated gates

1. Show all-date gate totals, every employee, explicit base, sanction, creation and renewal amounts and counts, and review money. A nullable ticket ID is expected for a membership. Key details by category and source record ID. Detail filters never modify the preview.
2. Use the selected gate Supervisor JWT with both settlement permissions. POST `{}` to `/api/Finance/gate-settlements/preview`. Display the complete amount, employee contributions and blocking reasons. Disable confirmation for an empty drawer or review money. No amount editing, date range, category, employee or ID selection is available.
3. For one confirmed handover persist a fresh request UUID, original gate and supervisor, exact amount and opaque snapshot. POST only `requestId`, `expectedTotalAmount` and `snapshotToken` to `/api/Finance/gate-settlements`. Group by `gateSettlementId`. Show one supervisor receipt with all contributions and optional links to component receipts.
4. On timeout, reconnect or restart, GET `/api/Finance/gate-settlements/by-request/{requestId}` with the original supervisor and gate before deciding what happened. Recover the existing receipt or retry the identical command. A missing receipt can mean an in-flight transaction or wrong scope. Never assume failure from a zero balance. Never fall back to a partial writer. If a stale preview is rejected, fetch a new one and obtain explicit confirmation before starting a different operation.
5. Refresh balances and finance, history and dashboard pages after settlement and on refresh events. Duplicate refresh signals are safe. Restore the cashier session after handover. Preserve component lookup for historical receipts and use separate office membership settlement only with a gate-less Supervisor token.

Before enabling the backend guard, switch all clients at a migrated gate together. Test a prior-day payment, multiple cashiers, a mixed drawer over 100 items, review blocking, session replacement, a changed preview, a lost response and receipt recovery after restart. Verify office and other-gate isolation. Earlier selected-payment examples apply to compatibility mode only.

## Dashboard V2 and operational finance cutover

NPARK-BE-DASHBOARD-04 requires a coordinated Angular cutover. See the [field-by-field parity matrix](DASHBOARD_V2_PARITY.md). This handover covers `NileTronixRepositories/NParkAngular` main at `c8c8104219ca6839fbd96a30f52a5ea3dce02857`. Paths below are relative to `src/app`. Angular implementation, generated clients and browser acceptance are separate work. Use the [complete path and KPI matrix](DASHBOARD_V2.md) with the final OpenAPI document. No fallback call to an old endpoint will succeed.

### Consumer migration

| Old GET and consumer | Request change | Response and behavior |
|---|---|---|
| `/api/Dashboard` in `Services/OverView/overview-services.ts`, `Feature/overview-component/overview-component.ts` | Retire getDashboard and normalizeDashboard. Load `/api/Dashboard/v2/overview` on entry and refresh. Load traffic, finance, memberships and gates summaries for the period. Fetch trends, heatmap, occupancy history, analytics, alerts and activity independently as visible | Replace DashboardDto and DashboardApiResponse in `Domain/OverView/overview.model.ts` with section types. Keep existing non-dashboard operations separate. Display physical and reserved spaces independently. A section error affects that section only |
| Same GET in `Feature/Finance/financial-overview-reconciliation/financial-overview-reconciliation.ts` | Replace the comparison with `/api/Dashboard/v2/finance/summary?from=2026-11-25&to=2026-11-25` and identical payment dimensions | Reconcile totalConfirmedRevenue and transactionCount with Payments. Show paymentCohort separately from settlementActivity and current outstandingAmount. Require all dashboard privileges for this panel |
| `/api/Finance/payments` in `Services/Finance/finance.service.ts` and financial overview | Use `/api/Finance/payments/explorer`. Change employeeUserId → cashierId, gateId → paymentGateId and category → paymentCategory on queries | `Domain/finance/finance.models.ts` needs Money, quality and the new envelope. Remove flat FinancePage and page-sum assumptions for these reads |
| `/api/Finance/unsettled` in the same service, financial overview and `Feature/Finance/parking-settlement-panel/parking-settlement-panel.ts` | Set `settlementStatus=Unsettled` on Payments. For parking handover add `parkingOnly=true`. Omit all dates to include prior shifts | Use full result amount. Keep selection by category and sourceRecordId across pages. Disable ambiguous, unattributed or already settled items. Keep the server preview as the final authority |
| `/api/Finance/employees` in the same service and both panels | Use `/api/Finance/balances` for all-date outstanding. For a dated employee report, send `view=Period` and the explicit dates. Add `settlementStatus=Unsettled` to restrict the period cohort to currently open payments | Rows group cashierId and paymentGateId, including nulls. Use row.drillDown for matching items, totals.transactionCount and totals.totalAmount for all underlying payments and pagination.totalItems for group count |
| `Feature/Finance/supervisor-finance-v2-modal/supervisor-finance-v2-modal.ts` and the entry/exit hosts | Keep the isolated temporary supervisor token on every panel request, including paging, filters, drill-down and receipt recovery. Close and clear that scope when dismissed | Retain `HttpBackend` isolation. Never replace the cashier token, reuse an Admin snapshot or request dashboard data for the supervisor |

The cashier gate widget continues `GET /api/Finance/gate-outstanding-balance`. Keep `Services/Finance/finance-recovery.service.ts`, `Services/Membership/membership-finance.service.ts` and membership collection on their dedicated APIs. In compatibility mode only, keep the current POST bodies for supervisor preview and confirmation, including `employeeUserId`, payment keys, previewed expectedTotalAmount and requestId. Keep GET history, receipt by ID and by-request recovery. The explorer cannot establish whether a lost command response succeeded. See the [receipt workflow](FINANCE_V2_HANDOVER.md).

### Client data and access rules

- Use separate view models for payment lines, receipt groups, balance rows and preview items. Explorer response fields are `cashierId`, `paymentGateId`, `confirmedAtUtc`, `settledAtUtc` and `settlementStatus` (Settled, Unsettled or Unresolved). Rows keep `category`, `sourceRecordId`, `referenceId` and `amount`. Use nullable `pricingMode` and `businessDate`. Replace the legacyDate badge with `dateQuality === "MissingConfirmation"`. Render a missing timestamp as unavailable. Replace settled with the three-way settlementStatus. Format UTC evidence in Africa/Cairo. Keep CommandId as a string and EGP amounts decimal-safe.
- Preserve `metadata`, `appliedFilters`, `navigation`, `data`, `quality`, `pagination`, `totals` and `totalAmount`. Page numbers are one-based. Default size is 25, maximum 100. Use `pagination.totalItems` for the server count, including on empty later pages. Never present a page sum as an account total. Omit null query values and preserve intentional false values.
- Keep live cards independent of the date picker. Inclusive Cairo dates use `from` and `to`. One date selects one day. For chart buckets reuse the exact UTC pair, inclusive fromUtc and exclusive toUtc. Daily boundaries move with daylight saving. Do not attach dates to a live link, current balances or undated review. Dated revenue excludes missing confirmations. Surface quality counts and amounts, including excluded records. Settlement activity never adds revenue.
- Guard Dashboard with current Admin, ViewMembershipFinance, GetTickets and ReadMembershipHistory. Add Read for profiles. Admin payments and balances require ViewMembershipFinance. Scope supervisors by current CollectTickets parking grant and/or SettleMemberships grant. A gate-less authorized supervisor can see office fees only. Do not offer a client-selected scope override. Clear caches and selections on actor, gate or permission changes.

### Admin and Supervisor response contracts

Use string enums, UTC ISO timestamps, Cairo calendar dates and GUID strings. The server uses decimal EGP. The following TypeScript excerpts show the response shape for the replacements. Generate the individual filter and detail models from OpenAPI. `MoneyFilters`, `TicketFilters`, `OperationFilters`, `MembershipFilters` and `RequestFilters` have different allowed fields. The [resource inventory](DASHBOARD_V2.md#inventory) lists each route.

```typescript
type State = 'Settled' | 'Unsettled' | 'Unresolved'
type Category = 'Base' | 'Sanction' | 'Membership'
type Link = {
  resource: string
  id: string | null
  filters: Record<string, string | boolean | number | null>
  scope: 'Live' | 'AllDates' | 'Period' | 'AsOf'
  dateBasis: string
}
type Counts = {
  transactionCount: number
  totalAmount: number
  baseCount: number
  baseAmount: number
  sanctionCount: number
  sanctionAmount: number
  membershipCount: number
  membershipAmount: number
  settledCount: number
  settledAmount: number
  unsettledCount: number
  unsettledAmount: number
  unresolvedCount: number
  unresolvedAmount: number
}
type FinancialTotals = Counts & {
  groupCount: number | null
  isSettlementActivity: boolean
  confirmedRevenue: number | null
  receiptAmount: number | null
}
type Money = {
  category: Category
  source: 'PendingEntry' | 'Ticket' | 'Archive' | 'Sanction' | 'Membership' | null
  sourceRecordId: string
  referenceId: string
  amount: number
  pricingMode: 'Enter' | 'Exit' | null
  confirmedAtUtc: string | null
  businessDate: string | null
  dateQuality: 'Confirmed' | 'MissingConfirmation'
  settledAtUtc: string | null
  settlementStatus: State
  customerType: 'Visitor' | 'Subscriber' | 'Unknown'
  action: 'Creation' | 'Renewal' | null
  ambiguous: boolean
  unattributed: boolean
  office: boolean
} & Record<'cashierId' | 'supervisorId' | 'paymentGateId' | 'entryRequestId' |
           'settlementId' | 'pricingSchemeId', string | null>
  & Record<'payment' | 'related' | 'entryRequest' | 'cashier' | 'supervisor' |
           'gate' | 'settlement', Link | null>
type BalanceRow = Counts & {
  cashierId: string | null
  cashierName: string | null
  paymentGateId: string | null
  gateNumber: number | null
  drillDown: Link
}
type SanctionTicketRow = {
  ticketId: string
  transactionCount: number
  amount: number
  lastConfirmedAtUtc: string | null
  payments: Link
  ticket: Link | null
}
type ReceiptRow = {
  settlementId: string | null
  settledAtUtc: string | null
  supervisorId: string | null
  lineCount: number
  amount: number
  drillDown: Link
  supervisor: Link | null
  fullReceipt: Link
  includedPayments: Link | null
  includedPaymentCount: number
  includedPaymentAmount: number
}
type Explorer<T> = {
  metadata: DashboardMetadata
  appliedFilters: DashboardFilter
  data: T[]
  navigation: Record<string, Link>
  pagination: { pageNumber: number, pageSize: number, totalItems: number, totalPages: number }
  quality: FinancialQuality
  totals: FinancialTotals
  totalAmount: number
}
```

Use `Explorer<Money>` for payment transactions and receipt lines. Use `Explorer<SanctionTicketRow>`, `Explorer<BalanceRow>` or `Explorer<ReceiptRow>` according to the selected view. The general `DashboardResponse<T>` also supports nonpaged sections with nullable totals, quality and pagination. Empty pages can match more than one OpenAPI schema. Determine the model from the request.

**Admin dashboard.** Bind the date selector to D on traffic, finance, membership and gate summaries. Keep Overview live. For the old chartHours/chartIn/chartOut bindings use `traffic/trends?granularity=Hourly` and returned UTC intervals. For recentTickets use paged activity or tickets with the relevant event view. Preserve string IDs. Use `finance/summary.data.sanctions` for the two denominators. A category filter can make this section or membershipPayments null. A zero denominator produces a null mean. Use `membershipPayments` for paid counts and amounts by state, and `memberships/summary.data.period.lifecycle` for event count, paymentCount and revenue. A free event contributes no payment. TopCashier uses confirmation dates. TopSupervisor, TopSanctionSupervisor and per-gate supervisors use receipt dates. Use each leader’s drillDown.

**Supervisor panel.** Use `GET /api/Finance/balances?parkingOnly=true` on opening the parking handover. A dated tab can call `GET /api/Finance/balances?view=Period&from=2026-11-25&to=2026-11-25&parkingOnly=true`. This describes payments confirmed that day with today's settlement status. It cannot show the outstanding amount as of that midnight. Use current Unsettled rows for handover, include older eligible payments and send uncertain entries to review. An undated payment may still qualify for server preview. Leave the original preview's legacyDate field and receipt item pricingMode intact. Office membership users omit parkingOnly and never submit a parking selection.

**Reconciliation.** Compare the selected amount and count with `totals.totalAmount` and `totals.transactionCount` even on an empty later page. Group and distinct ticket counts are `pagination.totalItems`. Render cash and receipt totals in separate columns. When a receipt contains a missing historical source, `includedPayments` can be null. Compare it only against includedPaymentCount and includedPaymentAmount. Keep immutable receipt lines visible. Use the supplied null-key filters for missing cashier and payment gate.

### Drill-down routing

Resolve each descriptor by `resource` and optional `id` using the [resource map](DASHBOARD_V2.md#response-and-routing). Serialize only non-null `filters`, reset paging and store a return breadcrumb with parent filters, page and generation. Do not inherit parent dates when a descriptor drops them. Bind links to the authenticated client for that actor. Null or absent links stay disabled.

| Origin | Target example |
|---|---|
| Inside count, reservations and expired validity | `tickets?view=Inside`, `gate-operations?view=ReservedEntries`, `tickets?view=ExpiredExitValidity` under the dashboard prefix |
| Distinct sanction tickets | `/api/Finance/payments/explorer?paymentCategory=Sanction&view=SanctionTickets&from=2026-11-25&pageSize=25`. Follow row.payments to restrict the transaction list to that ticket |
| Sanction payments by state | `/api/Finance/payments/explorer?paymentCategory=Sanction&settlementStatus=Unresolved&from=2026-11-25`. Retain cashier, gate, customer and any other dimensions from the link |
| Arrival before selected period | `tickets?view=Inside&enteredBeforeUtc=2026-11-24T22:00:00Z`. For a specific gate add gateId and gateRole=Entry |
| Pending persistence | `gate-operations?view=AwaitingPersistence`. Use `entry-requests?view=AcknowledgedAwaitingIssuance` for requests still awaiting a ticket |
| Visitor entry or exit bucket | `tickets?view=ConfirmedEntries&customerType=Visitor&fromUtc=2026-11-24T22:00:00Z&toUtc=2026-11-25T22:00:00Z` or CompletedExits with its own interval |
| Missing payment gate or office | `/api/Finance/payments/explorer?missingPaymentGate=true&parkingOnly=true` for missing parking attribution, `?office=true&paymentCategory=Membership` for office fees |
| Settlement activity and balance | Use Settlements with `view=Receipts` for receipt count, Lines for transaction count. Use Payments with `settlementStatus=Unsettled&missingCashier=true` for open items without a cashier |
| Ticket, membership or pending session | Follow the actual Ticket or EntryRequest link. Preserve TicketId across archival. Open associated requests, operations, timeline, payments, membership or history only when supplied |
| Payment and receipt | Use payment to open the exact transaction, related for its ticket or membership and entryRequest for an associated request. Follow cashier, gate, supervisor or settlement only when provided. On a receipt use drillDown for matched lines, fullReceipt for authorized receipt lines, includedPayments for matching sources. Employee leads back to payments, balances and supervised lines |
| Gate or alert | Open the supplied gate or evidence detail. Use controllerId for operation evidence. Missing or stale ACK evidence is insufficient to show online/offline |

### Refresh, failures and acceptance

In `Services/OverView/dashboard-hub.service.ts` keep existing handlers and listen for `DashboardInvalidated` on `/hubs/notifications`. Coalesce affected sections, cancel stale reads and refresh authorized REST data on reconnect, resume and date rollover. A changed generatedAtUtc or total can reflect intervening writes. Offer a fresh parent snapshot. Never dispatch MQTT or replay a business command from a read or signal.

Render null as unavailable, show Partial warnings and legacy evidence, and distinguish a valid zero, no results, loading, expired session and an error. Correct invalid filters on 400 (Dashboard.InvalidFilter for explicit contract checks), reauthenticate on 401, clear restricted data on 403 and refresh missing detail on 404. On read 409 Common.Conflict allow a fresh read with the same filters. On entry 409 inspect `errors[].code`. Show no slots for ParkingFull, configuration intervention for EntryCapacityUnavailable and a busy state for EntryCapacityBusy. Refresh state before any explicit new attempt. Preserve paid request IDs. TimedOut or Unknown warrants investigation without an automatic gate retry.

Replace old HTTP mocks and model fixtures, including `finance-v2-api.spec.ts`, `finance-reconciliation-auth.spec.ts` and `parking-settlement-v2.spec.ts`. Exercise Admin, temporary gate supervisor, membership-only office, cashier denial, grant revocation, null groups, cross-page selection, replay recovery, period switching, reconnect and archive navigation before joint release. Drain stale browser builds and invalidate cached bundles at cutover.

## Exit page V2 · coordinated handover

For `/tickets/exit` use the [REST routes, DTOs, errors and JSON examples](API_CONTRACT_CHANGES.md#operational-authorization) together with this section. These instructions supersede previous exit submission guidance. Coordinate the API, Angular client, device sender and deployment settings. Older clients may fail to connect or try to act on a capture twice.

**Camera submission only.** The sender can POST `lprIp`, `vehicleNumber` and optional `externalCaptureId` to `/api/lpr-signalr/vehicle-detected` without a bearer token, device headers or a cashier session. Keep this route behind [restricted ingress](EXIT_BACKEND_REPORT.md#trusted-lpr-ingress). Do not add browser submission or expose it through a public frontend proxy. Angular continues to authenticate both hubs and user actions with the current JWT. The gate-scoped event payloads and exit modes are unchanged.

### PR 15 correction handover

For Angular reference `a2d0215c69242a941f7fc331232e9dabb640ac0e`, use the [capture and replay contract](API_CONTRACT_CHANGES.md#pr-15-capture-identity-and-fresh-attempts). The DTOs, event names and HTTP status rules are unchanged.

- **Backend mode.** Treat `lprExitProcessed` as read-only. Track `operation.operationId`, source, ticket, gate and decimal-string commandId. A new BackendAccepted capture can start another operation on the same ticket immediately after payment or terminal failure. Replace the previous terminal presentation only after verifying the new identity. Preserve the older attempt as history. OperationReused points at an existing operation. Never submit ExitTicket or Gate/open from this event.
- **Frontend mode.** Only a new `lprVehicleDetected` with FrontendAccepted, a matching gate and a new captureId may start assisted validation. A preceding Failed, TimedOut or Unknown operation does not block this. Deduplicate the exact capture and allow a fresh observation even within five seconds. Recheck eligibility and in-flight reservations. Use a fresh requestId for each new intentional exit and the identical saved requestId and body for any HTTP replay. A replay of a camera's external UUID emits no second action event.
- **Ordering and recovery.** Keep state by operationId. Ignore an older operation's late events for the current attempt, regardless of arrival order. If chronology is uncertain, refresh gate history and fetch each original ID. Use server timestamps and compare decimal command IDs without losing integer precision. Never create a command during reconnect, polling or recovery. Refresh both Active Tickets and the gate balance from the server on resync and after lifecycle changes as described below.
- **Risk.** Timeout and unknown delivery may follow physical movement. A fresh detection can cause a second movement. Keep the externalCaptureId stable on transport retries. Without it, a retry can look like a new observation. No timer should generate attempts.

### Authentication and events

Use the current gate-selection JWT for REST and both SignalR connections. Register handlers once before starting, supply a live `accessTokenFactory` and use HTTPS/WSS. Browser WebSocket and SSE transports can pass `access_token` on the hub path. Do not log full URLs or tokens. The server checks JWT expiry and database access. Anonymous negotiation fails with 401. A denied authenticated connection can be aborted during hub setup. There is no group selection method. Close both connections and clear sensitive state on logout, grant replacement, gate switch or loss of authorization. Recreate with a fresh grant. Reconnect with backoff, refetch authoritative reads and poll unresolved operations.

```ts
const connect = (path: string) => new HubConnectionBuilder()
  .withUrl(apiOrigin + path, { accessTokenFactory: () => session.currentGateToken() })
  .withAutomaticReconnect()
  .build()
const notifications = connect('/hubs/notifications')
const detections = connect('/hubs/lpr')
```

The server resolves the current gate audience from SQL for each send. Cashier groups include the login and occupancy IDs. Gate Supervisors and gate-authorized Admins use their own JWT and GetTickets. A dashboard connection additionally requires Admin and ViewMembershipFinance. It receives the two dashboard events below. A dashboard grant alone does not authorize the LPR hub. UUID and time values are JSON strings. `?` indicates nullable. Every event has one object argument except the two zero-argument refreshes.

| Hub | Event | Payload and audience |
|---|---|---|
| notifications | `GateOperationStatusChanged` | Gate only. Same [GateOperationResponse](API_CONTRACT_CHANGES.md#device-capture-and-operation-identity) as HTTP. Includes gateId, operationId, ticketId?, decimal-string commandId, source?, captureId?, completionMode, operationType, status and archive flags. |
| notifications | `TicketAdded` | Origin gate, plus dashboard for non-automatic entries. `{entryRequestId?:uuid,ticketId:uuid,gateId:uuid,startDate:time,price:number,isSubscriber:boolean,vehicleNumber?:string,gateNumber:string,isAutomatic:boolean}` |
| notifications | `TicketExited` | Exit gate and dashboard. `{ticketId:uuid,gateId:uuid,userId?:uuid,source?:string,exitDate:time,gateNumber:string}`. A device can have a null userId. |
| notifications | `GateBalanceChanged` | No arguments. Receiving gate only. |
| notifications | `ActiveTicketsChanged` | No arguments. Exit gate groups in the originating parking system. No ticket, plate or amounts in this refresh. |
| lpr | `lprVehicleDetected` | Origin gate only. Entrance or Frontend mode. [Capture response](API_CONTRACT_CHANGES.md#device-capture-and-operation-identity) with captureId, gateId, vehicleNumber, vehicleNumberKey, automationMode, disposition, duplicateOf?, ticketId?, reasonCode? and operation?. |
| lpr | `lprExitProcessed` | Origin exit gate only. Same capture response in Backend mode including business denials. Suppressed captures and external-ID replays emit neither capture event. |
| lpr | `mqttCaptureDetected` | Uniquely resolved controller gate. `{gateId?:uuid,deviceId:string,captureId:boolean,payloadHex:string,controllerIdFromPacket?:number,myDataHex:string,actualQrHex:string,qrString:string,operationId?:uuid,operationStatus?:string,ticketId?:uuid,isValidForExit:boolean,ticketExited:boolean,gateOpened:boolean,workflowSucceeded:boolean,openGateTopic?:string,openGatePayload?:string,errorCode?:string,errorMessage?:string}`. The legacy boolean captureId is unrelated to the LPR UUID. Treat as informational. |

### Angular implementation checklist

1. **EXIT-FE-001** After CheckGate, GET `/api/Gate/{gateId}/connection-info`. Require the selected ID, ExitCashier, GetTickets and numeric gateType 2 for cashier exit actions. Permit an authorized Supervisor with GetTickets at gateType 2 to view the read-only active list without a cashier grant. Keep payment, sanction, validation and exit actions restricted to their existing permissions. Guard entrance separately with 1. Clear cached gate data on 401 or 403. Block capture actions while effective mode is unavailable.
2. **EXIT-FE-002** Use the authenticated connections and expiry handling above. Keep temporary settlement credentials out of the cashier sessions and hubs.
3. **EXIT-FE-003** In ExitGateBalance GET `/api/Finance/gate-outstanding-balance`. Show gate and employee base/sanction counts and amounts, eligible, review, unattributed and all-date totals. Filter transaction pages by employeeUserId, pageNumber and pageSize. Reset page on filter changes.
4. **EXIT-FE-004** Use a gate-scoped Supervisor with CollectTickets for [Finance V2](FINANCE_V2_HANDOVER.md). POST `/api/Finance/settlements/preview` with employeeUserId and 1–100 eligible `{category,sourceRecordId}` keys. Sanction keys use the transaction ID. Confirm the identical selection at `/api/Finance/settlements` with expectedTotalAmount and a saved requestId. On uncertainty GET `/api/Finance/settlements/by-request/{requestId}` as the same Supervisor. Retry only the identical request. Restore cashier context.
5. **EXIT-FE-005** ActiveTicketsBlockComponent consumes GET `/api/Ticket/TicketsInsideParkV2`. Render the returned logical list and totals. A failed or unknown hardware attempt says nothing certain about physical location.
6. **EXIT-FE-006** Populate ActiveTicketDetailsComponent from the selected row. Show subscriber, entry, validity, calculated-price flag, base status, recorded and paid sanctions. Refresh eligibility before an action. Use the existing quote endpoints only for an intentional payment flow. No new search or details service.
7. **EXIT-FE-007** Send URL-encoded `searchText`, `pageNumber` starting at 1 and `pageSize` up to 100. Debounce search, cancel superseded requests and drop late responses from older filters, gates or grants. Send visitor and subscriber cards as strings, preserving leading zeros. Full or partial card search includes card-only visitors. Plate search still supports normalized substrings. Use the returned page and total counts unchanged.
8. **EXIT-FE-008** Frontend mode permits the existing validation flow on a fresh FrontendAccepted detection. Use GET `/api/Ticket/validate-exit-by-vehicle-number?vehicleNumber=...` with the URL-encoded comparison key. Use the display plate for rendering. Check gate and ticket before submitting one eligible exit. Manual QR/card/text uses POST `/api/Ticket/validate-exit-by-text`. Backend mode processes authenticated detections on the server. Never submit ExitTicket or Gate/open in response to a Backend event. Both modes retain authorized manual workflows.
9. **EXIT-FE-009** Track Backend operations even without a local request. Store the server operationId and source. Link the observed captureId separately from operation.captureId on reuse. Recover missed status via GET `/api/Gate/operations` and the specific operation route.
10. **EXIT-FE-010** Deduplicate by gate and captureId. Ignore duplicates, mismatched modes, old sessions and ambiguous matches. Neither repeat events nor reconnect authorize physical action. Never follow a ticket exit with a separate open.
11. **EXIT-FE-011** Before POST `/api/Ticket/ExitTicket` persist the original `{ticketId,requestId}` with scope. A newly created keyed operation uses that UUID as operationId. After uncertain delivery GET `/api/Gate/operations/{requestId}`. A 404 can precede commit. Replay the identical body under the original actor and gate if needed. Check gate, type, ticket, operation ID, source and command string. A different operation returned for an existing reservation or completed ticket is evidence of another attempt. Display it separately. Never substitute the latest history row for the submitted request.
12. **EXIT-FE-012** Isolate ticket, quote, payment, settlement and exit state by actor, gate, ticket and request. Only a valid 204 confirms CollectCashierV2 directly. On uncertainty POST `/api/Ticket/VerifyBasePayment` with the original ticketId and expectedBasePrice. Require the matching confirmed receipt before proceeding. A recovered payment still requires exit validation.
13. **EXIT-FE-013** POST `/api/TicketExceedTransaction/Create` with ticketId, sanctionIds, idempotencyKey, expectedAmount and expectedValidExitDate. Validate the successful receipt's transaction ID, ticket, gate, collector, sanction set, confirmed status, amount and validity. On missing or inconsistent data keep the outcome unresolved. Recover using the identical key and payload. Never collect twice. Revalidate after an overnight payment.
14. **EXIT-FE-014** Coalesce refreshes and discard out-of-order replies. Preserve an unresolved payment or exit until reconciled even if its ticket leaves the current page.

HTTP 202 covers Pending, Published and Acknowledged. Poll the original ID. Acknowledged can await archive recovery. Require HTTP 200 with matching Exit, Completed and archived=true for business completion. Failed, TimedOut and Unknown are terminal even on 200. A genuinely new Backend capture can independently authorize a fresh attempt. For a manual action, check the lane and use a new ID. `/retry` only retries eligible database completion. No terminal operation is retransmitted. There is no software fallback.

| Trigger | Balance GET | Active tickets GET |
|---|---|---|
| Entry confirmed | Only for a separate payment change | Yes |
| Base or sanction confirmation, verified recovery | Yes | Yes |
| Hardware exit ACK accepted | No | Yes |
| Archive committed | Yes | Yes |
| Supervisor settlement committed | Yes | No |
| Reconnect, gate selection or manual resync | Yes | Yes |

Refresh directly on the local successful response as well as on the corresponding events. Notifications are best effort and may be duplicated, reordered or missed. Periodically refresh while disconnected. Never add or subtract a balance locally.

## Entry page integration

These six items are a handover for separate frontend work after backend review. Use the [entry API contracts and examples](API_CONTRACT_CHANGES.md#entry-page-backend--entry-be-001-through-entry-be-006). Keep cashier and temporary Supervisor credentials separate. Do not persist display names, gate grants or financial detail in recovery logs.

### 1. Gate selection and session ownership

Send the login JWT with `POST /api/auth/CheckGate` and a JSON `gateId`. Replace the active JWT with the successful response. Reselecting the same gate preserves the original shift start. A new login selecting that gate supersedes the old grant. For 409 `Gate.UserAlreadyOccupiesAnotherGate`, show the returned gate number. The cashier can select that existing gate, then use its JWT with `POST /api/auth/Logout` and `{}` to release it before switching. A 204 from an obsolete token does not prove the gate was released. A pre-upgrade session needs same-gate selection first. After a 409 `Gate.ConcurrencyConflict`, reload current state before offering a selection. Cover simultaneous tabs, exit cashiers and stale logouts.

### 2. Occupied gate details

Continue reading `errors[0].code` on ProblemDetails responses. For 409 `Gate.Occupied`, use top-level `gateNumber`, `occupiedBy?.displayName` and `occupiedSinceUtc`. Format the UTC timestamp for Cairo. Use the localized error on its own if optional metadata is missing. Render names as text. Avoid fetching user profiles. Handle 409 `Gate.Assigned`, 403 `Gate.RoleMismatch` and 401 without showing cached occupant information. Clear stale details when the gate or identity changes.

### 3. Subscriber summary

Call `GET /api/ParkingMemberships/IsMemberShip?VehicleNumber=...` with the original URL-encoded value and the ticket generator's JWT. Keep `isExist` for classification. A nullable `summary` provides only name, card number, stored vehicle and end date. Preserve leading zeros. Unknown vehicles yield false. Existing, expired or ambiguous memberships can yield true. A missing summary must never cause a visitor fallback. Preserve automatic subscriber submission and surface eligibility errors. Discard late lookups for a superseded plate. Include Arabic letters, Arabic digits, ASCII case and Unicode space cases in acceptance tests.

### 4. Duplicate prevention and paid recovery

For 409 `VehicleAlreadyInsideParking` or `Subscriber.AlreadyInsidePark`, explain that the existing exit must complete. For `EntryResourceReserved`, check the existing request before attempting another entry. For `EntryPaidRequestPending`, keep the payment and recover by the returned `entryRequestId` if present. If the identifier is withheld, direct the operator to the original cashier and gate for recovery. Avoid collecting again, changing the subscriber flag or submitting a fresh payment. These rules apply to both pricing modes and all gates. Hardware events without a known plate remain card protected. Do not introduce a plate prompt into the hardware flow.

### 5. Recover a lost initial response

1. Generate a UUID before the first multipart POST. Save the `clientRequestId` with user and gate scope before sending. Preserve it across refresh. Save the returned `entryRequestId` once known.
2. If the first response is lost, call `GET /api/Ticket/EntryRequests/by-client-request/{clientRequestId}` under the original identity and gate. A GET needs no images or quote. For an immediate 404, retain the key and repeat the GET with bounded backoff. An in-flight commit, a missing request and an inaccessible request can look alike. Escalate continuing uncertainty to the operator. Do not create another UUID or charge on that basis.
3. Treat 200 GET and 200/202 POST bodies as the same status model. Keep `commandId` as a string. Poll the entry status while `InProgress` or `Acknowledged`. Acknowledgment can precede ticket persistence. Display payment separately from issuance. Print only after `ticketIssued` and avoid reprinting on every poll.
4. For `AttemptFailed`, show the reason and stored payment. A deliberate attempt uses `POST /api/Ticket/EntryRequests/{entryRequestId}/Attempts` only when `retryAllowed`. Assign a new `attemptRequestId` for that action and reuse it if the response is lost. The original ticket identity and payment survive. A transport replay of the original multipart POST still requires the same payload, quote, attachments and client UUID. Never call gate open as a recovery step.
5. Clear recovery context only once the operator has the definitive result. Test response loss, timeout, issued ticket recovery, a switched gate and a switched cashier. Keep automatic hardware requests on the existing entry-request-ID route.

### 6. Outstanding gate cash and cashier detail

Use `GET /api/Finance/gate-outstanding-balance` with the current entrance cashier JWT and `GetTickets`, or the temporary gate-scoped Supervisor JWT with `CollectTickets`. Omit `gateId` unless asserting the active gate. Existing `GetTicketForEntry` continues to supply the daily operational list.

- Display EGP `totalOutstandingAmount` and `totalPaymentCount` as the all-date gate totals. Show `settlementEligibleAmount` and `reviewAmount` separately. Keep an explicit unattributed category for a null employee. Never assign that bucket to the logged-in cashier.
- Render `employees[]` and use `employeeUserId` to fetch filtered details. Reset `pageNumber` to 1 on filter changes. Use `pageSize` from 1 through 100. Show `transactions.filteredOutstandingAmount` and `transactions.totalItems` for the current filter. Reading another page keeps the full gate and employee totals. Refetch the first page if settlement empties the current page.
- Key rows by the stable base `sourceRecordId`. `PendingEntry`, `Ticket` and `Archive` can represent the same payment over time. Show the recorded employee, payment gate, business date and nullable UTC confirmation time. Label ambiguous records for review. Hide unavailable fields. A reserved ticket ID in the cash view is insufficient for printing.
- Refresh on gate selection, confirmed payment including a paid failed attempt, successful Supervisor settlement, completion or archival, reconnect and manual refresh. Existing status notifications can trigger a refresh. GateBalanceChanged also triggers a read. Discard responses from an earlier gate, filter or session. On 403 clear financial data and confirm gate selection.
- The cashier has read access only. Keep preview and confirmation under the Supervisor JWT. Use the whole-drawer workflow above on migrated gates. Restore cashier context afterward and refresh both full and filtered amounts.

## NPARK-HPR-001 · Angular handover

Reviewed [NParkAngular at 6a288db](https://github.com/NileTronixRepositories/NParkAngular/tree/6a288db24652bf045dc60b474350200aee567e77/src/app) read-only. No Angular changes were made. The [route matrix and JSON examples](API_CONTRACT_CHANGES.md#route-matrix) describe the backend contract. Existing callers may keep requesting arrays by omitting `view`. New callers should request `view=tree` explicitly and keep separate return types. The old parsers expect arrays and may discard a tree.

### TypeScript contracts

```ts
type Id = string
type PricingType = 1 | 2 | 3
type Duration = 1 | 2 | 3
type Category = { id: Id, name: string, pricingSchemeType: PricingType, childrenCount: number }
type CreateCategory = Pick<Category, 'name' | 'pricingSchemeType'>
type RenameCategory = Pick<Category, 'id' | 'name'>
type CategoryEdit = { categoryId?: Id | null }
type Classification = { categoryId: Id | null, categoryName: string | null }
type Leaf<T extends PricingType> = { id: Id, name: string, pricingSchemeType: T }
type Entrance = Leaf<1> & { salary: number }
type Plan = Leaf<2> & { price: number, durationType: Duration, durationValue: number }
type Exit = Leaf<3> & { price: number, durationType: 2, totalHours: number, isRepeated: true }
type PricingTree<T extends Leaf<PricingType>> = {
  pricingSchemeType: T['pricingSchemeType']
  categories: Array<{ id: Id, name: string, children: T[] }>
  standaloneSchemes: T[]
}
type CreateEntrance = Pick<Entrance, 'name' | 'salary'> & CategoryEdit
type EntranceCreated = Entrance & Classification & { isEnterPriceSchema: true }
type PricingRow = Leaf<PricingType> & Classification & {
  price: number, isEnterPriceSchema: boolean, isRepeated: boolean,
  durationType: Duration, totalDays: number | null, totalHours: number | null,
  startTime: string | null, endTime: string | null
}
type OrderRow = Exit & Classification & { count: number }
type OrderRequest = { orderSchema: Array<{ pricingSchemaId: Id, count: number }> }
type CurrentPlan = {
  pricingSchemeId: Id, pricingSchemeName: string,
  pricingCategoryId: Id | null, pricingCategoryName: string | null
}
type PricingFilters = { pricingSchemeType?: PricingType, categoryId?: Id, standaloneOnly?: boolean }

function indexLeaves<T extends Leaf<PricingType>>(tree: PricingTree<T>) {
  const leaves = [...tree.standaloneSchemes, ...tree.categories.flatMap(c => c.children)]
  const byId = new Map<Id, T>()
  for (const leaf of leaves) {
    if (!leaf.id || leaf.pricingSchemeType !== tree.pricingSchemeType || byId.has(leaf.id))
      throw new Error('Invalid pricing selection')
    byId.set(leaf.id, leaf)
  }
  return { leaves, byId }
}
```

Build the map once per successful load. Render `standaloneSchemes` directly and each category as an expand button with `aria-expanded`. Toggle local state keyed by category ID. Every expansion uses the existing `children` array. Only leaves emit selection events. Use IDs for tracking and reconciliation because two groups may both contain “Monthly”. Display the group alongside ambiguous names.

While loading, disable new confirmations. Distinguish an empty map from a failed request. Show a retry action for failures and a no-available-plans message for an empty map. On refresh, clear a missing selection. Reconfirm changed terms before any new purchase. Keep a previously submitted request snapshot for recovery. On 401 renew authentication, on 403 hide the denied action, on 404 refresh stale data, on 409 reread current state, and on 422 show localized `errors[]` details. Never automatically replay a financial request with different terms.

### Management

- In `pricing-scheme.models.ts` keep the existing enum and type normalization. Extend `subscription-type.models.ts` with category DTOs, `Classification` on rows/Entrance results and `CategoryEdit` on each existing write DTO.
- In `subscription-type.ts` add `/api/PricingSchemeCategory` operations for GET GetAll with optional numeric type, POST Add, PUT Update and DELETE Delete with `Id`. They require Read, Create, Update and Delete respectively. List includes empty categories. Disable type editing and explain a nonempty delete conflict. Refresh counts after a move. In `Altaeriffa-component.ts` offer only same-type categories plus a standalone choice.
- Keep paged `/api/PricingSchema/GetAll`. Reset to page 1 when changing filters. Send either `categoryId` or `standaloneOnly=true`. Extend the explicit row and creation normalizers to retain both metadata fields. Forward category edits through every payload builder, including the Entrance and Exit branches and Subscription cleanup. Omit untouched keys. Use `...(edit.categoryId === undefined ? {} : { categoryId: edit.categoryId })` so explicit null clears an assignment. Use `salary` for Entrance creation and `price` for updates.
- Existing `registration-model.ts` and `membership-finance.models.ts` can keep the financial DTOs. Extend current membership rows with `CurrentPlan`. Do not copy it into historical receipts or transaction models.

### Operational workflows

1. **Cashier.** Add a typed call in `registrationservice.ts` for `GET /api/PricingSchema/enter-price-schema-for-selection?view=tree`. In `ticket-component.ts` retain `selectedPricingSchemaId` and resolve the selected leaf through `byId`. In `issue-ticket-block-component.ts` and `issue-ticket-block-component.html` render grouped controls and show `salary`. Pass only the leaf ID and confirmed base price through the existing `tickets-services.ts` multipart `PricingSchemaId` and `ExpectedBasePrice` fields to `POST /api/Ticket/AddTicketV2`. Preserve the locked payload and `ClientRequestId` on retries, payment confirmation, hardware ACK and pending-entry recovery. Subscriber/LPR and exit-priced entry still omit visitor price fields. No administrative category call is needed.
2. **Registration.** Load `GET /api/PricingSchema/GetWithoudPagination?view=tree` once through `registrationservice.ts`. Validate every plan as before, including finite price and positive duration. Bind `registration-component.ts` and its template to leaf IDs. The form key `pricingSchemaId` resolves to `pricingSchemeId` in `POST /api/ParkingMemberships/Add`. Preserve `membership-purchase.ts` and send the confirmed `requestId`, `expectedAmount`, `expectedDurationType`, `expectedDurationValue` and `paymentConfirmed`. One calendar year has value 1. Profile-only edits keep their existing behavior.
3. **Renewal.** Give `membership-renew-modal.component.ts` the same plan tree and local index. Preselect the current `pricingSchemeId` when still available. Keep the price, duration and expiration checks and send the purchase fields plus the current unzoned Cairo `expectedEndDate` to `POST /api/ParkingMemberships/{id}/Renew`. Keep the original request ID and exact payload for an uncertain result. Start a new request only for a newly confirmed operation.
4. **Exit setup.** In `visitor-services.ts` request `GET /api/PricingSchema/GetRepeated?view=tree` and preserve eligibility checks. In `visitor-component.ts` use the tree for adding leaves. Load the saved sequence independently via flat `GET /api/PricingSchema/GetOrder` and preserve nullable category labels in the normalizer. Save one `OrderRequest` to `POST /api/PricingSchema/AddOrder` with distinct positive counts. Keep all positions across categories and refresh after conflicts. A category is never an order item.
5. **Current display.** Use `pricingCategoryName` and `pricingSchemeName` in the registration list, `overview.model.ts`, `overview-services.ts` and `overview-component.ts` / `overview-component.html`. Null category means standalone. The active, inactive and expiring lists reflect current classification. Show original snapshot names in history, receipts and settlement screens. See the [report authorization finding](API_CONTRACT_CHANGES.md#route-matrix).

## Parking payments and settlement V2

The selected settlement guidance in this section applies only to legacy compatibility mode.

Use the [complete Finance V2 handover](FINANCE_V2_HANDOVER.md) for the new routes, roles, request and response types, money and date formats, recovery state machine and required UI tests. Legacy clients can continue posting separate daily and sanction requests until gate cutover. Preserve their independently confirmed amounts and IDs. Migrate the entire gate to the unified workflow together. Activate the strict customer amount routes only after the client can retain and resend the confirmed quote.

### Rollout checks for Angular

1. Ship the [base payment recovery flow](FINANCE_V2_HANDOVER.md#base-payment-recovery) with the updated API. Save the exact ticket and original amount under the current cashier and gate before sending payment. Treat a lost response as unknown. After refresh or exit, use `POST /api/Ticket/VerifyBasePayment`. A matching 200 resolves the attempt once. All other states keep automatic recharging disabled.
2. Keep `AddTicket` and `CollectCashier` for existing clients during the rollout. Enable `AddTicketV2` and `CollectCashierV2` when the UI can preserve the initial quote, handle a changed tariff, distinguish free tickets and recover without another charge. For an unissued ticket use entry-request status and the original client request identity. Use the original idempotency key and expected terms for sanction replay.
3. Restrict global overview and ticket-report navigation to authorized admins. Display payment date and settlement date separately. Use `/api/Finance/payments/explorer?settlementStatus=Unsettled` for funds, including previous days. Traffic overviews cannot establish cash outstanding. Flag `ambiguous` payments for reconciliation, even when positive. Keep them out of selections.
4. Switch each supervisor workflow to preview and confirmation as a unit. Test both directions of legacy/V2 contention, retain both old response IDs during cutover, and keep membership submission independent. Run the [frontend release tests](FINANCE_V2_HANDOVER.md#frontend-release-tests) before enabling the new screens.

## Membership payments and settlement

The [route and permission matrix](API_CONTRACT_CHANGES.md#membership-lifecycle-and-finance) covers the backend release. These instructions replace earlier membership edit guidance. All paths are relative to the API host. Use a fresh bearer token with the appropriate claims. Send JSON with camel-case names and monetary amounts as decimal numbers. Preserve UUIDs as strings. The Angular repository has no changes in this release.

### Purchase, profile and renewal

1. Load `GET /api/PricingSchema/GetWithoudPagination`. Each item has `id`, `name`, `pricingSchemeType` (2 for Subscription), `price`, `durationType` and `durationValue`. Units are 1 for days, 2 for hours and 3 for calendar years. Annual value is 1 even if an administrative view shows 365 days.
2. Display the selected price and duration. For any positive price require the employee to explicitly confirm receipt of the full cash amount. Never default the checkbox on. For a free plan send zero and false. No collector, payment date or gate field is accepted as proof of identity.
3. Generate a UUID once per purchase. Freeze the form, attachment filenames, file contents and file order. Keep this operation recoverable across reconnects. Disable resubmission while pending. On HTTP 200 save the receipt, refresh the member and display the new validity immediately. Supervisor handover happens later.
4. For edits load `GET /api/ParkingMemberships/GetAll` with `ReadMemberships`. Use the row's `id`, `pricingSchemeId`, `endDate` and `vehicleImage` attachment IDs. The editor has no fee controls. Send a full profile, including unchanged fields. Omit the plan ID or echo its stored value even if the old plan is no longer selectable. Refresh the row on HTTP 204.
5. For renewals show current expiration, the selected next plan and the full fee. Display an indicative start at the later of the existing end and current Cairo time. Use the receipt's actual dates after confirmation. A different plan becomes the current reference immediately. No remaining days are lost and there is no credit or refund.

Example multipart purchase with `CreateMemberships`. Let the browser supply its multipart boundary. Repeat `vehicleImage` for additional files.

```bash
curl -X POST "$API/api/ParkingMemberships/Add" -H "Authorization: Bearer $TOKEN" \
  -F name=Example -F phone=01000000001 -F nationalId=10000000000001 \
  -F "vehicleNumber=CAR 1" -F cardNumber=CARD1 -F vehicleImage=@car.png \
  -F pricingSchemeId=8bae59fb-66bb-4e21-a22b-d95343f92240 \
  -F requestId=125ba8eb-0294-4137-bfc5-37376524f8e2 \
  -F expectedAmount=500.00 -F paymentConfirmed=true \
  -F expectedDurationType=1 -F expectedDurationValue=30
```

Required profile fields are `name` (1–100 characters), `phone` (01 and nine more digits), `nationalId` (14 digits) and `vehicleNumber` (1–20 characters). Optional `cardNumber` accepts up to 100 UTF-16 code units. Optional file extensions are .jpg, .jpeg and .png. Both purchase and renewal require a nonempty `requestId`, `pricingSchemeId`, `expectedDurationType` and `expectedDurationValue`. Paid plans also require `expectedAmount` and `paymentConfirmed=true`. For zero-price plans the amount can be omitted or zero. The server records a free event without a payment.

Example profile update with `UpdateMemberships`. Repeat `removeAttachmentIds` or `newVehicleImages` as needed. Both are optional. Keep the date and plan read-only.

```bash
curl -X PUT "$API/api/ParkingMemberships" -H "Authorization: Bearer $TOKEN" \
  -F id=b4086de0-43eb-4b91-9eed-462d14eb4c03 -F name=Example \
  -F phone=01000000002 -F nationalId=10000000000001 \
  -F "vehicleNumber=CAR 1" -F cardNumber=CARD1 \
  -F removeAttachmentIds=222fc229-34eb-4326-94bc-a2331bde56d6 \
  -F newVehicleImages=@replacement.jpg
```

Example `POST /api/ParkingMemberships/b4086de0-43eb-4b91-9eed-462d14eb4c03/Renew` with `RenewMemberships`. Copy `endDate` to `expectedEndDate` verbatim. These are Cairo wall times without a zone suffix. Avoid a JavaScript Date round-trip that could add a zone or lose fractional digits. The server checks all stored ticks. Fields ending in `Utc` are UTC instants with Z. Business dates use YYYY-MM-DD.

```json
{
  "requestId": "0642adca-5014-4e01-8d12-4fc2fc868db1",
  "pricingSchemeId": "fcb6a644-f818-47ab-87ad-c0d7620cf5c0",
  "expectedEndDate": "2026-12-31T12:00:00",
  "expectedDurationType": 3,
  "expectedDurationValue": 1,
  "expectedAmount": 3000.00,
  "paymentConfirmed": true
}
```

Both write operations return the same receipt shape. Creation has `previousEndDate=null`. A free receipt has `transactionId=null`, `amount=0`, `paymentConfirmed=false` and `settlementStatus="NotApplicable"`.

```json
{
  "membershipId": "b4086de0-43eb-4b91-9eed-462d14eb4c03",
  "historyId": "b83c85e1-a1de-4c32-a3f6-aea5e3c17cb9",
  "transactionId": "7eb0a365-16e3-41e9-a2c7-8526ac210271",
  "requestId": "0642adca-5014-4e01-8d12-4fc2fc868db1",
  "pricingSchemeId": "fcb6a644-f818-47ab-87ad-c0d7620cf5c0",
  "previousEndDate": "2026-12-31T12:00:00",
  "periodStartDate": "2026-12-31T12:00:00",
  "newEndDate": "2027-12-31T12:00:00",
  "amount": 3000.00,
  "paymentConfirmed": true,
  "settlementStatus": "Unsettled"
}
```

### Reading the ledger

All paged GETs accept optional inclusive Cairo `from` and `to`, `employeeUserId`, `pageNumber` (default 1) and `pageSize` (default 25, range 1–100). Absent dates leave that end open. Payment lists additionally accept `membershipId` and `transactionType` (1 creation, 2 renewal). Settlement lists also accept `supervisorUserId`. The ID in a report path takes precedence over the corresponding query filter. Rows sort newest first with a descending ID tie-breaker. Amounts and counts cover the entire matching set.

| Request | Permission and response |
|---|---|
| GET `/api/ParkingMemberships/{id}/History` | `ReadMembershipHistory` returns HistoryReport. An empty legacy timeline is valid. |
| GET `/api/reports/membership-history` | `ViewMembershipFinance` returns HistoryReport for all members. |
| GET `/api/ParkingMemberships/transactions` | `ViewMembershipFinance` returns PaymentReport. |
| GET `/api/reports/membership-revenue` | `ViewMembershipFinance` returns PaymentReport by payment day. |
| GET `/api/reports/membership-employees/{id}/collections` | `ViewMembershipFinance` returns PaymentReport for that employee. |
| GET `/api/reports/membership-supervisors/{id}/settlements` | `ViewMembershipFinance` returns SettlementReport by settlement day. |
| GET `/api/ParkingMemberships/settlements/unsettled` | Supervisor with `SettleMemberships` receives PaymentReport scoped to uncollected payments. |
| GET `/api/ParkingMemberships/settlements` | Same supervisor authorization returns SettlementReport in the caller's scope. |
| GET `/api/ParkingMemberships/settlements/{id}` | Same authorization returns a single SettlementResult. |

These TypeScript declarations describe the JSON fields. `Id`, `Local`, `Utc` and `Day` are strings. Each `data` array contains only the page requested.

```ts
type Id = string
type Day = string
type Local = string
type Utc = string
type Page<T> = {
  from: Day | null, to: Day | null, pageNumber: number, pageSize: number,
  totalItems: number, data: T[]
}
type HistoryReport = Page<{
  historyId: Id, membershipId: Id, memberName: string, requestId: Id, action: 1 | 2,
  previousPricingSchemeId: Id | null, previousPricingSchemeName: string | null,
  pricingSchemeId: Id, pricingSchemeName: string, pricingSchemePrice: number,
  durationType: 1 | 2 | 3, durationValue: number, startTime: string | null, endTime: string | null,
  previousEndDate: Local | null, periodStartDate: Local, newEndDate: Local,
  performedByUserId: Id, performedByName: string, performedAtUtc: Utc,
  businessDate: Day, transactionId: Id | null
}>
type PaymentLine = {
  transactionId: Id, membershipId: Id, historyId: Id, requestId: Id,
  memberName: string, transactionType: 1 | 2, pricingSchemeId: Id, pricingSchemeName: string,
  durationType: 1 | 2 | 3, durationValue: number, amount: number, receivedByUserId: Id,
  receivedByName: string, gateId: Id | null, paymentConfirmedAtUtc: Utc, businessDate: Day,
  settlementId: Id | null, settledAtUtc: Utc | null, settlementStatus: "Settled" | "Unsettled"
}
type FeeTotals = {
  totalMembershipRevenue: number, newMembershipRevenue: number, membershipRenewalRevenue: number,
  settledMembershipRevenue: number, unsettledMembershipRevenue: number,
  newMembershipTransactionsCount: number, renewalTransactionsCount: number,
  settledMembershipTransactionsCount: number, unsettledMembershipTransactionsCount: number
}
type PaymentReport = Page<PaymentLine> & {
  employeeUserId: Id | null, employeeName: string | null, totals: FeeTotals & { transactionCount: number }
}
type SettlementPreview = {
  employeeUserId: Id, employeeName: string, transactions: PaymentLine[],
  totalAmount: number, transactionCount: number, eligible: boolean,
  unavailableIds: Id[], alreadySettledIds: Id[]
}
type SettlementResult = {
  settlementId: Id, requestId: Id, supervisorUserId: Id, supervisorName: string,
  employeeUserId: Id, employeeName: string, gateId: Id | null, totalAmount: number,
  transactionCount: number, settledAtUtc: Utc, businessDate: Day, transactions: PaymentLine[]
}
type SettlementReport = Page<SettlementResult> & { totalAmount: number, transactionCount: number }
```

Use `receivedByName` and `performedByName` for historical attribution. The report header can show the employee's current display name. A payment's `businessDate` is independent of the batch's `businessDate`.

### Supervisor handover

The individual membership selection below applies to office payments and legacy gate clients during cutover. Migrated gates must use the whole-drawer workflow.

Use a Supervisor token with `SettleMemberships`. Office payments without a gate are available only with a gateless token. A gate session sees only that gate. Group unsettled rows by receiving employee. Select 1–100 distinct complete transactions and call `POST /api/ParkingMemberships/settlements/preview` with JSON.

```json
{
  "employeeUserId": "71be7767-295a-40b5-b013-20c67a4cd7f6",
  "transactionIds": ["7eb0a365-16e3-41e9-a2c7-8526ac210271"]
}
```

The response is SettlementPreview. The preview counts all matched rows, including already settled rows. Unavailable IDs include missing, wrong-employee and outside-scope selections. Enable confirmation only if `eligible` is true. Changing the selection invalidates the preview. Nothing is reserved.

After the supervisor verifies the cash, create a new request UUID. Send `POST /api/ParkingMemberships/settlements` with the exact preview total.

```json
{
  "requestId": "34c1f039-1b10-4db1-a95c-c6dc7a9a6276",
  "employeeUserId": "71be7767-295a-40b5-b013-20c67a4cd7f6",
  "transactionIds": ["7eb0a365-16e3-41e9-a2c7-8526ac210271"],
  "expectedTotalAmount": 3000.00
}
```

On success retain SettlementResult, clear the selection and reload unsettled rows, batch history and totals. Reordering the same IDs does not change the retry identity. Never settle part of a failed batch automatically.

### Dashboard and recovery

Use `/api/Dashboard/v2/finance/summary` for membershipRevenue, officePayments and the payment cohort. Use `/api/Dashboard/v2/memberships/summary` for live membership status and period activity. Subscriber parking is already represented in parking revenue.

For command errors read `errors[].code` from ProblemDetails. For example, a 409 can include `{"errors":[{"code":"Membership.PriceMismatch","message":"Review the current price.","type":"Conflict","retryAfter":null}]}`. Authentication, binding and dashboard date errors may lack the array.

| HTTP | Codes and client action |
|---|---|
| 400 | Correct malformed IDs, date binding, JSON or the dashboard range. |
| 401 / 403 | Authenticate or request the correct role, permission and scope. Application checks may return `Membership.Forbidden`. |
| 404 | `Membership.NotFound`, `PricingScheme.NotFound`, `Membership.EmployeeNotFound` or `Membership.SettlementNotFound`. Reload the relevant list. |
| 422 | `Validation.*`, `PricingScheme.Subscription.Required`, `Membership.RequestIdRequired`, `Membership.PaymentConfirmationRequired`, `Membership.DurationRequired`, `Membership.DurationInvalid`, `Membership.ExpectedEndDateRequired`, `Membership.InvalidSelection`, `Membership.SettlementConfirmationRequired` or `Membership.InvalidFilter`. Correct missing or invalid input. |
| 409 | `Membership.Phone.Exists` or `Membership.NationalId.Exists` requires identity review. `Membership.PlanChangeRequiresRenewal` requires the renewal flow. |
| 409 | `Membership.PriceMismatch`, `Membership.DurationMismatch` or `Membership.RenewalConflict` requires a refreshed quote or member and explicit reconfirmation. |
| 409 | `Membership.TransactionAlreadySettled`, `Membership.SettlementConflict` or `Membership.SettlementAmountMismatch` requires fresh rows and preview. |
| 409 | `Membership.RequestIdConflict` means changed identity or payload. Recover the original request before taking any more cash. |
| 409 / 503 / lost response | On `Membership.ConcurrencyConflict`, `Membership.WriteFailed` or uncertain transport outcome, retry the identical purchase, renewal or settlement with the original UUID, actor and scope. An accepted replay returns the initial receipt even after settlement. Read current state separately. |

Never collect cash twice. A changed business decision after a definitive rejection starts a fresh confirmation with a new UUID. Profile PUT has no replay key. Reload attachments and profile before retrying an uncertain edit. Coordinate the form, permission and dashboard changes with the [backend cutover](DATABASE_MIGRATION.md#membership-lifecycle-upgrade). Block old clients from writing during rollout.

## NPARK-LPR-001 vehicle numbers

Reviewed the local Angular checkout at `3e78f72e6200a5a24ac3245a08d2dd6b4c65f2cc` and its existing working changes. `membership-card.service.ts` sends the expected parameters and reads the existing boolean response from both membership routes. The LPR entry flow in `ticket-component.ts` accepts spaced display values for ordinary Arabic and English plates. The backend continues to require the original AddTicket payload for transport replay.

**Release follow-up for automatic subscriber entry.** The Angular event handler sends the displayed plate through the automatic membership check and may submit a subscriber entry. An OCR read such as `S-UB101` can display as `S U B 101`, so the client can lose the punctuation before sending a separate identity request. The backend uses the raw capture for B2 and is unable to infer that a subsequent text-only submission came from a lossy display value. Coordinate the frontend rollout so the auto-entry path uses an authoritative identity source or requires operator confirmation. The Angular checkout received no edits and was reviewed through source inspection.

`membership-card.service.ts` also strips zero-width format characters in its dedicated route wrapper. Those characters remain significant in backend matching. The unused `loadSubscriberCardThenCreateTicket` helper calls `GetCardSummary` with `VehicleNumber`, but the existing summary query accepts `CardNumber`. The active LPR flow checks membership and submits the plate directly.

## Pricing separation handoff

1. Remove the tariff selector, its required validator, and the lookup call from Admin Parking Configuration. The existing Admin Configuration and registration services both call `GetWithoudPagination`. Use that call for registration and explicit renewal. Profile edits preserve the existing selection. Preserve the independent parking `priceType`, grace, gates, capacity, printer and camera inputs.
2. Display the category in the pricing admin list. Send numeric `pricingSchemeType` with `GetAll` before pagination. Use `totalItems` from the filtered response. Reset to page 1 when the category changes.
3. Route Entrance creation to `create-enter-pricing-schema` with `name` and `salary`. Route Subscription and Exit creation to `Add` using the numeric category and matching fields. Subscription uses Hours, Days or one calendar year, with a same-day window. Exit uses only a positive hourly duration. For edits, select the form from the stored category, show it as read-only, and use a new pricing scheme when another category is needed.
4. Use `enter-price-schema-for-selection` for the cashier's per-ticket Entrance choice. For an ordinary visitor in Entrance mode, send the selected `pricingSchemaId` on the ticket. In Exit mode, issue the ordinary visitor ticket with a zero initial unpaid amount. Keep subscriber entry independent of the tariff selector in both modes. Keep the existing sanction and overnight payment flow.
5. Use `GetRepeated` for Exit Order selection. Send positive distinct positions to `AddOrder`. If a concurrent save returns `409`, refresh `GetOrder` before retrying. Surface invalid tariff or configuration errors to the operator. Keep the most recently loaded order visible if a replacement fails.
6. Read `pricingSchemeType` in creation, selection, order and administrative response models. Remove independent editing of `isEnterPriceSchema` and `isRepeated`. Existing Angular general-pricing payloads map by their repeated flag when they omit the new category. The old repeated toggle can now cause an edit to fail when it would change category. Ensure the dedicated Entrance create call carries an authenticated token with the `Create` permission.

Frontend acceptance should cover both configuration pricing modes without the global field, all three category-specific create/edit forms, attempts to convert an existing tariff, filtered admin pagination, category-specific option sources, attempted submission of an incompatible ID, preserved exit ordering after a failed save, and zero-base subscriber tickets with applicable sanctions collected independently. Check `400` model-binding handling, `401`/ `403` access denial, `404` missing IDs, `409` exit conflicts, and `422` validation. See the request examples and error codes in the [pricing API contract](API_CONTRACT_CHANGES.md#pricing-categories).

Reference checkout reviewed locally at `1bc959325350a05054a80c4924e26e8d6a277009`. The Angular project sits outside the backend workspace. This handoff is required before release.

## Shared contracts

- In `src/app/Domain/tickets/tickets.model.ts` add `ExitEligibility` and the salary breakdown fields described in [API contracts](API_CONTRACT_CHANGES.md). Preserve the existing QR fields and transport.
- In `src/app/Services/Gate/gate-services.ts` replace the controller-only gate request with a typed body. Model `commandId` as a string and keep `operationId`, `status`, `ticketExited`, `archived`, `retryAllowed`, `requiresReconciliation`, `reasonCode`, and `reasonMessage`.
- In `src/app/Services/Tickets/ticket-core.service.ts` and `tickets-services.ts` return the gate operation from `addExitTicket`. Use Angular's `observe: 'response'` where the UI needs to distinguish HTTP 202 from HTTP 200. Handle the response body on both status codes.
- Extend `src/app/Services/OverView/dashboard-hub.service.ts` and `src/app/Domain/OverView/dashboard-notifications.model.ts` to subscribe to `GateOperationStatusChanged`. Build the connection with the current gate JWT via `accessTokenFactory`. Reconnect on gate selection changes and refresh all pending operations after reconnecting. Use the HTTP status endpoint as the source of truth if events arrive out of order.
- In `src/app/Services/Gate/lpr-signalr.service.ts`, carry `operationId` and `operationStatus` through `mqttCaptureDetected`. A successful QR capture can carry a pending operation. Render it using the operation state.

## Monitoring and new attempts

1. Generate a `requestId` UUID for exit, manual opening or confirmation of a historical pending ticket. Keep the UUID and body across transport retries. New issuance uses the entry request contract below.
2. Follow the operation ID returned by the backend. Poll or refresh it with `GET /api/Gate/operations/{operationId}`. Treat SignalR events and reconnects as prompts to refresh. Disable the same ticket action while it is `Pending`, `Published`, or `Acknowledged`.
3. Show success when the status is `Completed`. On `Failed`, `TimedOut`, or `Unknown`, stop polling the attempt as active, show the reason, and re-enable the normal action when eligible. For an exit ACK timeout, Arabic copy can be “لم يتم تأكيد فتح البوابة. لم يتم تسجيل خروج التذكرة. يمكنك المحاولة مرة أخرى.” An uncertain delivery can still have moved the physical relay.
4. For a fresh manual exit attempt, refresh eligibility and submit `ExitTicket` again on operator action. Use the manual-open control for a new manual attempt. The gate retry route is for database completion of `Acknowledged` operations. Supervisors may add an audit annotation independently.

## Entry

1. In `ticket-component.ts`, create a `clientRequestId` UUID on the first submission. Include it in the existing multipart form with the operator's fields and images. Keep the UUID and exact payload across transport retries. Keep the `entryRequestId` and status URL once the server responds, scoped to the authenticated user and gate.
2. Remove the follow-up `Gate/open` call from new visitor and subscriber issuance. Handle `202` and read `Location`. Poll `GET /api/Ticket/EntryRequests/{entryRequestId}` during `Pending`, `Published` or `Acknowledged`. Use `entryStatus`, `ticketIssued`, `paymentConfirmed` and `paidAmount` to display independent entry and payment states. Keep `commandId` as a string.
3. Restore state from HTTP after refresh or reconnect. If the initial HTTP response was lost, replay the original multipart body under the same UUID, including the original file content. Use gate-scoped `GateOperationStatusChanged.entryRequestId` to prompt a refresh. Deduplicate `TicketAdded` by ticket ID and refresh the active ticket list after completion.
4. When `ticketIssued` is true, use the final `ticketId`, `createdAt`, `validExitDate`, `price`, `ticketInfo`, `qrCode`, `isCashierCollected` and `entryConfirmationStatus`. Print the returned visitor QR as needed. A subscriber response has an empty `qrCode`, its existing ticket info and zero base fee.
5. On `Failed`, `TimedOut` or `Unknown`, show the localized reason and retained payment. Verify the lane before another physical attempt. Use `POST /api/Ticket/EntryRequests/{entryRequestId}/Attempts` with a new `{ "attemptRequestId": "<uuid>" }` on operator action. Repeat the same attempt UUID if that HTTP response is lost. Preserve the paid amount throughout. The gate retry control remains for database completion after ACK.
6. Keep the legacy ticket action for historical pending tickets and the separate manual-open control. In unsettled entrance payment reports, show `pendingEntryPayments` alongside ticket rows and use `totalUncollectedAmount` for the cash total.

Angular acceptance should cover multipart replay and conflicting keys, unauthorized and wrong-gate access, HTTP 202 without printable data, refresh and reconnect during every pending stage, terminal attempts with retained payments, a new command on deliberate retry, stable final QR, subscriber zero-fee entry and automatic `TicketAdded`. Check English and Arabic errors. The current Angular client expects immediate ticket issuance and a separate open call. Roll out compatible entry UI and backend together. See the [entry API contract](API_CONTRACT_CHANGES.md#ack-based-ticket-issuance).

## Exit

- The exit success predicate from Angular baseline `3e78f72e6200a5a24ac3245a08d2dd6b4c65f2cc` remains valid for both modes. Treat an `Exit` operation with `status === 'Completed'` and `archived === true` as a completed business exit. Handle successful HTTP 200 immediately and use the existing polling and SignalR handling for HTTP 202.
- Model the additive `completionMode` as `'Hardware' | 'Software'` and keep `commandId` as a string. In `Software` mode, display the completed ticket using `ticketExited` and `archived`. ACK fields are null or false, and command fields are empty. Use the same operation and ticket IDs to correlate the response, `GateOperationStatusChanged`, and `TicketExited`.
- For MQTT QR events, `ticketExited: true` with `operationStatus: 'Completed'` is the business outcome. `gateOpened` continues to report hardware confirmation. Software completion provides no evidence of gate movement or vehicle departure. Treat `GateExitMqttDisabled` as terminal for an older unsent hardware request and use a new request ID for the next deliberate action.
- In `src/app/Feature/exitgate-component/exitgate-component.ts`, route Frontend-mode LPR, manual QR, card, and selected-ticket actions through unified eligibility and `addExitTicket(ticketId)`. Remove the follow-up `openGateForValidatedExit` and `openGateForSelectedTicket` calls from ticket workflows. The current `allowExitWithoutCollect` paths must follow the same backend payment rules.
- Replace `createMembershipExitTicketAndOpenGate` with a lookup of the subscriber's existing active ticket by card or vehicle. Display missing-ticket and ambiguous-match outcomes when appropriate. Ticket issuance belongs to the entry gate.
- Remove optimistic exit rows from the validation, confirmation, and MQTT paths. Add or refresh an exit row only when the operation reports `Completed` with `archived: true` or after the final `TicketExited` event.
- Persist enough local selection state to recover with `GET /api/Gate/operations?ticketId=…&controllerId=…`. Refresh the current gate mapping and financial eligibility before offering another exit attempt.

## Payments and reports

- In `src/app/Services/TicketExceedTransaction/ticket-exceed-transaction.service.ts` and `src/app/Domain/TicketExceedTransaction/ticket-exceed-transaction.models.ts`, treat Create as confirmation that the cashier received the sanction payment. When validation returns `OvernightPenaltyRequired`, load the existing catalog with `GET /api/Sanction/GetAll` and let the cashier select any sanctions with a positive total. Submit the confirmed total as `expectedAmount`, the last validated `validExitDate` as `expectedValidExitDate`, and a stable `idempotencyKey` for the action. Keep the key across retries and refreshes, including after midnight. Generate a new key only for a newly confirmed payment. Use the independent `ticketExceedTransactionId` as the row key. Revalidate eligibility after confirmation, then call `ExitTicket` only when eligible.
- In the exit component, display `basePrice`, `exceedPrice`, `paidAmount`, and `outstandingAmount` separately. Display the selected catalog total as the prospective charge. Use `requiresOvernightPenalty` to prompt for selection because `requiredOvernightAmount` is always zero. On a price or validity conflict, refresh the quote or ticket and request fresh confirmation. Pass `expectedBasePrice` with CollectCashier when the operator confirms the amount.
- In `src/app/Feature/supervisor-collections-report/` and `src/app/Services/Tickets/ticket-supervisor.service.ts`, use `sourceRecordId` and `financialItemType` for history. Display the actual responsible cashier when present and “Unknown” for null attribution. Show the global pending sanction summary independently from supervisor totals.
- In the dashboard models and views, surface pending entry, unresolved exit, and acknowledged exits awaiting archival independently from occupancy and historical completed exits.

## MQTT v1.1.11 entrance compatibility

The Angular change starts from `3e78f72e6200a5a24ac3245a08d2dd6b4c65f2cc`. Gate operation normalization recognizes `LockCardButton` and numeric value 4, preserves Manual as 3, and treats Failed, TimedOut, and Unknown as terminal. Lock records are excluded from entry completion and do not enter the cashier's Open flow.

The automatic visitor flow uses the existing authenticated dashboard hub. Refresh the same-gate ticket list on automatic `TicketAdded`, completed automatic entry status and reconnect. Use `entryRequestId` to inspect the corresponding status. Leave cashier submission and printing actions under operator control. The backend sends `TicketAdded` after issuing the ticket from a correlated successful Open ACK.

Automatic visitor tickets may have a null vehicle number. Use the existing ticket ID for the list refresh. Treat the initial issuance and later entry confirmation as separate events.
