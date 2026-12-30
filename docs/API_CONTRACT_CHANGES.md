# API contracts

## Database startup readiness

These two anonymous GET routes report startup state from memory. They never open SQL connections or trigger initialization. All health and startup rejection responses include `Cache-Control: no-store`.

| Route | State | HTTP | JSON |
|---|---|---|---|
| `/health/live` | Host serving HTTP, including failed initialization | 200 | `{"status":"Healthy"}` |
| `/health/ready` | Waiting, migrating, repairing or seeding | 503 | `{"status":"NotReady","reasonCode":"DatabaseNotReady","retryAfterSeconds":5}` |
| `/health/ready` | Initialization completed | 200 | `{"status":"Ready"}` |
| `/health/ready` | Permanent or unsafe failure | 503 | `{"status":"Failed","reasonCode":"DatabaseInitializationFailed"}` |

Until initialization succeeds, business requests including login and SignalR negotiation receive HTTP 503 before authentication or handler execution. Valid CORS preflight remains available. The two `application/problem+json` bodies are

```json
{"type":"about:blank","title":"System is initializing","status":503,"reasonCode":"DatabaseNotReady","retryAfterSeconds":5}
```

```json
{"type":"about:blank","title":"System initialization failed","status":503,"reasonCode":"DatabaseInitializationFailed"}
```

Both temporary responses include `Retry-After` in seconds, matching `retryAfterSeconds` and the [configured retry interval](DATABASE_MIGRATION.md#startup-configuration). The default is 5 seconds. Both permanent responses omit retry advice. After readiness, existing authentication, authorization and business contracts apply. Readiness records successful startup only and does not track later SQL or MQTT outages.

## Dispenser V2 paper tickets

[Protocol, configuration and rollout](DISPENSER_V2_INTEGRATION.md) · [Test results](TEST_RESULTS.md)

Existing authentication, selected exit gate, role, parking scope and response projections apply. There is no ticket creation or hardware identity endpoint. The dispenser reports issuance through MQTT only.

| Endpoint | Input | Result |
|---|---|---|
| POST `/api/Ticket/ScanTicket` | `{"qrCode":"AAAAAWsCAGUBayuqMw=="}` | Base64 of exactly 5 legacy or 13 V2 **binary** bytes. A known active ticket returns 200 with eligibility. A valid unregistered V2 QR returns 409 ProblemDetails with `errors[].code = DispenserV2TicketNotSynchronized`. |
| POST `/api/Ticket/validate-exit-by-text` | `{"text":"000000016B020065016B2BAA33"}` | Accepts full V2 uppercase hex or Base64 as well as existing legacy QR, visitor card, subscriber and vehicle input. An unregistered V2 QR returns 200 with `isValidForExit=false`, no ticket ID and `reasonCode=DispenserV2TicketNotSynchronized`. |
| Existing sanction payment and replay | Existing internal `ticketId` and payment inputs | `ticketInfo` and QR image encode the original hardware QR for V2, including replay after archive. |

Invalid Base64, length and verification failures on ScanTicket use the existing 422 validation contract. Unknown legacy scans retain 404. A matched V2 archive returns `TicketArchived` and cannot authorize exit. Other parking scopes are indistinguishable from an unknown V2 QR. Neither the ten-character printed reference nor the internal reporting code identifies a V2 ticket for QR authorization. Rescan after synchronization. Never create an entry, collect payment or open a gate for an unknown QR.

V2 sends the existing automatic TicketAdded notification after commit with a null `entryRequestId`. No entrance operation is created. Use the returned internal GUID for pricing, confirmation, sanctions and exit. A successful scan alone grants no exit authority.

## NPARK-BE-MEMBERSHIP-05 · 23 December 2026

This section supersedes earlier membership permission, card requirement and gate balance descriptions. See the [implementation and rollout report](MEMBERSHIP_GATE_SETTLEMENT_REPORT.md), [client handover](FRONTEND_INTEGRATION.md) and [verification](TEST_RESULTS.md).

### Membership operations

Use a fresh Bearer token. Admin may work in the office. EntranceCashier needs a selected entrance, its current assignment and live occupancy/session grant, GenerateTicket and the operation permission in both token and database. The server derives actor and optional gate. No body field selects the receiver. ExitCashier and Supervisor cannot manage profiles.

| Method and path under `/api/ParkingMemberships` | Permission | Contract |
|---|---|---|
| POST `/Add` | CreateMemberships | Multipart purchase. Returns 200 with the original membership receipt. |
| PUT at controller root | UpdateMemberships | Multipart profile update, including card assignment or replacement. Returns 204. |
| POST `/{id}/Renew` | RenewMemberships | JSON renewal. Returns 200 with the original membership receipt. |
| GET `/GetAll` | ReadMemberships | `searchText`, `orderSort`, `pageNumber` (1), `pageSize` (10). Search includes exact normalized card and existing plate, name, phone and national ID matching. |
| GET `/GetActiveMembership`, `/GetInactiveMembership`, `/GetMembershipExpireNextSevenDays` | ReadMemberships | Existing arrays with nullable card. |
| GET `/GetCardSummary?cardNumber=000017` | ReadMemberships | Nonempty card required. 404 for unknown card. |
| GET `/{id}/History` | ReadMembershipHistory | Paged lifecycle events, including free operations. Optional Cairo dates `from`, `to` and `employeeUserId`. |
| GET `/IsMemberShip?vehicleNumber=CAR1` | Public boolean | `isExist` with optional `summary` only for an authorized reader and one exact normalized plate match. |
| GET `/check-by-card-number?cardNumber=000017`, `/membership-exists?searchValue=CAR1` | Public boolean | `isMember` or `isExist` only. Empty input cannot identify a cardless subscriber. |
| GET `/transactions` | ViewMembershipFinance | Existing administrative ledger. |
| GET `/settlements/unsettled`, `/settlements`, `/settlements/{id}`, POST `/settlements/preview`, `/settlements` | Supervisor with SettleMemberships | Existing gate or office component contracts. Selected writes can be blocked at a migrated gate. |

Example multipart purchase fields, with optional repeated `vehicleImage` files omitted

```text
name=Sample member
phone=01000000001
nationalId=10000000000001
vehicleNumber=CAR 1
pricingSchemeId=691c19dd-54e1-49d6-aadc-4954de934670
requestId=6946b892-a60f-49ee-bb54-9b8115b69371
expectedAmount=500.00
expectedDurationType=1
expectedDurationValue=30
paymentConfirmed=true
```

`cardNumber` is a nullable string in profiles and summaries. Trim outer whitespace, retain leading zeros and letter case. Maximum 100 UTF-16 code units. Comparison is case insensitive, accent, kana and width sensitive. Missing, null or blank means cardless on create and keep the stored UID on update. No removal operation is provided. PUT requires `id`, `name`, `phone`, `nationalId`, `vehicleNumber` and accepts `cardNumber`, unchanged `pricingSchemeId`, `newVehicleImages` and `removeAttachmentIds`. A profile edit never extends validity or creates payment evidence.

Example renewal body

```json
{
  "requestId": "800da85e-0bfe-4e85-ac15-9abf6ca60a29",
  "pricingSchemeId": "691c19dd-54e1-49d6-aadc-4954de934670",
  "expectedAmount": 500.00,
  "expectedDurationType": 1,
  "expectedDurationValue": 30,
  "paymentConfirmed": true,
  "expectedEndDate": "2027-01-22T14:00:00"
}
```

Example renewal result

```json
{
  "membershipId": "a1cd5779-72b0-444b-9fca-b18d5483a2b5",
  "historyId": "201ba1b3-1404-4c77-a1ff-b26a3b7f1a26",
  "transactionId": "85ee1f50-be1b-4c0c-b86b-79a39ab89155",
  "requestId": "800da85e-0bfe-4e85-ac15-9abf6ca60a29",
  "pricingSchemeId": "691c19dd-54e1-49d6-aadc-4954de934670",
  "previousEndDate": "2027-01-22T14:00:00",
  "periodStartDate": "2027-01-22T14:00:00",
  "newEndDate": "2027-02-21T14:00:00",
  "amount": 500.00,
  "paymentConfirmed": true,
  "settlementStatus": "Unsettled"
}
```

Creation has a null `previousEndDate`. A free plan records history, null `transactionId`, false `paymentConfirmed` and `NotApplicable`. Cairo expiration values have no zone suffix. Repost the original operation with the original actor, gate, request ID, fields and attachment bytes to recover a lost result. The receipt describes the payment at issuance. It stays `Unsettled` on replay after handover. Current status comes from the authorized ledger.

### Whole-gate finance

| Method and path under `/api/Finance` | Scope and response |
|---|---|
| GET `/gate-outstanding-balance` | Current operational gate. Existing cashier or Supervisor access. Optional matching `gateId` and optional `employeeUserId` for detail only. |
| POST `/gate-settlements/preview` | Supervisor with CollectTickets and SettleMemberships in JWT and database, valid selected gate. Empty body or `{}`. No financial writes. |
| POST `/gate-settlements` | Same access. One immutable receipt covering every outstanding eligible payment for this gate. |
| GET `/gate-settlements/{id}` | Same supervisor and gate. Lookup by parent ID. |
| GET `/gate-settlements/by-request/{requestId}` | Same supervisor and gate. Original receipt even after restart. |
| GET `/gate-settlements` | Same supervisor and gate. Optional inclusive Cairo `from` and `to` apply only to settlement history. |
| POST `/settlements/preview`, `/settlements`, GET `/settlements`, `/settlements/{id}`, `/settlements/by-request/{requestId}` | Existing selected parking and component receipt contracts. |

Finance pages accept `pageNumber` starting at 1 and `pageSize` from 1 to 100, default 25. History returns `pageNumber`, `pageSize`, `totalItems`, `totalAmount`, `transactionCount` and `data`. Each summary contains parent ID, request ID, gate ID, supervisor ID, settlement UTC instant, business date, amount and count. Fetch one receipt for the employee and payment detail.

Balance and preview both return the following fields. This example is a preview for one membership renewal. The opaque token is illustrative.

```json
{
  "gateId": "b7ae28d8-b457-4abb-89bd-836e47dd7981",
  "currency": "EGP",
  "totalOutstandingAmount": 500, "totalPaymentCount": 1,
  "settlementEligibleAmount": 500, "settlementEligibleCount": 1,
  "reviewAmount": 0, "reviewCount": 0,
  "baseAmount": 0, "baseCount": 0, "sanctionAmount": 0, "sanctionCount": 0,
  "membershipAmount": 500, "membershipCount": 1,
  "newMembershipAmount": 0, "newMembershipCount": 0, "renewalAmount": 500, "renewalCount": 1,
  "employees": [{
    "employeeUserId": "fa9c0d83-6711-49d5-a062-526c155ee626", "employeeName": "Cashier A",
    "outstandingAmount": 500, "paymentCount": 1,
    "settlementEligibleAmount": 500, "settlementEligibleCount": 1, "reviewAmount": 0, "reviewCount": 0,
    "baseAmount": 0, "baseCount": 0, "sanctionAmount": 0, "sanctionCount": 0,
    "membershipAmount": 500, "membershipCount": 1,
    "newMembershipAmount": 0, "newMembershipCount": 0, "renewalAmount": 500, "renewalCount": 1
  }],
  "transactionCount": 1, "canSettle": true, "blockingReasons": [],
  "snapshotToken": "941B1781189313E1C133D23E74BD062F10018A3748E7554D31D31C78E78DF803"
}
```

The last four fields are preview-only. Balance additionally returns `transactions` with `pageNumber`, `pageSize`, nullable `employeeUserId`, `totalItems`, `filteredOutstandingAmount` and `data`. Totals and employees cover the entire drawer. Each detail keeps its category, source, source record ID, payment gate, employee, amount, nullable confirmation UTC and Cairo date, legacy flag, settlement status, ambiguity and eligibility. Membership details have null `ticketId` and ticket fields, `membershipId`, `membershipTransactionId` equal to `sourceRecordId`, `membershipAction` of `Creation` or `Renewal` and historical `memberName`. Employee identity can be null for reviewable legacy money.

Example confirmation body

```json
{
  "requestId": "0c6eecbb-09ef-4375-9208-4e67e5429af2",
  "expectedTotalAmount": 500.00,
  "snapshotToken": "941B1781189313E1C133D23E74BD062F10018A3748E7554D31D31C78E78DF803"
}
```

Example 200 receipt, abbreviated to show the identifiers and immutable evidence

```json
{
  "gateSettlementId": "d9b03f1c-258b-43e5-9dfc-13902d159365",
  "requestId": "0c6eecbb-09ef-4375-9208-4e67e5429af2",
  "gateId": "b7ae28d8-b457-4abb-89bd-836e47dd7981",
  "supervisorUserId": "a9cb4598-b0d2-4ca2-87e3-d1a13fd03ae6",
  "supervisorName": "Supervisor A", "settledAtUtc": "2026-12-23T12:30:00Z",
  "businessDate": "2026-12-23", "currency": "EGP", "totalAmount": 500, "transactionCount": 1,
  "parkingSettlementIds": [],
  "membershipSettlementIds": ["05484e40-02b4-4f7b-81f7-082d984368da"],
  "items": [{
    "componentSettlementId": "05484e40-02b4-4f7b-81f7-082d984368da",
    "membershipAction": "Renewal",
    "payment": {
      "category": "Membership", "source": "Membership",
      "sourceRecordId": "85ee1f50-be1b-4c0c-b86b-79a39ab89155",
      "referenceId": "a1cd5779-72b0-444b-9fca-b18d5483a2b5",
      "employeeUserId": "fa9c0d83-6711-49d5-a062-526c155ee626",
      "gateId": "b7ae28d8-b457-4abb-89bd-836e47dd7981",
      "paymentConfirmedAtUtc": "2026-12-23T12:00:00Z", "businessDate": "2026-12-23",
      "amount": 500, "pricingMode": null, "settled": true, "legacyDate": false,
      "ambiguous": false, "settlementId": "05484e40-02b4-4f7b-81f7-082d984368da"
    }
  }]
}
```

The full receipt also includes all category amounts and counts, eligible and review counts, and `employees` as captured at handover. Employee outstanding amounts describe contributions at confirmation. The current balance is a separate read. For parking, `referenceId` is the ticket ID and `membershipAction` is null. Component receipts include nullable `gateSettlementId`. Dashboard money lines use the logical ID for `settlementId` and expose `componentSettlementId` and nullable `gateSettlementId`. Legacy items retain their original IDs.

### Error and recovery contract

| HTTP | Handling |
|---|---|
| 400 | Invalid binding, blank required query value or unknown selector in a drawer JSON body. |
| 401 / 403 | Authenticate or renew the selected gate grant. Check `Membership.Forbidden` or `Finance.Forbidden`. Authorization middleware may return an empty response. |
| 404 | Unknown or out-of-scope receipt. Never fall back to a global ledger. |
| 409 | `Membership.CardNumberAlreadyExists`, `Membership.IdentityInUse`, `Membership.PlanChangeRequiresRenewal`, `Membership.RequestIdConflict`, `Membership.RenewalConflict`, price or duration mismatch. Correct the conflict before a deliberate new action. |
| 409 | `Finance.DrawerSnapshotChanged`, `Finance.DrawerAmountChanged`, `Finance.NoOutstandingPayments`, `Finance.DrawerRequiresReview` (review count and amount), `Finance.WholeDrawerRequired`. Refresh the preview. Review blocks the entire operation. |
| 409 / 503 | `Finance.RequestConflict`, `Finance.SettlementConcurrencyConflict` or `Finance.SettlementFailed`. Look up the original request first. Only retry the identical request under the same grant. |
| 422 | Invalid fields, paging or missing positive amount, ID or snapshot. FluentValidation may prefix codes with `Validation.`. |

Application errors use ProblemDetails with `traceId` and `errors[].code`. Do not infer success from SignalR refresh signals.

## NPARK-BE-DASHBOARD-04 · 20 December 2026

**Breaking release.** Replace all four retired GETs at the same time as the Angular build. Unmatched routes have no adapter or feature switch. [Final route inventory, access rules and schemas](DASHBOARD_V2.md) · [Client migration](FRONTEND_INTEGRATION.md) · [Verification and release gates](DASHBOARD_V2_REPORT.md).

| Retired GET | Final target |
|---|---|
| `/api/Dashboard` | `/api/Dashboard/v2/overview` for current state and the V2 traffic, finance, memberships, gates, alerts and activity sections for their own populations |
| `/api/Finance/payments` | `/api/Finance/payments/explorer` |
| `/api/Finance/unsettled` | `/api/Finance/payments/explorer?settlementStatus=Unsettled` |
| `/api/Finance/employees` | `/api/Finance/balances` for outstanding groups across all dates. Add `view=Period` and dates for confirmation-period groups, plus `settlementStatus=Unsettled` for the dated open subset |

- The 22 dashboard GETs remain Admin-only. The two finance explorers now share the operational FinanceAccess boundary with balances. Scoped supervisor queries cannot read outside their permitted parking gate or membership gate/office. The Admin-only `/api/User/{id}/financial-profile` adds all-date payment and receipt totals and links.
- Dashboard and finance explorers use typed section envelopes with navigation, scope, date basis, applied filters and optional financial quality. Use `pagination.totalItems` and `totalAmount` across matches. Send `cashierId`, `paymentGateId` and `paymentCategory` on the replacement reads. Preserve `employeeUserId` and `gateId` where required by command and receipt schemas.
- Dated payments use only confirmation instants. Receipts use settlement instants. Missing dates are reviewable without a date filter. Office fees are gate-less memberships. Null parking attribution needs review. Current open balances have no reporting period.
- Overview now differentiates `availablePhysicalSpaces` and `availableAdmissionSlots`. New admission can fail with 409 and `ParkingFull`, `EntryCapacityUnavailable` or `EntryCapacityBusy`. Read `errors[].code`. Existing successful authorization or payment evidence survives a replay or failure.
- Gate outstanding balance, modern supervisor batch history, receipts, recovery by request, settlement preview and confirmation retain their dedicated endpoints. Existing membership commands, gate protocol and notification events remain. No migration or database setting change is required.

### Changes since the reviewed Dashboard V2 head

The [parity matrix](DASHBOARD_V2_PARITY.md) maps individual legacy properties. The [typed Angular handover](FRONTEND_INTEGRATION.md#admin-and-supervisor-response-contracts) explains parsing and authorization. No new route or migration is required.

| Existing GET | Final contract |
|---|---|
| `/api/Finance/payments/explorer` | Default Money[], or SanctionTicketRow[] for `paymentCategory=Sanction&view=SanctionTickets`. Original ticket IDs are distinct before pagination. Select settlementStatus for each state |
| `/api/Finance/settlements/explorer` | Lines retain recorded evidence and nullable source links. ReceiptRow distinguishes matched lines, full authorized receipt and includedPaymentCount/Amount for surviving authorized payments. includedPayments can be null |
| `/api/Finance/balances` | No dates on Current. Period requires dates, supports current settlementStatus, and preserves cashier/gate groups including nulls. Sort by amount or cashierId. Extra filters include action, pricingSchemeId, ambiguous and unattributed |
| Finance explorers and `/api/User/{id}/financial-profile` | FinancialTotals has transaction count and amount, category and settlement-state pairs and optional group count. confirmedRevenue is null on settlement activity. See [financial populations](DASHBOARD_V2.md#financial-populations) |
| All Money projections | Nullable pricingMode, businessDate from confirmedAtUtc, dateQuality and entryRequest. Links respect current grants and entity existence. A receipt can outlive a payment. Pricing is nullable on fees and sanctions |
| `/api/Dashboard/v2/finance/summary` | sanctions, membershipPayments, topCashier, topSupervisor, topSanctionSupervisor and periodByCashier navigation. Filters and state partitions carry through to the explorer |
| `/api/Dashboard/v2/memberships/summary` | Each lifecycle row has both event count and positive paymentCount |
| `/api/Dashboard/v2/gates/summary` and `gates/{id}` | busiestGate and category-level state and supervisor activity. Receipt amounts and customer revenue remain separate |
| `/api/Dashboard/v2/traffic/summary` and `tickets` | insideBeforePeriod links to current Inside with enteredBeforeUtc. Optional entry-gate filter includes gateRole=Entry |
| `/api/Dashboard/v2/overview`, `tickets` and `gate-operations` | unconfirmedTickets links to Unconfirmed. awaitingPersistence links to AwaitingPersistence. Existing entry and exit views remain available |

Explicit filter rejections add `code=Dashboard.InvalidFilter` to HTTP 400 ProblemDetails. Binding failures can return the framework validation payload. Concurrent operations can return 409 with `errors[].code`. ID scope checks precede aggregates. OpenAPI describes the alternative data shapes for the selected views.

**Operational fix.** POST `/api/Ticket/CollectDailyTickets` again considers eligible historical base payments without confirmed timestamps using the pre-existing local ticket-date rule. All earlier ambiguity, gate, pricing, ownership and duplicate checks still apply. Dated reporting never substitutes that date. Parking preview, confirmation and receipt contracts retain their original fields.

## NPARK-EXIT-BACKEND-V2 · PR #15 corrections · 17 December 2026

This section supersedes older exit, gate, LPR, notification and default-mode notes below. See [Angular integration](FRONTEND_INTEGRATION.md) and [release and rollback](EXIT_BACKEND_REPORT.md). JSON uses camelCase, GUIDs as strings, decimal amounts in EGP, local Cairo ticket times, UTC instants ending in Z and ISO calendar dates. A question mark indicates a nullable value.

### Operational authorization

Use a bearer JWT from gate selection for user operations. For a cashier, the current database role, permission, gate type, assignment, occupied flag, owner, occupancy ID and login session ID must all agree. A login-only token or displaced grant cannot act. The token and database must both include the listed permission. Supervisor and Admin tokens require their own gate context without cashier occupancy. A temporary Supervisor settlement token remains separate. Only exit cashiers may initiate the human ticket exit flow.

| Method and route | Authorized context | Input and successful result |
|---|---|---|
| POST `/api/lpr-signalr/vehicle-detected` | Anonymous on [restricted camera ingress](EXIT_BACKEND_REPORT.md#trusted-lpr-ingress) only | [Capture body and response](#device-capture-and-operation-identity). 200 or 202. |
| GET `/api/Gate/{gateId}/connection-info` | Selected gate, GetTickets | 200. `gateId`, numeric `gateType` (1 entrance, 2 exit), `pcIp?`, `lprIp?`, `controlIp?`, `qrPrinterName?`, `receiptPrinterName?`, boolean `hasQrPrinterName`, `hasReceiptPrinterName`, `hasScanner?`, `onvifCameraSetting? {id,url}`, `lprAutomationMode` (Backend or Frontend), boolean `enableExitGateMqtt`. User information, query and fragment are stripped from camera URLs. Unsupported URLs become empty. |
| POST `/api/Ticket/validate-exit-by-text` | Exit, GetTickets | `{text:string}`. 200. QR, then card, then exact vehicle. Returns inputText, matchType?, ticketId?, ticketNumber?, cardNumber?, vehicleNumber?, startDate?, endDate?, isValidForExit, reasonCode, failureReasons, eligibility? and the existing eligibility fields. |
| GET `/api/Ticket/validate-exit-by-vehicle-number?vehicleNumber=TEST123` | Exit, GetTickets | 200. Exact normalized plate only. Same eligibility fields and ticketId?, vehicleNumber?, startDate?. |
| POST `/api/Ticket/ScanTicket` | Exit, GetTickets | `{qrCode:string}` (Base64). 200 existing scan projection with eligibility. Malformed QR 422, missing ticket 404. |
| POST `/api/Ticket/CalculateQrCodeTicketSalary` or `/api/Ticket/CalculateSalaryForSubscriberCommand` | Exit, GetTickets | `{ticketId:guid,sanctionIds?:guid[]}` or `{cardNumber:string,sanctionIds?:guid[]}`. 200 existing quote including ticketId, basePrice, quotedSanctions, validExitDate, outstandingAmount, isValidForExit and reasonCode. Card resolves the issued subscriber ticket. Membership expiry after admission does not change its fee. |
| POST `/api/Ticket/CollectCashierV2` or `/api/Ticket/CollectCashier` | Exit GetTickets or entrance GenerateTicket, matching pricing mode | `{ticketId:guid,expectedBasePrice:decimal}`. Expected price required in V2. 204 confirmation. For a lost response verify the original amount and actor. |
| POST `/api/Ticket/VerifyBasePayment` | Same payment cashier and gate, GetTickets | `{ticketId:guid,expectedBasePrice:decimal}`. 200 existing confirmed receipt for Ticket or Archive. See entry receipt and conflict examples below. |
| POST `/api/TicketExceedTransaction/Create` | Exit, GetTickets | Existing [sanction contract](#confirm-a-sanction-payment). 200 confirmed transaction. Reuse the original idempotency key, selection, amount and validity date for recovery. |
| POST `/api/Ticket/ExitTicket` | Exit, GetTickets | `{ticketId:guid,requestId?:guid}`. [Operation response](#gate-operations) with source and captureId. Requires the same parking system as the entry. |
| POST `/api/Gate/open` | Manual GetTickets at selected gate, Entry GenerateTicket at an entrance | See [gate operations](#gate-operations). Clients cannot select a device origin, LockCardButton or exit through this route. |
| GET `/api/Gate/operations`, GET `/api/Gate/operations/{operationId}`, POST `/api/Gate/operations/{operationId}/retry` | Selected gate, GetTickets | List 200, single 200 or 202. Retry is acknowledged database completion only. Wrong scope or missing record 404. POST `.../{operationId}/reconcile-non-execution` requires a gate Supervisor with CollectTickets and 1–500 characters of evidence. |
| GET `/api/ParkingConfiguration/Operational` | Selected cashier or Supervisor, GetTickets | 200 existing gateId and numeric priceType (0 Enter or 1 Exit). Invalid grant 403 Configuration.GateForbidden. |
| GET `/api/Ticket/GetTicketForExit` | Selected gate, GetTickets | Existing gate-bound overview with active session validation. |

Invalid binding 400, missing or invalid JWT 401, invalid grant or scope 403, conflicting state 409, invalid business input 422. Check ProblemDetails `errors[].code`. A challenge may have no body. Infrastructure errors retain existing handling. Sample denial follows.

```json
{"type":"about:blank#security","title":"Security Error","status":403,"detail":"An authorized gate session is required.","instance":"/api/Ticket/TicketsInsideParkV2","traceId":"example","errors":[{"code":"Gate.Forbidden","message":"An authorized gate session is required.","type":"Security","retryAfter":null}]}
```

Manual validation returns 200 for business dispositions such as TicketNotFound, AmbiguousTicket and TicketArchived. Scope is applied before ambiguity and archive detection. Existing operation IDs are disclosed only for the same gate. Eligibility and final authorization remain separate. EntryNotConfirmed, BasePaymentRequired, SanctionPaymentRequired, OvernightPenaltyRequired, InvalidExitDate and GateOperationPending preclude a new automatic operation. A paid overnight sanction renews only to the current business date.

### Operational response examples

On GET connection-info the device addresses and printer fields are nullable strings. Gate and camera IDs are GUIDs. The existing camera placeholder can contain an empty GUID and an empty URL. Consumers must accept missing or empty camera settings. Enforce TLS at ingress for REST and hubs. A redirect cannot protect a secret already sent over HTTP.

```json
{"gateId":"10000000-0000-0000-0000-000000000002","gateType":2,"pcIp":null,"lprIp":"192.0.2.77","controlIp":"2","qrPrinterName":null,"receiptPrinterName":null,"hasQrPrinterName":false,"hasReceiptPrinterName":false,"hasScanner":null,"onvifCameraSetting":{"id":"00000000-0000-0000-0000-000000000000","url":""},"lprAutomationMode":"Backend","enableExitGateMqtt":true}
```

Text validation success with a business denial follows. The vehicle-only response omits the text-specific inputText, matchType, cardNumber, ticketNumber and endDate fields. A match type can be QrCodeHex, QrCode, VehicleNumber, CardNumber or null. Eligibility includes the recorded monetary breakdown, flags and nullable existing operation ID when available. Failure reasons are code and localized message pairs. A missing or ambiguous ticket has no actionable identity.

```json
{"inputText":"ABC","matchType":null,"ticketNumber":null,"cardNumber":null,"endDate":null,"ticketId":null,"vehicleNumber":null,"startDate":null,"isValidForExit":false,"reasonCode":"TicketNotFound","reasonMessage":"Ticket not found.","failureReasons":[{"code":"TicketNotFound","message":"Ticket not found."}],"validExitDate":null,"requiresBasePayment":false,"requiresOvernightPenalty":false,"hasOutstandingSanctions":false,"outstandingAmount":0,"existingOperationId":null,"eligibility":null}
```

ScanTicket returns `{id:guid,startDate:datetime,endDate?:datetime,ticketNumber?:string,ticketInfo?:string,price:decimal,isCollectedByCashier:boolean,eligibility?:ExitEligibility}`. Its invalid QR errors include QrCode.InvalidFormat, QrCode.InvalidBytes and QrCode.InvalidChecksum. The scan can return Ticket.NotFound or 409 AmbiguousTicket. Subscriber quotes reject a missing ticket with 404 TicketNotFound, an ambiguous match with 409 AmbiguousTicket and an unconfirmed admission with 409 EntryNotConfirmed. A quote example with no base fee follows.

```json
{"ticketId":"40000000-0000-0000-0000-000000000001","enterDate":"2026-12-16T09:00:00","totalSalary":0,"basePrice":0,"exceedPrice":0,"totalPrice":0,"paidAmount":0,"outstandingAmount":0,"quotedSanctions":0,"requiredOvernightAmount":0,"validExitDate":"2026-12-16","reasonCode":"Eligible","requiresOvernightPenalty":false,"isValidForExit":true,"isExitValid":true,"isCollectByCashier":true}
```

An empty daily overview is `{"totalPrice":0,"ticketInfo":[]}`. It remains a separate read from the all-date balance. Operational pricing returns, for example, `{"gateId":"10000000-0000-0000-0000-000000000002","priceType":1}` or 409 Configuration.OperationalUnavailable.

The operation list accepts optional ticketId GUID, integer controllerId and status filters. Returns up to 100 matching operations, most recent first. Retry takes no body. It can return 409 with a current operation or GateFreshRequestRequired. Reconciliation accepts `{"evidence":"Lane checked by supervisor"}` and records evidence for an eligible Unknown or TimedOut operation. A rejection does not permit resubmission with a different ID. The capture example's nested operation below also illustrates the standalone gate response. A terminal failure uses the same shape with status Failed, TimedOut or Unknown and a reasonCode.

### Outstanding balance for both gate types

`GET /api/Finance/gate-outstanding-balance?gateId={guid}&employeeUserId={guid}&pageNumber=1&pageSize=25` retains all optional parameters. Cashiers need GetTickets and current occupancy at their own type of gate. A gate-bound Supervisor needs CollectTickets. Admin has no operational balance access. Gate mismatch returns 403 Finance.Forbidden. Invalid bounds return 422 Finance.InvalidFilter. The maximum size is 100. Currency, eligibility, review and employee filtering are unchanged. The filter affects transaction count, amount and rows only. There is no shift or date cutoff.

200 example with a single sanction payment

```json
{
  "gateId":"10000000-0000-0000-0000-000000000002","currency":"EGP",
  "totalOutstandingAmount":25,"totalPaymentCount":1,"settlementEligibleAmount":25,"reviewAmount":0,
  "baseAmount":0,"sanctionAmount":25,"baseCount":0,"sanctionCount":1,
  "employees":[{"employeeUserId":"20000000-0000-0000-0000-000000000001","employeeName":"Cashier A","paymentCount":1,
    "outstandingAmount":25,"settlementEligibleAmount":25,"reviewAmount":0,"baseAmount":0,"baseCount":0,"sanctionAmount":25,"sanctionCount":1}],
  "transactions":{"pageNumber":1,"pageSize":25,"employeeUserId":null,"totalItems":1,"filteredOutstandingAmount":25,"data":[{
    "category":"Sanction","source":"Sanction","sourceRecordId":"30000000-0000-0000-0000-000000000001",
    "ticketId":"40000000-0000-0000-0000-000000000001","entryRequestId":null,"ticketNumber":"40000000",
    "vehicleNumber":"TEST 123","cardNumber":null,"employeeUserId":"20000000-0000-0000-0000-000000000001","employeeName":"Cashier A",
    "paymentGateId":"10000000-0000-0000-0000-000000000002","paymentConfirmedAtUtc":"2026-12-15T15:00:00Z",
    "businessDate":"2026-12-15","legacyDate":false,"amount":25,"pricingMode":null,
    "lifecycleStatus":"Archived","settled":false,"ambiguous":false,"settlementEligible":true
  }]}
}
```

Amounts are decimals and counts are integers. Transaction category is Base or Sanction. Source is PendingEntry, Ticket, Archive or Sanction. For sanctions, sourceRecordId identifies the independent transaction and ticketId is the historical ticket reference. Historical ticket fields come from that transaction. For base payments both IDs equal the ticket ID. Employee identity, name, ticket display fields, entryRequestId, payment time, business date, pricingMode and lifecycleStatus may be null. Rows sort by payment time descending, category then source ID. Historical and current positive confirmations remain until settled. An entrance retains only its previous base scope. Use only eligible rows with the [Finance V2 contracts](#finance-v2--15-december-2026) below.

### Active tickets V2

`GET /api/Ticket/TicketsInsideParkV2?searchText=TEST&pageNumber=1&pageSize=25` accepts an active ExitCashier or a Supervisor authorized at an exit gate. Both require a valid JWT, the current database role and GetTickets in both the JWT and database. The cashier must also own the current occupancy and session. A Supervisor needs no occupancy. Missing authentication returns 401. Missing or revoked permission, a missing gate, an entrance gate, a stale cashier grant or an unauthorized role including Admin returns 403. This read grants no permission to collect, sanction, exit or open a gate.

The selected gate determines the parking system. Search uses a trimmed substring on the normalized plate or any non-null card number. Visitor cards with and without a vehicle and subscriber cards support full and partial text search. For example, `searchText=0007654` can match card `00076541`. Keep leading zeros. The server applies scope, lifecycle and search before counting and paging. Query parameters and JSON fields are unchanged. The maximum is 200 characters. Page and size default to 1 and 25, size 1–100. Invalid bounds or a 32-bit offset overflow return 422 ActiveTickets.Invalid. HTTP 200 includes empty pages. Results sort by StartDate descending then ticket ID ascending.

```json
{
  "currentPage":1,"pageSize":25,"totalPages":1,"totalItems":1,"hasPreviousPage":false,"hasNextPage":false,
  "data":[{"ticketId":"40000000-0000-0000-0000-000000000001","ticketNumber":"40000000",
    "vehicleNumber":"TEST 123","cardNumber":null,"startDate":"2026-12-16T09:00:00","entryConfirmedAtUtc":"2026-12-16T07:00:00Z",
    "validExitDate":"2026-12-16","entryGateId":"10000000-0000-0000-0000-000000000001","entryGateNumber":1,
    "isSubscriber":false,"pricingMode":"Exit","basePrice":0,"basePriceCalculated":false,"basePaymentStatus":"Unpaid",
    "sanctionAmount":25,"paidSanctionAmount":0,"lifecycleStatus":"Active"}]
}
```

Vehicle and card strings, UTC confirmation and pricingMode (Enter or Exit) are nullable. IDs are GUIDs, ticketNumber is a string, gate and pagination numbers are integers. Amounts are decimals. Status is Legacy, Unpaid, Paid or NoCharge. A false basePriceCalculated marks an uncalculated recorded fee. Paid sanctions sum positive confirmed and supported legacy payments capped at the recorded total. Confirmed and legacy entries remain logically Active until ended, archived or acknowledged for exit. Pending, Published, Failed, TimedOut and Unknown exit attempts do not establish physical location. This read never quotes, pays or opens a gate. V1 remains available.

### Device capture and operation identity

`POST /api/lpr-signalr/vehicle-detected` accepts `Content-Type: application/json` without a JWT, cashier session, `X-Lpr-Device` or `X-Lpr-Key`. Only this action changes. For either direction the server uses the unique configured gate matching the reported `lprIp`. Credentials cannot override the gate or parking system. **Block production release until [trusted ingress](EXIT_BACKEND_REPORT.md#trusted-lpr-ingress) is enforced and verified.** Anyone who can reach this action can submit readings.

```json
{"lprIp":"10.55.199.198","vehicleNumber":"ABC1234"}
```

IP and raw plate are required strings up to 100 and 50 characters. The plate must contain a letter or digit. Senders can include an optional nonempty UUID for transport retries.

```json
{"lprIp":"192.0.2.77","vehicleNumber":"TEST 123","externalCaptureId":"50000000-0000-0000-0000-000000000001"}
```

Malformed JSON returns 400 and field validation errors return 422, including `Lpr.InvalidPlate` for an unusable plate. An unknown, invalid, ambiguous or changed gate mapping returns 403 `Lpr.Forbidden`. A vehicle lock failure or a changed unique ticket during authorization returns 409 `Lpr.Busy`. Persistence errors never authorize a fallback.

HTTP 202 example with a pending backend operation

```json
{
  "gateId":"10000000-0000-0000-0000-000000000002","vehicleNumber":"T E S T 123","vehicleNumberKey":"TEST123",
  "captureId":"60000000-0000-0000-0000-000000000001","duplicateOf":null,"automationMode":"Backend",
  "disposition":"BackendAccepted","reasonCode":null,"ticketId":"40000000-0000-0000-0000-000000000001",
  "operation":{"operationId":"60000000-0000-0000-0000-000000000001","captureId":"60000000-0000-0000-0000-000000000001",
    "source":"Lpr","ticketId":"40000000-0000-0000-0000-000000000001","gateId":"10000000-0000-0000-0000-000000000002",
    "commandId":"43","controllerId":2,"operationType":"Exit","status":"Pending","completionMode":"Hardware",
    "isAcknowledged":false,"ticketExited":false,"archived":false,"acknowledgedAtUtc":null,"publishedAtUtc":null,
    "ackStatusCode":null,"createdAtUtc":"2026-12-16T07:00:00Z","completedAtUtc":null,"retryAllowed":false,
    "requiresReconciliation":false,"reasonCode":null,"reasonMessage":null,"topic":"sub/network/2",
    "payload":"7B0002000000000000002BAEBEC1B17D","isAutomaticVisitorEntry":false,"entryRequestId":null}
}
```

HTTP 200 example for a denied business action

```json
{"gateId":"10000000-0000-0000-0000-000000000002","vehicleNumber":"T E S T 123","vehicleNumberKey":"TEST123","captureId":"60000000-0000-0000-0000-000000000002","duplicateOf":null,"automationMode":"Backend","disposition":"NotEligible","reasonCode":"BasePaymentRequired","ticketId":"40000000-0000-0000-0000-000000000001","operation":null}
```

Disposition values are FrontendAccepted (also entrance), BackendAccepted, OperationReused, DuplicateSuppressed, NotEligible and Rejected (InvalidExitGate). The display plate and comparison key differ. Capture, duplicate reference and ticket IDs are nullable GUIDs. Reason and operation are nullable. Pending, Published and Acknowledged operations return 202. Other dispositions and terminal results return 200. Inspect the nested status even on replay. A duplicate may identify the original attempt. Same external ID reuses its capture, even after capture archival. An attempt on another gate does not disclose its ID.

New operations have nullable `source` (Human, Lpr, MqttQr or MqttEntry) and `captureId` (Lpr only). Existing historical rows have null source. The original server LPR capture ID is its operation ID when a new command is accepted. Separate readings and reused operations can have different capture IDs. Use operation.operationId for status. GateMappingChanged and EntryControllerChanged are terminal dispatch failures. Gate.MappingBusy means a configuration write could not acquire its lock. Use a new requestId for a new intentional human action. A genuinely new camera reading can independently authorize a fresh operation immediately. No new financial transaction is implied by any LPR response.

### PR 15 capture identity and fresh attempts

Use a distinct `externalCaptureId` UUID for each observation and keep it stable for retries. The server checks the UUID at the resolved gate, including historical receipts under previous device IDs. One matching receipt must agree on gate, parking system and normalized plate fingerprint. Conflicting data or several possible originals return 409 `Lpr.CaptureConflict`. Replay protection survives a restart and raw capture archival. No new HTTP status, DTO or reason code was added.

| Result | Meaning for the caller |
|---|---|
| `DuplicateSuppressed` | An exact replay returns the original captureId and duplicateOf equal to that captureId, plus its original reason and any associated operation at its current status. No new operation, charge, renewal or actionable capture event. An earlier refusal remains a refusal on replay even if the ticket has since been paid. |
| `FrontendAccepted` | A fresh reading is available to the gate client for assisted validation. It grants no exit authorization. Entrance handling is unchanged. |
| `BackendAccepted` | The new captureId is the new operationId. Track its distinct decimal-string commandId. |
| `OperationReused` | An existing same-gate operation supplies the authoritative operationId. The observing capture has its own identity. No additional hardware command. Acknowledged means archive completion is still outstanding. |
| `NotEligible` | No command was authorized. Inspect reasonCode, for example BasePaymentRequired, SanctionPaymentRequired, OvernightPenaltyRequired, TicketNotFound, AmbiguousTicket or GateOperationPending. A conflicting gate's operation ID is withheld. |
| `Rejected` | An invalid Backend controller mapping returns InvalidExitGate. A new reading can be evaluated once mapping is valid. |

Each new UUID and each independently received request without a UUID gets a current-state evaluation. A matching plate and timestamp alone cannot establish replay. `LprExit:DuplicateCaptureWindowSeconds` retains its default 5 and startup validation for compatibility. It does not throttle exit evaluation or suppress fresh Frontend events. Without stable IDs the server cannot distinguish a transport retry from a new reading. A repeated unkeyed delivery after a terminal outcome can cause a second physical movement.

For example, capture A can return NotEligible with OvernightPenaltyRequired. After the cashier confirms payment, a replay of A returns DuplicateSuppressed with the original reason. A fresh capture B can immediately return BackendAccepted. If B times out, a new eligible capture C can authorize a different command on the same ticket. A late ACK for B can never complete C. The recovery worker never initiates C on its own.

Failed, TimedOut and Unknown remain terminal for the original operation. `GateFreshRequestRequired` still protects POST `/api/Gate/operations/{operationId}/retry` against retransmission. A historical LPR failure no longer blocks QR or legacy unkeyed exit requests. Only a stable human requestId identifies an HTTP replay after termination. Authorization, controller checks and ticket reservations still apply to every new attempt.

## Entry page backend · ENTRY-BE-001 through ENTRY-BE-006

These contracts take precedence over earlier entry notes below. All examples use synthetic IDs. Technical timestamps carry UTC `Z`. Subscription dates and ticket start times use the existing Cairo business clock. HTTP 400 covers malformed JSON and query binding. JWT-protected routes can return 401 for absent or invalid credentials and 403 for denied permissions. Authentication challenges may have an empty body. Business failures retain ProblemDetails with `type`, `title`, `status`, `detail`, `instance`, `traceId` and `errors[]`. Read `errors[0].code` and the localized message. The optional extensions below are top-level fields. A database conflict can return 409 `Common.Conflict` and a database outage can return 503 `Database.Unavailable`.

### Selecting and releasing a gate

`POST /api/auth/CheckGate` requires the authenticated login or gate JWT. Send JSON `{"gateId":"10000000-0000-0000-0000-000000000001"}`. User identity and role must match the current database record. Entrance and exit cashiers can select their own gate type. Assignment checks run before disclosure. The Supervisor assignment exemption remains. Admin and Supervisor gate selection supplies gate context without taking cashier occupancy. A successful response is HTTP 200 with the existing token, role, permissions array and peripheral object.

```json
{
  "token": "<signed JWT>",
  "roleName": "EntranceCashier",
  "permissions": ["GenerateTicket", "GetTickets"],
  "gateDevicePeripheral": {
    "pcIp": null, "lprIp": null, "hasPc": false, "hasLpr": false,
    "gateNumber": 1, "gateType": 1
  }
}
```

The IPs are nullable. Gate types 1 and 2 mean entrance and exit. Replace the active token on success. Same-gate replay within the same login preserves the grant and start time. Selecting that gate from a fresh login of the same cashier replaces the grant while preserving the start time. Token field names and request shape stay compatible.

| HTTP | Code | Meaning and additional fields |
|---|---|---|
| 403 | `Auth.Token.Invalid`, `Gate.RoleMismatch` | Missing authenticated identity, missing user, stale role or wrong gate type. No owner details. |
| 404 | `Gate.NotFound` | The requested gate does not exist. |
| 409 | `Gate.Assigned` | Another user has the assignment. No occupant details. |
| 409 | `Gate.UserAlreadyOccupiesAnotherGate` | `gateId` UUID and `gateNumber` integer identify the caller's existing gate. |
| 409 | `Gate.Occupied` | The requested gate is occupied. See below. |
| 409 | `Gate.ConcurrencyConflict` | Concurrent update or lock timeout. Refresh the selection. |
| 422 | `Validation.NotEmptyValidator` | Missing or empty gate ID. |
| 503 | `Gate.Select.Unexpected` | Token generation failed. No new occupancy is committed. |

```json
{
  "type": "about:blank#conflict", "title": "Conflict", "status": 409,
  "detail": "Gate is occupied by another user", "instance": "/api/auth/CheckGate",
  "traceId": "example-trace",
  "errors": [{"code":"Gate.Occupied","message":"Gate is occupied by another user","type":"Conflict","retryAfter":null}],
  "gateId": "10000000-0000-0000-0000-000000000001",
  "gateNumber": 1,
  "occupiedBy": {"userId":"20000000-0000-0000-0000-000000000001","displayName":"Cashier A"},
  "occupiedSinceUtc": "2026-12-16T09:00:00Z"
}
```

`occupiedBy` is null when an owner cannot be resolved. `occupiedSinceUtc` is independently nullable. Neither condition frees a gate.

`POST /api/auth/Logout` takes JSON `{}` and returns 204 with no body. Only the current cashier, gate and signed occupancy grant can release a gate. Replays, stale grants, pre-selection tokens, pre-upgrade tokens and temporary Supervisor logouts are harmless 204 responses. Missing identity or a role mismatch on release gives 403 `Gate.RoleMismatch`. Lock contention can give 409 `Gate.ConcurrencyConflict`. To release an existing legacy occupancy, the correct cashier must first select that same gate and use the refreshed JWT.

`POST /api/auth/SuperVisorLogin` accepts JSON `{"userName":"supervisor","password":"<credential>","gateNumber":1,"gateType":1}`. This credential exchange requires a database Supervisor. Success is the same 200 token structure with `roleName` equal to `Supervisor`, the account's permissions and the selected peripherals. The temporary token has no occupancy grant. Errors include 403 `Auth.InvalidCredentials` for invalid credentials or a different role, 404 `Gate.NotFound`, 422 `Validation.*` for invalid fields and 503 `Auth.SupervisorLogin.Unexpected`. Keep that JWT separate from the cashier session.

### Membership lookup

`GET /api/ParkingMemberships/IsMemberShip?VehicleNumber=ABC1234` requires a nonblank vehicle number. The existing public boolean remains available. Only an authenticated JWT with `GenerateTicket` receives the additional display data. No frontend change is needed for callers reading only `isExist`.

```json
{"isExist":true,"summary":{"name":"Example member","cardNumber":"00123456","vehicleNumber":"A B C 1234","endDate":"2027-01-31T23:59:59"}}
```

HTTP 200 for no match is `{"isExist":false,"summary":null}`. Multiple matching identities or a caller lacking summary access gets `{"isExist":true,"summary":null}` when a match exists. One expired member still returns true. Card and vehicle numbers are strings. Display stored values exactly. Comparison strips Unicode whitespace and folds only ASCII a–z. Arabic letters, digit scripts and punctuation stay distinct. Invalid input can produce 422 `Validation.NotEmptyValidator` or `Validation.NotNullValidator`. The existing automatic subscriber path and entry eligibility checks remain authoritative.

### Entry creation, attempts and recovery

All routes in the table require a signed JWT, `GenerateTicket` and gate context. The [existing ACK response](#ack-based-ticket-issuance) remains the shared schema. POST continues to return 202 with a status Location while in progress or acknowledged and 200 for a terminal result. GET returns 200 for any accessible state.

| Method and route | Parameters and scope |
|---|---|
| `POST /api/Ticket/AddTicketV2` | Multipart `clientRequestId` (nonempty UUID), `isSubscriber` (boolean), `vehicleNumber` (up to 50) and `cardNumber` (up to 100 for subscribers and 50 for visitors), both optional subject to gate and identity rules, `pricingSchemaId` (entrance tariff UUID), `expectedBasePrice` (required decimal for entrance-priced visitors), optional repeated `ticketsImages` and `scannerPhoto`. LPR/manual and scanner gate rules still apply. |
| `POST /api/Ticket/AddTicket` | Same legacy multipart contract. The expected price remains optional. Both creation routes apply the same duplicate checks. |
| `GET /api/Ticket/EntryRequests/by-client-request/{clientRequestId:guid}` | The original manual request UUID alone. Requires the original user and entrance gate, an existing EntranceCashier or Admin database role with ticket generation permission, and the correlated current operation. No uploads, price or body. |
| `GET /api/Ticket/EntryRequests/{entryRequestId:guid}` | Original gate and manual request owner. Existing hardware request reads remain available at the originating gate. |
| `POST /api/Ticket/EntryRequests/{entryRequestId:guid}/Attempts` | Same scope as request-ID status. JSON `{"attemptRequestId":"44444444-4444-4444-4444-444444444444"}`. Reuse that ID on transport replay. Use a fresh one only for a deliberate new attempt. |

A failed paid request recovered by either GET, or replayed with the same POST fingerprint, can return the following HTTP 200 body.

```json
{
  "entryRequestId":"11111111-1111-1111-1111-111111111111",
  "operationId":"22222222-2222-2222-2222-222222222222",
  "commandId":"9007199254740993","entryStatus":"AttemptFailed","status":"TimedOut",
  "isAutomatic":false,"isSubscriber":false,"ticketIssued":false,
  "paymentConfirmed":true,"paidAmount":20.00,"retryAllowed":true,
  "reasonCode":"GateAckTimeout","reasonMessage":"Gate opening was not confirmed. Ticket entry or exit was not recorded. You can request a new attempt.",
  "validExitDate":null,"entryConfirmationStatus":null,"isCashierCollected":null,
  "qrCode":null,"ticketId":null,"createdAt":null,"price":null,"ticketInfo":null
}
```

`commandId` is a decimal string. Optional reason fields describe the latest operation. Printable fields stay null until issued. See [issued and pending payloads](#ack-based-ticket-issuance) below. Same-key POST still verifies the original fields and file fingerprints. The new GET performs a repeatable read only. A 404 immediately after a lost response can race the original transaction. Keep the UUID and retry the GET with bounded backoff. Never infer permission to collect payment again from that result.

| HTTP | Code or behavior |
|---|---|
| 403 | Missing permission or `EntryActorRequired` when the authenticated user/gate context is incomplete. |
| 404 | `EntryRequestNotFound` covers missing, cross-user and cross-gate requests. A malformed route UUID does not match the route and returns routing 404. |
| 422 | `EntryClientRequestIdRequired` for the all-zero recovery UUID. POST validation remains `Validation.EntryClientRequestIdRequired`. See existing entry validation codes below. V2 also returns `BaseQuoteRequired`. |
| 409 | `VehicleAlreadyInsideParking` for an active normalized plate across gates and entry types. Existing subscriber identity conflicts retain `Subscriber.AlreadyInsidePark`, now 409. `VisitorCardAlreadyInUse` remains a conflict. |
| 409 | `EntryResourceReserved` for a reserved plate, subscriber, card, capture or busy identity lock. An acknowledged entry retains its reservation through the ticket commit. |
| 409 | `EntryPaidRequestPending` for a different confirmed positive, unissued request after reservation release. A single matching manual request owned by the same cashier at the same gate adds top-level `entryRequestId`. Otherwise the field is omitted. |
| 409 | `EntryClientRequestConflict` on a changed POST fingerprint or scope, `BaseQuoteChanged` on a changed price, and the existing operation and eligibility errors below. |

A controller-only visitor without a plate remains supported. Card protections continue. Physical vehicle duplication cannot be ruled out without a known identity. A successful exit removes the live-ticket conflict. A failed operation releases the controller. Retrying preserves the original payment, cashier, ticket ID, start date and QR identity and uses a fresh command ID.

### Outstanding entrance cash

`GET /api/Finance/gate-outstanding-balance?employeeUserId=20000000-0000-0000-0000-000000000001&pageNumber=1&pageSize=25` returns 200. The JWT and database must agree on the role and applicable permission. An EntranceCashier needs `GetTickets` and the current occupancy grant at the entrance gate. A Supervisor needs `CollectTickets` and a JWT scoped to the entrance gate. Both can read all employees there. This endpoint grants no settlement rights.

Optional `gateId` only asserts the JWT gate. Optional `employeeUserId` filters the transaction page and its totals. Both IDs must be nonempty UUIDs. Page numbers start at 1. Page size defaults to 25 and accepts 1–100. The product of page and size must fit a signed 32-bit integer. There is no date filter.

```json
{
  "gateId":"10000000-0000-0000-0000-000000000001","currency":"EGP",
  "totalOutstandingAmount":27.50,"totalPaymentCount":2,
  "settlementEligibleAmount":20.00,"reviewAmount":7.50,
  "employees":[
    {"employeeUserId":null,"employeeName":null,"paymentCount":1,"outstandingAmount":7.50,"settlementEligibleAmount":0,"reviewAmount":7.50},
    {"employeeUserId":"20000000-0000-0000-0000-000000000001","employeeName":"Cashier A","paymentCount":1,"outstandingAmount":20.00,"settlementEligibleAmount":20.00,"reviewAmount":0}
  ],
  "transactions":{
    "pageNumber":1,"pageSize":25,"employeeUserId":"20000000-0000-0000-0000-000000000001",
    "totalItems":1,"filteredOutstandingAmount":20.00,
    "data":[{
      "sourceRecordId":"75a714a3-3333-3333-3333-333333333333","ticketId":"75a714a3-3333-3333-3333-333333333333",
      "entryRequestId":"11111111-1111-1111-1111-111111111111","ticketNumber":null,
      "vehicleNumber":"ABC 1234","cardNumber":null,
      "employeeUserId":"20000000-0000-0000-0000-000000000001","employeeName":"Cashier A",
      "paymentGateId":"10000000-0000-0000-0000-000000000001",
      "paymentConfirmedAtUtc":"2026-12-15T22:30:00Z","businessDate":"2026-12-16","legacyDate":false,
      "amount":20.00,"pricingMode":"Enter","source":"PendingEntry","lifecycleStatus":"AttemptFailed",
      "settled":false,"ambiguous":false,"settlementEligible":true
    }]
  }
}
```

The full totals and employee groups always include every outstanding confirmed positive base payment attributed to this entrance gate across business dates. Finance V2 controls confirmation, suppression and settlement evidence. Explicit Exit pricing and sanctions are excluded at an entrance. Include all positive unsettled membership fees confirmed at this gate. Paid archive takes precedence over paid live ticket, then paid pending request. The payment ID stays equal to the reserved ticket ID through issuance and archival. The gate total equals employee balances and also equals eligible plus review amounts. The page is sorted by descending UTC confirmation time and then source ID. Empty pages return `data: []` and retain full totals.

Employee ID/name, vehicle, card, ticket number, entry request ID, confirmation time, business date, pricing mode and lifecycle status can be null. `ticketNumber` is the stored unique code once issued. Entry IDs appear only for matching gate requests owned by the reader or visible to a scoped Supervisor. The ID alone never grants access to the entry status API. Entrance source values are `PendingEntry`, `Ticket`, `Archive` and `Membership`. Lifecycle values are the pending request state, `Active`, `Exited` or `Archived`. `legacyDate` flags a missing UTC confirmation time. The cash drawer leaves that business date null. Daily ticket collection retains its separate fallback. Unattributed employees and ambiguous records remain visible for review. A missing payment gate cannot be assigned to any gate. Eligibility is advisory until the privileged settlement preview revalidates the full population.

Errors include 400 for malformed parameters, 401 for missing authentication, 403 `Finance.Forbidden` for insufficient role, permission or scope, and 422 `Finance.InvalidFilter` for empty IDs or invalid page bounds. Existing `GetTicketForEntry`, Finance V2, settlement and membership finance contracts are unchanged. Use the [frontend checklist](FRONTEND_INTEGRATION.md#entry-page-integration) for refresh and retry behavior.

## NPARK-HPR-001 · Pricing categories and grouped selections

Use numeric `pricingSchemeType` values 1 Entrance, 2 Subscription and 3 Exit. Duration values are 1 Days, 2 Hours and 3 Years. All IDs below are UUIDs. Only schemes carry financial terms. [Angular handover](FRONTEND_INTEGRATION.md#npark-hpr-001--angular-handover) covers client changes.

### Route matrix

A named permission requires the corresponding bearer claim. **Authenticated** includes the Entrance Cashier with `GenerateTicket` and `GetTickets`. No role or permission grants changed. Protected routes return 401 without authentication and 403 without permission. Malformed JSON, UUIDs and binding failures return 400. The last column lists operation-specific failures in addition to these common responses.

| HTTP method and route | Access | Request | Success | Compatibility and errors |
|---|---|---|---|---|
| POST `/api/PricingSchemeCategory/Add` | Create | `name, pricingSchemeType` | 200 Category | New. 409 duplicate, 422 invalid name/type |
| PUT `/api/PricingSchemeCategory/Update` | Update | `id, name` | 204 | New. 404 missing, 409 duplicate, 422 invalid ID/name or changed type |
| DELETE `/api/PricingSchemeCategory/Delete` | Delete | Query `Id` | 204 | New. 404 missing, 409 children, 422 empty ID |
| GET `/api/PricingSchemeCategory/GetAll` | Read | Optional numeric `pricingSchemeType` | 200 Category[] | New. 422 invalid numeric type. Includes empty parents |
| POST `/api/PricingSchema/create-enter-pricing-schema` | Create | `name, salary, categoryId?` | 200 Entrance creation DTO | Additive. 404 parent, 409 duplicate, 422 invalid input |
| POST `/api/PricingSchema/Add` | Create | Subscription or Exit body below | 204 | Optional parent. 404 parent, 409 grouped duplicate, 422 invalid input or standalone duplicate |
| PUT `/api/PricingSchema/Update` | Update | `id` and existing type-specific fields, optional `categoryId` | 204 | Omission preserves. 404 scheme/parent, 409 duplicate, 422 type/fields or standalone conflict on detachment |
| GET `/api/PricingSchema/GetAll` | Read | Page, search, sort and optional filters below | 200 Page of pricing rows | Additive. 400 unbindable type, 422 conflicting filters/empty UUID |
| GET `/api/PricingSchema/enter-price-schema-for-selection` | Authenticated | Optional `view` | 200 Entrance[] or Tree<Entrance> | Default array. 422 invalid view |
| GET `/api/PricingSchema/GetWithoudPagination` | Authenticated | Optional `view` | 200 Plan[] or Tree<Plan> | Original spelling and default array. 422 invalid view |
| GET `/api/PricingSchema/GetRepeated` | Read | Optional `view` | 200 Exit[] or Tree<Exit> | Default array. 422 invalid view |
| GET `/api/PricingSchema/GetOrder` | Read | No fields | 200 ordered Exit[] with `count` and category fields | Additive, one global order |
| POST `/api/PricingSchema/AddOrder` | Create | `orderSchema[]` below | 204 | Unchanged. 404 unknown leaf, 409 lock conflict, 422 incompatible leaf or position, 503 save failure |
| GET `/api/ParkingMemberships/GetAll` | ReadMemberships | Existing page/search/sort | 200 Page of memberships | Additive current-plan fields. Existing binding errors |
| GET `/api/ParkingMemberships/GetActiveMembership` | ReadMemberships | No fields | 200 current report row[] | Additive. Existing active predicate |
| GET `/api/ParkingMemberships/GetInactiveMembership` | ReadMemberships | No fields | 200 current report row[] | Additive. Existing expired predicate |
| GET `/api/ParkingMemberships/GetMembershipExpireNextSevenDays` | ReadMemberships | No fields | 200 current report row[] | Additive. Existing seven-day predicate |

NPARK-BE-MEMBERSHIP-05 now protects these three reports with ReadMemberships and a database-backed role check. Cashiers also need the active entrance session.

### Category requests and responses

POST Add accepts a trimmed nonblank name of up to 100 UTF-16 code units and a defined type.

```json
{"name":"Civilian","pricingSchemeType":1}
```

200 Category

```json
{"id":"10000000-0000-4000-8000-000000000001","name":"Civilian","pricingSchemeType":1,"childrenCount":0}
```

PUT Update renames only. Supplying a different `pricingSchemeType` fails. DELETE uses `?Id=10000000-0000-4000-8000-000000000001` and succeeds only when empty. Both successful writes return an empty 204 response.

```json
{"id":"10000000-0000-4000-8000-000000000001","name":"Civilian Vehicles"}
```

GET GetAll accepts `?pricingSchemeType=1`. Omission returns every type, sorted by type, name and ID.

```json
[
  {"id":"10000000-0000-4000-8000-000000000001","name":"Civilian Vehicles","pricingSchemeType":1,"childrenCount":1},
  {"id":"10000000-0000-4000-8000-000000000002","name":"Military","pricingSchemeType":1,"childrenCount":0}
]
```

### Pricing writes and naming

POST create-enter-pricing-schema body and 200 response

```json
{"name":"Passenger Car","salary":20,"categoryId":"10000000-0000-4000-8000-000000000001"}
```

```json
{"id":"11000000-0000-4000-8000-000000000001","name":"Passenger Car","salary":20,"pricingSchemeType":1,"isEnterPriceSchema":true,"categoryId":"10000000-0000-4000-8000-000000000001","categoryName":"Civilian Vehicles"}
```

POST Add for a subscription requires a valid daily window and duration. Days use `totalDays`, hours use `totalHours` and yearly plans represent one calendar year. POST Add for Exit requires hours. Omitted `pricingSchemeType` still resolves to Exit when `isRepeated=true` and Subscription otherwise. Explicit legacy flags must agree with the type. Entrance creation uses its own route.

```json
{"name":"Monthly","pricingSchemeType":2,"durationType":1,"totalDays":30,"startTime":"00:00:00","endTime":"23:59:59","price":500,"categoryId":"20000000-0000-4000-8000-000000000001"}
```

```json
{"name":"Hourly Rate","pricingSchemeType":3,"durationType":2,"totalHours":1,"price":10,"isRepeated":true,"categoryId":"30000000-0000-4000-8000-000000000001"}
```

On create, absent or null `categoryId` creates a standalone scheme. On PUT Update, send all current financial fields for the stored type, using `price` even for Entrance. Omitting the category keeps it, an ID assigns or moves it, and explicit null clears it. Type cannot change. An all-zero UUID is invalid. The following are three alternative bodies.

```json
{"id":"11000000-0000-4000-8000-000000000001","name":"Passenger Car","pricingSchemeType":1,"price":25}
```

```json
{"id":"11000000-0000-4000-8000-000000000001","name":"Passenger Car","pricingSchemeType":1,"price":25,"categoryId":"10000000-0000-4000-8000-000000000002"}
```

```json
{"id":"11000000-0000-4000-8000-000000000001","name":"Passenger Car","pricingSchemeType":1,"price":25,"categoryId":null}
```

Names are trimmed, compared using SQL Server collation, and stored without additional Unicode normalization. Parent names are unique within type. Children are unique by effective parent and name on create, rename and move, excluding the edited row. A standalone Entrance checks only standalone Entrance names. New standalone Subscriptions and Exit schemes check all standalone names. Detachment applies those same creation rules. An edit that starts and ends standalone intentionally keeps the previous unrestricted rename behavior. No standalone unique index was added. Duplicate display names make ID-based selection essential.

### Management and membership reads

`GET /api/PricingSchema/GetAll?pageNumber=1&pageSize=10&orderSort=0&searchText=Car&pricingSchemeType=1&categoryId=10000000-0000-4000-8000-000000000001` filters before counting. Defaults are page 1, size 10, newest first (0, oldest 1). Search matches scheme names. `standaloneOnly=true` selects null parents and conflicts with any category filter. Unmatched IDs return an empty page.

```json
{
  "currentPage":1,"pageSize":10,"totalPages":1,"totalItems":1,"hasPreviousPage":false,"hasNextPage":false,
  "data":[{"id":"11000000-0000-4000-8000-000000000001","name":"Passenger Car","pricingSchemeType":1,"categoryId":"10000000-0000-4000-8000-000000000001","categoryName":"Civilian Vehicles","price":20,"durationType":1,"totalDays":1,"totalHours":null,"startTime":null,"endTime":null,"isEnterPriceSchema":true,"isRepeated":false}]
}
```

Membership GetAll uses the same page envelope. A complete current list row follows. Each current report returns an array of rows with the same fields except `vehicleImage`, `startTime` and `endTime`. Both category fields are null for standalone plans. History, receipts and settlements keep the original transaction snapshots.

```json
{
  "id":"90000000-0000-4000-8000-000000000001","name":"Sample member","phone":"01000000000","nationalId":"10000000000001",
  "vehicleImage":[],"vehicleNumber":"TEST 1","cardNumber":"DEMO-01","createdAt":"2026-12-01T10:00:00","endDate":"2026-12-31T10:00:00",
  "startTime":"00:00:00","endTime":"23:59:59","pricingSchemeId":"22000000-0000-4000-8000-000000000001","pricingSchemeName":"Monthly",
  "pricingCategoryId":"20000000-0000-4000-8000-000000000001","pricingCategoryName":"Civilian"
}
```

### Operational reads

Omit `view` or pass `view=flat` for an array containing all eligible leaves, including categorized ones, with the exact leaf keys shown below. `view=tree` returns the entire partition in one request. Values are case-insensitive. Blank, repeated or unknown values fail validation. Category ordering uses ordinal name then UUID. Children, standalone schemes and flat results use SQL name then ID. There is no paging or lazy expansion. A category contains only `id`, `name` and `children`.

GET enter-price-schema-for-selection?view=tree

```json
{
  "pricingSchemeType":1,
  "categories":[{"id":"10000000-0000-4000-8000-000000000001","name":"Civilian Vehicles","children":[
    {"id":"11000000-0000-4000-8000-000000000001","name":"Passenger Car","salary":20,"pricingSchemeType":1}
  ]}],
  "standaloneSchemes":[{"id":"11000000-0000-4000-8000-000000000002","name":"VIP","salary":100,"pricingSchemeType":1}]
}
```

GET GetWithoudPagination?view=tree

```json
{
  "pricingSchemeType":2,
  "categories":[{"id":"20000000-0000-4000-8000-000000000001","name":"Civilian","children":[
    {"id":"22000000-0000-4000-8000-000000000001","name":"Monthly","price":500,"durationType":1,"durationValue":30,"pricingSchemeType":2}
  ]}],
  "standaloneSchemes":[]
}
```

GET GetRepeated?view=tree uses the same `PricingScheme.EligibleForExit` predicate as flat mode.

```json
{
  "pricingSchemeType":3,
  "categories":[{"id":"30000000-0000-4000-8000-000000000001","name":"Civilian","children":[
    {"id":"33000000-0000-4000-8000-000000000001","name":"Hourly Rate","price":10,"durationType":2,"totalHours":1,"isRepeated":true,"pricingSchemeType":3}
  ]}],
  "standaloneSchemes":[]
}
```

Empty Entrance tree and the corresponding flat response

```json
{"pricingSchemeType":1,"categories":[],"standaloneSchemes":[]}
```

```json
[]
```

POST AddOrder replaces one global sequence with positive, distinct positions. Only leaf IDs are valid. GET GetOrder stays flat, ordered by `count`. Standalone rows have null `categoryId` and `categoryName`.

```json
{"orderSchema":[{"pricingSchemaId":"33000000-0000-4000-8000-000000000001","count":1}]}
```

```json
[{"id":"33000000-0000-4000-8000-000000000001","name":"Hourly Rate","categoryId":"30000000-0000-4000-8000-000000000001","categoryName":"Civilian","pricingSchemeType":3,"price":10,"durationType":2,"totalHours":1,"isRepeated":true,"count":1}]
```

### ProblemDetails

Read the stable code from `errors[].code`. Messages use the existing English and Arabic resources. FluentValidation adds `Validation.`. Database deadlocks and concurrency conflicts retain the shared 409 mapping. Other database failures retain the infrastructure mapping. Unexpected exceptions on these pricing and current membership paths return a generic localized message. For example, an unexpected read failure returns 500 with `Unknown.Exception` and no internal diagnostic text.

| Status | Codes |
|---|---|
| 404 | `PricingCategory.NotFound`, `PricingScheme.NotFound` |
| 409 | `PricingCategory.Name.AlreadyExists`, `PricingCategory.Delete.HasChildren`, `PricingScheme.Name.AlreadyExistsInCategory`, `EnterPriceSchema.Name.AlreadyExists` |
| 422 | `Validation.PricingCategory.Name.Invalid`, `Validation.PricingCategory.Type.Invalid`, `PricingCategory.Type.Immutable`, `PricingCategory.TypeMismatch` |
| 422 | `Validation.PricingScheme.CategoryId.Invalid` for writes, `PricingScheme.CategoryId.Invalid` for GetAll, `PricingScheme.SelectionView.Invalid`, `PricingScheme.CategoryFilter.Conflict` |
| 422 | Existing general standalone duplicate `Validation.AsyncPredicateValidator`, existing type/price/duration checks including `PricingScheme.Type.Immutable` and `Validation.PricingScheme.Fields.Invalid` |

```json
{
  "type":"about:blank#conflict","title":"Conflict","status":409,
  "detail":"A pricing scheme with this name already exists in this category.",
  "instance":"/api/PricingSchema/Update","traceId":"sample-trace",
  "errors":[{"code":"PricingScheme.Name.AlreadyExistsInCategory","message":"A pricing scheme with this name already exists in this category.","type":"Conflict","retryAfter":null}]
}
```

## FIN-021 operational pricing configuration

`GET /api/ParkingConfiguration/Operational` takes a bearer token and no parameters or request body. A successful `200` response contains exactly two fields and carries `Cache-Control: no-store`.

```json
{ "gateId": "33333333-3333-4333-8333-333333333333", "priceType": 1 }
```

`gateId` is the authenticated gate UUID. Numeric `priceType` comes from that gate's linked configuration. `0` means Entrance Pricing and `1` means Exit Pricing. Client-supplied gate and configuration IDs cannot change the selection. The endpoint requires the existing `GetTickets` permission, a matching token and stored role, and a valid gate. EntranceCashier operates at an entrance, ExitCashier at an exit, and Supervisor at either gate type.

Missing or invalid authentication returns `401`. Missing permission, an unauthorized role, or a missing, stale or incompatible gate returns `403` (handler code `Configuration.GateForbidden`). An unavailable configuration or unsupported mode returns `409 Configuration.OperationalUnavailable`. Never infer a mode from failure. Administrative `Get` and `Update` still require `Read` and `Update` respectively. `Get` returns `gracePeriodMinutes: null` when the optional grace period is unset. No role grants changed.

## Finance V2 · 15 December 2026

`POST /api/Ticket/VerifyBasePayment` is a read-only query. Send JSON `{ "ticketId": "<UUID>", "expectedBasePrice": 30 }` with `GetTickets` as the original operating cashier at the payment gate. A successful response is 200 with `ticketId`, `status` (`Confirmed`), `source` (`Ticket` or `Archive`), `amount`, `cashierId`, `gateId`, `paymentConfirmedAtUtc` and `pricingMode`. See the [exact contract and recovery decisions](FINANCE_V2_HANDOVER.md#base-payment-recovery) for 401, 403, 404, 409 and 422 handling. Empty success responses on both collection endpoints remain 204. An archived ticket can still return 404 to a collection attempt. Never use a write as a recovery probe.

Access changes require a coordinated client rollout. The global entry and exit admin overviews require Admin with both `GetTickets` and `ViewMembershipFinance`. The ticket report requires Admin with `ViewMembershipFinance`. Other `GetDetails` users are restricted to their token gate. `GetTicketForExit` is restricted to exits at the token gate. Unauthenticated or unprivileged legacy collection requests can fail before reaching the command handler. The three [legacy settlement success contracts](FINANCE_V2_HANDOVER.md#legacy-compatibility) are unchanged. Missing attribution or inconsistent evidence can prevent automatic handover. `BasePayment.Unverified` (409) also blocks pricing or confirmation when prior payment evidence conflicts.

The Finance payment and employee views require a supervisor with the applicable gate/office permission or Admin with `ViewMembershipFinance`. Parking settlement history, lookup and replay stay with the originating supervisor at the original gate. No permission or role is added.

The [wire schemas, examples and status codes](FINANCE_V2_HANDOVER.md) are authoritative for the new endpoints. The existing AddTicket and CollectCashier contracts remain available. `AddTicketV2` requires `expectedBasePrice` for entrance tariffs. `CollectCashierV2` requires it for every confirmation. An omitted legacy amount does not bypass server price and state checks.

| Path under `/api/Finance` | Purpose |
|---|---|
| GET `payments/explorer`, `settlements/explorer`, `balances` | Current reconciliation surfaces as revised in DASHBOARD-03 |
| POST `settlements/preview`, `settlements` | Read-only selection review and atomic parking confirmation |
| GET `settlements`, `settlements/{id}`, `settlements/by-request/{requestId}` | The signed-in supervisor's V2 settlement-date history and receipt recovery at this gate |

The supervisor report accepts the new batch type 4. Classify individual payments using `financialItemType`. The current-state response includes `outstandingScope` and `outstandingGateId`. Administrative ticket reports and tariff changes now require the permissions detailed in the handover. Supervisor collection always requires Supervisor and `CollectTickets`. The original daily and sanction calls are still independent.

## Membership lifecycle and finance

Use the membership access and card rules at the top of this document with these lifecycle and legacy finance routes. The [frontend handoff](FRONTEND_INTEGRATION.md#membership-payments-and-settlement) includes complete wire models, examples, retry handling and release steps. Use a bearer token for every route in this table. A permission means an exact `permission` claim. Settlement also requires the Supervisor role.

| Method and path | Access | Contract |
|---|---|---|
| GET `/api/PricingSchema/GetWithoudPagination` | Existing selection access | Adds `price`, `durationType`, `durationValue` to each Subscription option. |
| POST `/api/ParkingMemberships/Add` | CreateMemberships | **Breaking.** Multipart profile plus quote and client UUID. Paid plans require explicit confirmation. Returns 200 with a receipt, previously 204. |
| PUT `/api/ParkingMemberships` | UpdateMemberships | **Breaking.** Multipart profile only. Plan ID may be absent or unchanged. Returns 204. |
| POST `/api/ParkingMemberships/{id}/Renew` | RenewMemberships | New JSON renewal with quote, UUID and exact current expiration. Returns a receipt. |
| GET `/api/ParkingMemberships/{id}/History` | ReadMembershipHistory | Paged creation and renewal snapshots, including free events. |
| GET `/api/ParkingMemberships/transactions` | ViewMembershipFinance | Paged payments and totals over the filtered payment period. |
| GET `/api/ParkingMemberships/settlements/unsettled` | Supervisor + SettleMemberships | Positive, unsettled payments with the same optional gate as the caller. |
| POST `/api/ParkingMemberships/settlements/preview` | Supervisor + SettleMemberships | Validate one employee's selection and show total and stale IDs. Read only. |
| POST `/api/ParkingMemberships/settlements` | Supervisor + SettleMemberships | Confirm one selection and expected total with a stable UUID. |
| GET `/api/ParkingMemberships/settlements` | Supervisor + SettleMemberships | Paged batches, lines and totals by settlement day, scoped to the same optional gate. |
| GET `/api/ParkingMemberships/settlements/{id}` | Supervisor + SettleMemberships | One scoped settlement with exact lines. |
| GET `/api/reports/membership-revenue` | ViewMembershipFinance | Payment report for the system. |
| GET `/api/reports/membership-employees/{id}/collections` | ViewMembershipFinance | Payment report for the route employee. |
| GET `/api/reports/membership-supervisors/{id}/settlements` | ViewMembershipFinance | Settlement report for the route supervisor across scopes. |
| GET `/api/reports/membership-history` | ViewMembershipFinance | Paged lifecycle report across memberships. |
| Former GET `/api/Dashboard` | Removed | Use V2 finance and membership summaries as described above. |

All new successes return HTTP 200. An accepted retry returns the original operation result. For current settlement state read the ledger. Responses use numeric enums and camel case. Errors follow the existing ProblemDetails convention with stable `errors[].code` values. Middleware authentication and binding failures can use their own default responses.

Existing GET paths under `/api/ParkingMemberships` keep their parameters. The entry page update above adds the optional subscriber summary to `IsMemberShip`. `GetAll`, `GetCardSummary`, `IsMemberShip`, `membership-exists` and `check-by-card-number` retain their lookup semantics. `GetActiveMembership`, `GetInactiveMembership` and `GetMembershipExpireNextSevenDays` use the Cairo clock and the exact expiration boundary. See the gate settlement section above for the updated supervisor workflow and cutover restrictions.

## NPARK-LPR-001 vehicle numbers

`POST /api/lpr-signalr/vehicle-detected` and the existing `lprVehicleDetected` SignalR event return the same display value in `vehicleNumber`. Examples include `أبج 123` → `أ ب ج 123`, `abc123` → `a b c 123` and `أبج١٢٣` → `أ ب ج ١٢٣`. Formatting separates individual Unicode letters and contiguous decimal digit groups. It removes whitespace, punctuation and unsupported symbols while retaining letter case, digit representation and character order. `LprCapture.VehicleNumber` stores the original request value.

Vehicle identity ignores Unicode whitespace and folds English ASCII letter case. Punctuation, digit systems, Arabic letter differences and character order remain significant. An empty comparison key matches no plate. The dedicated membership route and the vehicle predicate in the general membership route both use exact identity matching. Membership existence still includes expired memberships. Entry eligibility and B2 authorization check validity and ambiguity separately. Both exit validation routes use exact plate matching with the established QR and card precedence in free-text exit validation. Vehicle predicates in search and reporting continue to use literal substring matching.

SQL Server applies the same character mapping through parameterized EF Core queries using `TRANSLATE`, `REPLACE` and expression-level `Latin1_General_100_BIN2` collation. Database and column collations retain their existing settings. The LPR response and event are presentation data. For the known Angular integration issue involving punctuated reads, see the [LPR frontend review](FRONTEND_INTEGRATION.md#npark-lpr-001-vehicle-numbers).

## ACK-based ticket issuance

| Route | Input | Successful response |
| --- | --- | --- |
| `POST /api/Ticket/AddTicket` | `multipart/form-data` with a non-empty UUID `clientRequestId`, `vehicleNumber`, `isSubscriber`, `cardNumber`, `pricingSchemaId`, repeated `ticketsImages` and optional `scannerPhoto` as applicable | `202` plus `Location` while pending or acknowledged. `200` on replay of a finished attempt, including failed attempts. |
| `GET /api/Ticket/EntryRequests/{entryRequestId}` | Entry request UUID | `200` with the current status and the committed result if issued. |
| `POST /api/Ticket/EntryRequests/{entryRequestId}/Attempts` | JSON `{"attemptRequestId":"<uuid>"}` | `202` plus `Location` for an ongoing attempt or acknowledged completion. `200` for a finished attempt or an issued request. |

All three routes require JWT authentication, `GenerateTicket` and a gate claim. Manual reads and retries require the original gate and operator. Automatic reads and explicit retries are available to operators with `GenerateTicket` at the originating gate. The server always resolves the controller from the registered gate. Required scanner photos and vehicle data depend on the gate. Entrance Pricing requires an Entrance `pricingSchemaId` for visitors. The server uses its stored amount. Subscribers can identify the membership by card or vehicle, and when both are supplied they must agree.

```json
{
  "entryRequestId": "11111111-1111-1111-1111-111111111111",
  "operationId": "22222222-2222-2222-2222-222222222222",
  "commandId": "101",
  "status": "Pending",
  "entryStatus": "InProgress",
  "isAutomatic": false,
  "isSubscriber": false,
  "ticketIssued": false,
  "paymentConfirmed": true,
  "paidAmount": 20,
  "retryAllowed": false,
  "reasonCode": null,
  "reasonMessage": null,
  "validExitDate": null,
  "entryConfirmationStatus": null,
  "isCashierCollected": null,
  "qrCode": null,
  "ticketId": null,
  "createdAt": null,
  "price": null,
  "ticketInfo": null
}
```

`Location: /api/Ticket/EntryRequests/11111111-1111-1111-1111-111111111111` identifies the resource. The response may carry an absolute URL. After a lost response, recover by client UUID first. Any POST replay must reuse `clientRequestId` with the exact fields and uploads. A completed response keeps the status and payment fields and provides the original issuance data:

```json
{
  "status": "Completed",
  "entryStatus": "Issued",
  "ticketIssued": true,
  "ticketId": "75a714a3-3333-3333-3333-333333333333",
  "createdAt": "2026-12-01T23:59:59",
  "validExitDate": "2026-12-01",
  "price": 20,
  "entryConfirmationStatus": "Confirmed",
  "ticketInfo": "75A714A3C3",
  "qrCode": "<base64 PNG>",
  "isCashierCollected": true,
  "retryAllowed": false
}
```

Subscribers have an eight-character `ticketInfo`, an empty `qrCode`, zero price and `isCashierCollected: true`. Exit Pricing visitors start at zero with `paymentConfirmed: false` and `isCashierCollected: false`. A terminal timeout example keeps `ticketIssued: false`, `ticketId: null` and `qrCode: null`, with `status: "TimedOut"`, `entryStatus: "AttemptFailed"`, `retryAllowed: true`, `reasonCode: "GateAckTimeout"` and the original `paymentConfirmed` and `paidAmount`. Use a new `attemptRequestId` for each deliberate retry. Replay the same attempt UUID after a transport failure. The entry retry endpoint returns the current state for acknowledged and issued requests. The separate gate retry endpoint continues to retry database completion of acknowledged gate operations.

| HTTP status | Examples |
| --- | --- |
| `400` | Malformed request or UUID rejected by model binding. |
| `401`, `403` | Missing or invalid JWT, missing permission, or no authenticated actor/gate context. |
| `404` | `EntryRequestNotFound` for missing requests or mismatched entry ownership or gate, `PricingSchema.NotFound`, `Subscriber.Card.NotFound`. |
| `409` | `EntryClientRequestConflict`, `EntryAttemptInProgress`, `EntryResourceReserved`, `EntryControllerChanged`, `EntryCaptureUnavailable`, `EntrySubscriberIdentityMismatch`, `GateOperationPending`, `EntryNotAuthorized`. |
| `422` | `Validation.EntryClientRequestIdRequired`, `EntryAttemptRequestIdRequired`, `EntryInvalidImage`, `ScannerPhoto.RequiredForScannerGate`, `VehicleNumber.RequiredForLPR`, `Configuration.PricingSchema.Missing`, `EnterPriceSchema.InvalidForEnterTicket` or expired subscriber eligibility. |
| `503` | `Database.Unavailable`. Replay with the same request identity after service recovers. |

Terminal operation reason codes include `GateExecutionFailed`, `GateBusy`, `GateRejected`, `GateDispatchTimeout`, `GateAckTimeout`, `GateDeliveryUnknown` and `EntryControllerChanged`. Render `reasonMessage` or localized Problem Details messages for the selected language. The new issuance flow never calls `Gate/open` from the client. The existing Entry call remains available for pre-upgrade pending tickets. Manual gate opening is a separate operator action. `GateOperationStatusChanged` adds `entryRequestId` and leaves `ticketId` null for new entry attempts until completion. `TicketAdded` includes `entryRequestId` and the automatic indicator.

Financial responses expose `pendingEntryPayments`; the supervisor collections report also exposes `settledPendingEntryPayments` and their totals while issuance is unresolved. The uncollected entrance response includes `totalPaymentCount` and `totalUncollectedAmount`, which include pending payments. Collection line details for payments settled before issuance use `source: "PendingEntryPayment"` and an empty `ticketUniqueCode`. The source ID is a financial reference and cannot be used to admit or exit a vehicle.

## Pricing categories

Pricing DTOs return the numeric field `pricingSchemeType`. The values are `1` Entrance, `2` Subscription and `3` Exit. The independent configuration field `priceType` still uses `0` for Entrance collection and `1` for Exit collection.

| Route | Request or filter | Success and result |
| --- | --- | --- |
| `POST /api/PricingSchema/create-enter-pricing-schema` | `{"name":"Private Car","salary":20}` | `200`, with `id`, `name`, `salary`, `isEnterPriceSchema` and `pricingSchemeType: 1`. Requires the `Create` permission. The endpoint assigns the category. |
| `POST /api/PricingSchema/Add` | Subscription or Exit request shown below | `204`. The `Create` permission applies. |
| `PUT /api/PricingSchema/Update` | Same category fields as creation, plus `id`. For Entrance, send `id`, `name`, `price` and optionally `pricingSchemeType: 1`. | `204`. The `Update` permission applies. |
| `GET /api/PricingSchema/enter-price-schema-for-selection` | — | `200` array of Entrance objects with `id`, `name`, `salary` and `pricingSchemeType`. |
| `GET /api/PricingSchema/GetWithoudPagination` | — | `200` array of Subscription objects with `id`, `name` and `pricingSchemeType`. |
| `GET /api/PricingSchema/GetRepeated` | — | `200` array of valid Exit objects with `id`, `name`, `durationType`, `price`, `totalHours`, `isRepeated` and `pricingSchemeType`. The `Read` permission applies. |
| `GET /api/PricingSchema/GetAll?pricingSchemeType=2&PageNumber=1&PageSize=10` | Optional category with the existing search, sort and paging parameters | `200`, with `currentPage`, `pageSize`, `totalItems`, `totalPages`, `data`, `hasPreviousPage` and `hasNextPage`. Each item keeps its existing fields and adds `pricingSchemeType`. The `Read` permission applies. |
| `POST /api/PricingSchema/AddOrder` | `{"orderSchema":[{"pricingSchemaId":"<exit-scheme-guid>","count":1}]}` | `204`. Requires `Create`. Positive input positions must be distinct. The backend stores positions starting at one in the submitted sort order. A scheme can appear at multiple positions. |
| `GET /api/PricingSchema/GetOrder` | — | `200`, with the existing order item fields and `pricingSchemeType`. The `Read` permission applies. |
| `POST /api/ParkingConfiguration/Update` | Existing configuration and gate fields. Omit the deprecated `pricingSchemaId`. | `204` in either pricing mode. A submitted `pricingSchemaId` is ignored. |
| `GET /api/ParkingConfiguration/Operational` | Token gate only | `200` with `gateId` and numeric `priceType`. See [FIN-021](#fin-021-operational-pricing-configuration). |
| `GET /api/ParkingConfiguration/Get` | — | Existing response with the deprecated `pricingSchemaId: null` and `pricingSchemaName: ""`. |
| Membership write routes | See the membership lifecycle section above | New purchases and renewals validate Subscription plans. Profile edits preserve the plan. |

```json
{"name":"Monthly Subscription","pricingSchemeType":2,"durationType":1,"totalDays":30,"price":500,"startTime":"00:00:00","endTime":"23:59:59"}
```

```json
{"name":"First Hour","pricingSchemeType":3,"durationType":2,"totalHours":1,"price":20}
```

The dedicated Entrance creation response has this shape. The representative ID below stands in for the generated scheme ID.

```json
{"id":"11111111-1111-1111-1111-111111111111","name":"Visitor","salary":20,"isEnterPriceSchema":true,"pricingSchemeType":1}
```

An Exit Order using that Entrance scheme returns HTTP `422` with this Problem Details payload. The trace ID varies by request.

```json
{
  "type": "about:blank#validation",
  "title": "Validation Error",
  "status": 422,
  "detail": "Select a valid hourly exit pricing scheme for each order position.",
  "instance": "/api/PricingSchema/AddOrder",
  "traceId": "<request-trace-id>",
  "errors": [
    {
      "code": "PricingScheme.Exit.Required",
      "message": "Select a valid hourly exit pricing scheme for each order position.",
      "type": "Validation",
      "retryAfter": null
    }
  ]
}
```

Subscription accepts `durationType: 1` with positive `totalDays`, `2` with positive `totalHours`, or `3` for one calendar year. The time window is required on API writes and must have an end later than its start on the same day. Exit accepts hourly duration with positive `totalHours`. Leave unrelated duration and time fields null or omit them. The Entrance fee is fixed and must remain positive when stored to two decimal places. Subscription and Exit prices can be zero.

For legacy creation, omitted or null `pricingSchemeType` maps a repeated hourly request to Exit and a non-repeated request to Subscription. A dedicated Entrance request always creates Entrance. The general route rejects explicit Entrance. Update always uses the stored category and rejects a different explicit category. The optional legacy flags `isEnterPriceSchema` and `isRepeated` must agree with the category whenever sent. They remain in existing responses.

| Status | Problem Details code or response |
| --- | --- |
| `400` | ASP.NET model-binding error for malformed JSON fields and invalid values of the `GetAll` category query parameter. |
| `401` / `403` | Missing authentication or the required permission. |
| `404` | `PricingScheme.NotFound` for an unknown membership, order, or update tariff ID. The ticket route retains `PricingSchema.NotFound`. The membership update uses `Membership.NotFound` for an unknown membership ID. |
| `409` | `PricingScheme.Exit.InvalidConfiguration` for a bad persisted exit tier, `PricingSchema.NotConfigured` when an elapsed stay requires a configured order, or `PricingScheme.Exit.OrderBusy` when a competing writer holds the lock. Retry a busy replacement. |
| `422` | `Validation.PricingScheme.Type.Invalid`, `Validation.PricingScheme.Type.Mismatch`, `Validation.PricingScheme.Fields.Invalid`, or `Validation.PricingScheme.Price.Invalid` for creation validation. Update errors include `PricingScheme.Type.Immutable`, `PricingScheme.Type.Mismatch`, `PricingScheme.Fields.Invalid` and `PricingScheme.Price.Invalid`. |
| `422` | `PricingScheme.Subscription.Required` and `PricingScheme.Exit.Required` for incompatible membership and order tariffs. `Validation.PricingScheme.Exit.DuplicatePosition` for duplicate positions. Ticket issuance retains `Configuration.PricingSchema.Missing` for a missing selected ID and `EnterPriceSchema.InvalidForEnterTicket` for a wrong category. |
| `503` | `PricingScheme.Exit.OrderSaveFailed` or `PricingScheme.Update.Failed` for a database write failure. |

Read the application codes from `errors[].code` in Problem Details. Ordinary Entrance tickets still send the selected `pricingSchemaId` on the ticket itself, and the backend takes the amount from that scheme. Subscriber tickets keep a zero base fee and can incur sanctions.

## Gate operations

`POST /api/Ticket/ExitTicket` takes the existing `{ "ticketId": "…" }` body. `POST /api/Gate/open` takes `{ "controllerId": "2", "operationType": "Entry", "ticketId": "…" }` or `{ "controllerId": "2", "operationType": "Manual" }`. Ticket-associated exit uses the ticket route. Controller IDs are unsigned 16-bit IDs from the gate's registered control value.

Both routes return an operation. HTTP 202 contains a `Location` header for the pending operation. HTTP 200 carries a terminal operation whose `status` identifies success or failure. Existing validation and authorization errors use the normal problem response. A pending hardware exit can return the following fields.

```json
{
  "operationId": "182c0b45-5c60-4b61-8ba7-847be44b048e",
  "ticketId": "d027285e-7301-473a-9586-e0ca6ee75e33",
  "commandId": "43",
  "controllerId": 2,
  "operationType": "Exit",
  "completionMode": "Hardware",
  "status": "Published",
  "isAcknowledged": false,
  "ticketExited": false,
  "archived": false
}
```

- `GET /api/Gate/operations/{operationId}` reads current state. `GET /api/Gate/operations` lists up to 100 recent matching operations. Filters include `ticketId`, `controllerId`, and `status`.
- Both authorization bodies accept optional `requestId`, a non-empty UUID generated once per deliberate gate action. Send the same UUID, body, and authenticated operator/gate when replaying an HTTP request with an uncertain response. Once accepted, its `operationId` is that UUID and replays return the same operation, including after termination or a gate remap. Reusing the UUID for different request details returns HTTP 409 with `GateRequestIdConflict`. Requests without a UUID retain active-operation deduplication. Only a UUID replay can identify a previously accepted request after unsuccessful termination. A different UUID submitted while the gate or ticket is reserved may receive HTTP 409. Handle the conflict and require a new operator action before sending another request.
- Hardware `Pending` and `Published` operations reserve the controller and, for ticket operations, the ticket. `Acknowledged` means hardware success is durable and ticket completion may still be pending. It reserves only the ticket. `Completed` indicates success. `Failed`, `TimedOut`, and `Unknown` are unsuccessful terminal attempts with `retryAllowed`, `requiresReconciliation`, `ticketExited`, and `archived` all false.
- `POST /api/Gate/operations/{operationId}/retry` attempts database completion for `Acknowledged` only. Terminal operations return HTTP 409 with `GateFreshRequestRequired`. Start another authorized attempt through the normal endpoint. A completed entry or exit remains protected against repeat execution.
- `POST /api/Gate/operations/{operationId}/reconcile-non-execution` is an optional audit action for `TimedOut` and `Unknown`. It requires a Supervisor at the selected gate and `{ "evidence": "…" }` with a verified reason. It records the actor, evidence, and time on the original attempt while preserving its status and reason code.
- Operation reads and actions require the authenticated gate. Gate-scoped clients receive `GateOperationStatusChanged` on `/hubs/notifications`. Treat events as refresh signals and handle duplicates. `TicketExited` follows archive commit. The existing QR capture notification can contain an operation ID while its terminal booleans are false.
- Clients must preserve `commandId` as a decimal string. For hardware operations, `topic` and `payload` describe the command destination and hex text. ACK and operation timestamps are UTC. Terminal failure responses include a stable `reasonCode` and a localized `reasonMessage`. Codes include `GateDispatchTimeout`, `GateAckTimeout`, `GateDeliveryUnknown`, `GateExecutionFailed`, `GateBusy`, `GateRejected`, and `GateExitMqttDisabled`.

### Software-confirmed exits

With `LprExit:AutomationMode=Frontend`, `GateOperation:EnableExitGateMqtt=false` makes an eligible exit commit and return HTTP 200 synchronously. `completionMode` is an additive string field with values `Hardware` and `Software`. The operation keeps its persisted controller, ticket, gate, operation, and command identifiers. Historical operations report `Hardware`.

```json
{
  "operationId": "182c0b45-5c60-4b61-8ba7-847be44b048e",
  "ticketId": "d027285e-7301-473a-9586-e0ca6ee75e33",
  "gateId": "a3e7b38d-31a7-499d-a58d-7b8c2b58f158",
  "commandId": "44",
  "controllerId": 2,
  "operationType": "Exit",
  "status": "Completed",
  "completionMode": "Software",
  "isAcknowledged": false,
  "ticketExited": true,
  "archived": true,
  "createdAtUtc": "2026-11-26T10:00:00Z",
  "publishedAtUtc": null,
  "acknowledgedAtUtc": null,
  "completedAtUtc": "2026-11-26T10:00:00Z",
  "ackStatusCode": null,
  "retryAllowed": false,
  "requiresReconciliation": false,
  "reasonCode": null,
  "reasonMessage": null,
  "topic": "",
  "payload": "",
  "isAutomaticVisitorEntry": false
}
```

An eligible incoming MQTT QR capture reports `isValidForExit: true`, `ticketExited: true`, `gateOpened: false`, `operationStatus: "Completed"`, and `workflowSucceeded: true`, with empty `openGateTopic` and `openGatePayload`. `GateOperationStatusChanged` and `TicketExited` follow the successful archive commit. A replay returns the committed operation without emitting new exit notifications. Software confirmation records a logical business exit. It provides no evidence of physical gate movement or vehicle departure.

## Eligibility and financial fields

Text and vehicle validations return `isValidForExit`, `reasonCode`, and an `eligibility` breakdown when an active ticket matches. `ScanTicket` provides the same assessment on its existing result. Important codes include `Eligible`, `TicketNotFound`, `TicketArchived`, `TicketAlreadyExited`, `AmbiguousTicket`, `InvalidExitGate`, `EntryNotConfirmed`, `BasePaymentRequired`, `SanctionPaymentRequired`, `OvernightPenaltyRequired`, and `GateOperationPending`. `existingOperationId` can identify an active reservation or an acknowledged operation completing the ticket. Historical unsuccessful attempts stay available through the operation listing. Authorization at the selected gate rechecks eligibility immediately before reservation.

`CalculateQrCodeTicketSalary` and `CalculateSalaryForSubscriberCommand` retain the original response properties. `totalSalary` is now the base fee. `basePrice` and `exceedPrice` describe assessed amounts. `totalPrice` adds them. `paidAmount` and `outstandingAmount` describe the confirmed balance. `quotedSanctions` is the catalog total for the selected IDs. `requiredOvernightAmount` stays zero for compatibility because there is no predetermined quote. `requiresOvernightPenalty` indicates that a new payment is due. `CollectCashier` optionally takes `expectedBasePrice` to check the amount the operator confirms.

### Confirm a sanction payment

On `OvernightPenaltyRequired`, get the available sanctions from `GET /api/Sanction/GetAll`. Select any existing sanction or combination whose total is positive. Use the same selection and amount for the cashier's confirmation.

Send the confirmed amount, the ticket's observed validity date, and one stable key for this payment action.

```http
POST /api/TicketExceedTransaction/Create
```

```json
{
  "ticketId": "a791f0ea-5823-4f94-9d35-97c19b08c964",
  "sanctionIds": ["d027285e-7301-473a-9586-e0ca6ee75e33"],
  "expectedAmount": 50,
  "expectedValidExitDate": "2026-11-23",
  "idempotencyKey": "payment-action-001"
}
```

A successful first renewal returns these fields.

```json
{
  "ticketExceedTransactionId": "182c0b45-5c60-4b61-8ba7-847be44b048e",
  "ticketId": "a791f0ea-5823-4f94-9d35-97c19b08c964",
  "exceedAmount": 50,
  "exceedPrice": 50,
  "ticketPrice": 20,
  "totalPriceAfterExceed": 70,
  "paidAmount": 70,
  "outstandingAmount": 0,
  "validExitDate": "2026-11-24",
  "paymentStatus": "Confirmed"
}
```

- `expectedAmount` is required for every new payment. The server totals the current catalog amounts and returns HTTP 409 with `Payment.AmountChanged` if confirmation no longer matches. Refresh the quote and obtain fresh confirmation.
- `expectedValidExitDate` records the date shown to the cashier. A stale date is rejected with HTTP 409 and `Payment.ValidityChanged`. When a renewal has already been recorded today, a different action must include refreshed validity to be accepted as an ordinary payment. A replay returns the original transaction even if validity has since changed.
- `idempotencyKey` is required for overdue renewal. Reuse it after lost responses, including after midnight. A new charge requires a new key and cashier confirmation. Conflicting selections or confirmed amounts for the same key return HTTP 409. Legacy keyless ordinary payment requests use a date-independent selection identity.
- The response returns the same QR and the original amount for a replay. Revalidate eligibility before calling `ExitTicket`. Supervisor settlement remains separate.

## Automatic entrance processing

- See the [current anonymous capture contract](#device-capture-and-operation-identity) for authentication, mapping errors, persistence and exit events. With B2 enabled, eligible entrance detections wait for the bounded Lock outcome before `lprVehicleDetected`. Gate lookup and Lock eligibility work the same way for direct and relayed requests.
- Existing endpoint authorization and request contracts remain in effect. The public `POST /api/Gate/open` still accepts the existing public operation choices. Gate operation responses and history can now include the string `LockCardButton` for a ticketless internal action. Persisted operation values are Entry 1, Exit 2, Manual 3, and LockCardButton 4. `commandId` remains a decimal string.
- Automatic visitor commands and gate-scoped `GateOperationStatusChanged` events include `isAutomaticVisitorEntry: true` and the entry request ID. An issued ticket's gate-scoped `TicketAdded` includes its ticket identity, initial data and the automatic indicator.
- The backend issues a normal unpaid visitor ticket under Exit Pricing, with the hardware UID, actor, entrance gate, original receipt's Cairo business date, and the latest capture at or before receipt from that gate and controller. If the latest capture was already claimed, the ticket uses only the card. The optional `LprCapture:MaxMatchingAgeSeconds` is disabled by default. Infrequent camera reads can leave a stale latest plate. Independent cashier and hardware visits may create two tickets where existing rules permit it.
- Under Entrance Pricing or when required scanner data, a valid actor, or an eligible controller is unavailable, the event is stored and acknowledged and issuance is rejected. Only correlated B1 success authorizes ticket creation. Terminal failures preserve the event and release the controller without automatic retransmission.
