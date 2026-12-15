# Finance V2 frontend handover

Use bearer authentication. The API consumes camel-case JSON except where multipart is specified. UUIDs are nonempty strings. Use decimal arithmetic or integer minor units, display two decimals, and post JSON numbers. Never derive the confirmation amount by summing one UI page. Treat dates as Cairo calendar dates in `YYYY-MM-DD` format. Technical timestamps are ISO 8601 UTC with `Z`. Examples use illustrative identities.

## Access and routes

| Method and path | Input | Success | Required authority |
|---|---|---|---|
| GET `/api/ParkingConfiguration/Operational` | No parameters | 200 `{ gateId: UUID, priceType: 0 \| 1 }` | Gate-scoped EntranceCashier, ExitCashier or Supervisor with `GetTickets` |
| POST `/api/Ticket/VerifyBasePayment` | BaseVerification | 200 BaseReceipt | Original cashier, role, payment gate and `GetTickets` |
| GET `/api/Finance/unsettled` | PaymentFilter query | 200 Page<PaymentLine> | Payment read |
| GET `/api/Finance/payments` | PaymentFilter query | 200 Page<PaymentLine> | Payment read |
| GET `/api/Finance/employees` | PaymentFilter query | 200 Page<EmployeeBalance> | Payment read |
| POST `/api/Finance/settlements/preview` | Selection | 200 Preview | Parking supervisor |
| POST `/api/Finance/settlements` | Confirmation | 200 Receipt, including exact replay | Parking supervisor |
| GET `/api/Finance/settlements` | Filter query | 200 History | Original parking supervisor and gate |
| GET `/api/Finance/settlements/{id}` | Settlement UUID | 200 Receipt | Original parking supervisor and gate |
| GET `/api/Finance/settlements/by-request/{requestId}` | Request UUID | 200 Receipt | Original parking supervisor and gate |

A parking supervisor has an authenticated Supervisor role, corresponding persisted role, `CollectTickets` and a valid gate. The gate and actor come from the JWT. A supervisor with `SettleMemberships` can read fees at the token's gate, including office fees when there is no gate claim. Office scope never includes parking. A supervisor with both permissions sees both categories in scope. An administrator can read across scopes and filter by gate when both the JWT and stored role are Admin and the token includes `ViewMembershipFinance`. Only supervisors can confirm parking. A gate filter cannot widen scope. A cashier cannot use these supervisor screens. Lookups outside ownership return 404. For system-wide reporting use the administrator payment view and the existing supervisor reports.

`from` and `to` are independently optional and inclusive. Omitting both includes all dates. `to` must precede 9999-12-31. Require `from <= to` when both are present. Payment views use the confirmation business date. History uses settlement business dates. A filter never expires an older payment. Page numbers start at 1, page size defaults to 25 and must be 1–100. Their product must fit a signed 32-bit integer. Pages beyond the end have empty data. Totals cover every matching row. Payments are ordered by descending confirmation time, category and ID, with undated legacy rows last. Employees sort by employee and gate. History sorts by descending settlement UTC then ID. Each read is consistent within one request. Refresh between handovers.

`payments` includes settled and unsettled receipts. `unsettled` and `employees` apply the outstanding filter first. An employee row is one employee and gate pair, with office memberships under a null gate. Null parking attribution means unknown. Do not enable confirmation for unknown employees, missing parking gates or ambiguous sources. A null settlement reference with `settled=true` can be historical. Never infer the status from ID presence alone.

## Wire schemas

`?` indicates an optional request property. `null` represents an unknown or inapplicable value. Unknown extra JSON fields never convey authority. Send category literals exactly as shown in POST bodies.

```ts
type UUID = string
type DateOnly = string
type UTC = string
type Money = number
type Category = "Base" | "Sanction" | "Membership"
type Mode = "Enter" | "Exit" | null
type Filter = {
  employeeUserId?: UUID, gateId?: UUID, from?: DateOnly, to?: DateOnly,
  pageNumber?: number, pageSize?: number
}
type PaymentFilter = Filter & { category?: Category }
type Breakdown = {
  baseCount: number, baseAmount: Money, sanctionCount: number, sanctionAmount: Money,
  membershipCount: number, membershipAmount: Money, transactionCount: number
}
type Revenue = Breakdown & {
  confirmedRevenue: Money, settledRevenue: Money, unsettledRevenue: Money
}
type Page<T> = {
  pageNumber: number, pageSize: number, totalItems: number, totals: Revenue, data: T[]
}
type EmployeeBalance = Breakdown & {
  employeeUserId: UUID | null, gateId: UUID | null, totalAmount: Money
}
type PaymentLine = {
  category: Category, sourceRecordId: UUID,
  source: "PendingEntry" | "Ticket" | "Archive" | "Sanction" | "Membership",
  referenceId: UUID, amount: Money, employeeUserId: UUID | null, gateId: UUID | null,
  paymentConfirmedAtUtc: UTC | null, businessDate: DateOnly | null, legacyDate: boolean,
  pricingMode: Mode, settled: boolean, settlementId: UUID | null, ambiguous: boolean
}
type PaymentKey = { category: "Base" | "Sanction", sourceRecordId: UUID }
type Selection = { employeeUserId: UUID, items: PaymentKey[] }
type Preview = {
  employeeUserId: UUID, gateId: UUID, eligible: boolean, transactionCount: number,
  totalAmount: Money, items: PaymentLine[], unavailable: PaymentKey[], alreadySettled: PaymentKey[]
}
type Confirmation = Selection & { requestId: UUID, expectedTotalAmount: Money }
type SettlementItem = PaymentKey & {
  ticketId: UUID, source: "PendingEntryPayment" | "Ticket" | "TicketArchive" | "TicketExceedTransaction",
  amount: Money, paymentConfirmedAtUtc: UTC | null, pricingMode: Mode
}
type Receipt = {
  settlementId: UUID, requestId: UUID, supervisorUserId: UUID, employeeUserId: UUID,
  gateId: UUID, settledAtUtc: UTC, businessDate: DateOnly, transactionCount: number,
  totalAmount: Money, items: SettlementItem[]
}
type History = {
  pageNumber: number, pageSize: number, totalItems: number, totalAmount: Money,
  transactionCount: number, data: Receipt[]
}
```

`totalItems` counts payments, employee/scope groups or batches according to the route. `transactionCount` counts individual payments. `referenceId` is the ticket or membership ID. A Base key is the reserved ticket UUID through issuance and archival. Sanction keys are payment transaction UUIDs, including overnight payments. Membership keys are membership transaction UUIDs. Never use a sanction catalog ID, the entry request ID, the displayed ticket code or the membership ID as the payment key.

## Handover and recovery

1. Load `GET /api/Finance/employees` without a date cutoff. Choose one employee and authorized scope. Load `GET /api/Finance/unsettled?employeeUserId=11111111-1111-4111-8111-111111111111&pageSize=50`. Keep selected keys across pages. Separate membership payments into the [existing membership flow](FRONTEND_INTEGRATION.md#membership-payments-and-settlement).
2. Preview one to 100 distinct parking keys. Preview returns the currently available subset and its total. Missing, invalid, out-of-scope, ambiguous and wrong-owner records appear together as `unavailable`. Already handed-over keys appear under `alreadySettled`. Only `eligible=true` permits confirmation. Preview reserves nothing.
3. Show the supervisor the exact keys, count and amount. Persist the unchanged confirmation and generated UUID before submission, tied to the current account and gate. Double-clicks must reuse that identity. Disable confirmation while a request is pending.
4. On 200 retain the receipt. Never add receipt amounts to customer revenue. Clear that selection and refresh balances. A new selection needs a new UUID and preview.
5. On timeout, disconnect, cancellation after send, unrecognized response or server error, mark the handover **outcome unknown**. Keep the selection frozen. Authenticate in the same scope and look up the original request. A 404 can precede a still-running commit. Retry only the original confirmation with the same UUID and amount. If access was lost, escalate for reconciliation. Never perform a second handover to resolve a missing HTTP response.

Preview body

```json
{
  "employeeUserId": "11111111-1111-4111-8111-111111111111",
  "items": [
    { "category": "Base", "sourceRecordId": "22222222-2222-4222-8222-222222222222" },
    { "category": "Sanction", "sourceRecordId": "33333333-3333-4333-8333-333333333333" }
  ]
}
```

Confirmation after an eligible preview of 55.00

```json
{
  "requestId": "44444444-4444-4444-8444-444444444444",
  "employeeUserId": "11111111-1111-4111-8111-111111111111",
  "items": [
    { "category": "Base", "sourceRecordId": "22222222-2222-4222-8222-222222222222" },
    { "category": "Sanction", "sourceRecordId": "33333333-3333-4333-8333-333333333333" }
  ],
  "expectedTotalAmount": 55.00
}
```

Example receipt from confirmation, replay or `GET /api/Finance/settlements/by-request/44444444-4444-4444-8444-444444444444`

```json
{
  "settlementId": "55555555-5555-4555-8555-555555555555",
  "requestId": "44444444-4444-4444-8444-444444444444",
  "supervisorUserId": "66666666-6666-4666-8666-666666666666",
  "employeeUserId": "11111111-1111-4111-8111-111111111111",
  "gateId": "77777777-7777-4777-8777-777777777777",
  "settledAtUtc": "2026-12-14T09:05:00Z",
  "businessDate": "2026-12-14", "transactionCount": 2, "totalAmount": 55,
  "items": [
    { "category": "Base", "sourceRecordId": "22222222-2222-4222-8222-222222222222",
      "ticketId": "22222222-2222-4222-8222-222222222222", "source": "TicketArchive",
      "amount": 30, "paymentConfirmedAtUtc": "2026-12-13T13:50:00Z", "pricingMode": "Exit" },
    { "category": "Sanction", "sourceRecordId": "33333333-3333-4333-8333-333333333333",
      "ticketId": "22222222-2222-4222-8222-222222222222", "source": "TicketExceedTransaction",
      "amount": 25, "paymentConfirmedAtUtc": "2026-12-13T13:51:00Z", "pricingMode": null }
  ]
}
```

## Errors

| HTTP | Reason and handling |
|---|---|
| 400 / 415 | Malformed body, binding error or content type. ASP.NET Core may return validation details keyed by field. |
| 401 / 403 | Missing or invalid login, missing permission or `Finance.Forbidden`. An authorization challenge may have no JSON. |
| 404 | `Finance.NotFound` for absent or inaccessible receipt, or unmatched route. |
| 422 | `Finance.InvalidFilter`, `Finance.InvalidSelection` or `Finance.ConfirmationRequired`. Use a nonempty request UUID and positive decimal(18,2) total. |
| 409 | `Finance.Unavailable`, `Finance.AlreadySettled`, `Finance.TotalChanged` or `Finance.SelectionChanged`. The batch failed as a whole. Review and preview again. |
| 409 | `Finance.RequestConflict`. A different actor, gate, employee, key set or total already used this ID. Stop and recover the original operation. |
| 429 / 5xx / transport failure | Respect retry delays. Resolve the original write outcome before initiating further handovers. |

```json
{
  "type": "about:blank#conflict", "title": "Conflict", "status": 409,
  "detail": "Review the selected total.", "instance": "/api/Finance/settlements",
  "traceId": "example-trace",
  "errors": [{ "code": "Finance.TotalChanged", "message": "Review the selected total.",
               "type": "Conflict", "retryAfter": null }]
}
```

## Base payment recovery

Use `POST /api/Ticket/VerifyBasePayment` with bearer auth and `Content-Type: application/json` for an **issued** ticket after a lost `CollectCashierV2` or legacy `CollectCashier` response. This read-only POST accepts the original amount in its body. It never charges, settles, recalculates, writes an archive, extends validity or opens a gate. A receipt proves the recorded payment. It gives no permission to exit and says nothing about later supervisor settlement.

```ts
type BaseVerification = { ticketId: UUID, expectedBasePrice: Money }
type BaseReceipt = {
  ticketId: UUID, status: "Confirmed", source: "Ticket" | "Archive",
  amount: Money, cashierId: UUID, gateId: UUID,
  paymentConfirmedAtUtc: UTC, pricingMode: "Enter" | "Exit"
}
```

Example request

```json
{ "ticketId": "22222222-2222-4222-8222-222222222222", "expectedBasePrice": 30 }
```

Example 200 after archival

```json
{
  "ticketId": "22222222-2222-4222-8222-222222222222",
  "status": "Confirmed", "source": "Archive", "amount": 30,
  "cashierId": "11111111-1111-4111-8111-111111111111",
  "gateId": "33333333-3333-4333-8333-333333333333",
  "paymentConfirmedAtUtc": "2026-12-14T08:15:00Z", "pricingMode": "Exit"
}
```

The JWT needs `GetTickets` and an operating cashier role matching the stored user and gate type. Enter requires EntranceCashier at the entry gate. Exit requires ExitCashier at the original payment gate in the ticket's parking system. An exit through a different lane never transfers ownership. A supervisor or administrator cannot recover another employee's payment. Neither operator nor gate can be supplied in the body.

| HTTP | Code or condition | Angular action |
|---|---|---|
| 200 | `Confirmed` | Match ticket, cashier, gate and amount against the saved attempt. Save one receipt using the ticket UUID. A later read can change `source` to `Archive`. Keep the same payment. |
| 400 / 415 | Invalid model, JSON or content type | Correct the request encoding. |
| 401 / 403 | Authentication challenge, missing permission or `Finance.Forbidden` | Sign back in as the original cashier at the original gate or escalate. Do not show another cashier's receipt. |
| 404 | `BasePayment.Unknown` | No issued ticket found. For entry preparation, use entry-request status. Never interpret this as permission to charge. |
| 409 | `BasePayment.Unpaid` | No confirmation observed in this read. An earlier write can still be in flight. Keep the attempt frozen until resolved. |
| 409 | `BasePayment.NoCharge` | A free ticket has no cash receipt. Verify the operational ticket status. |
| 409 | `BasePayment.AmountMismatch` | Stop and reconcile the original amount. Never guess another amount. |
| 409 | `BasePayment.Unverified` | Ambiguous lifecycle, incomplete evidence or conflicting records. Escalate for review. Some legacy confirmations cannot be proven. |
| 422 | `BasePayment.Invalid` | Require a nonempty ticket UUID and the original nonnegative decimal(18,2) amount. Zero is valid input. Only positive confirmed cash produces 200. |
| Timeout / 429 / 5xx | Outcome unknown | Retain the attempt and retry **verification only** with backoff. |

Before submitting, retain the ticket UUID, original amount, cashier and gate in the authenticated session's recovery state. Disable double submission. A 204 from the original confirmation completes it. After a lost response, refresh or concurrent archive, repeat the read above. Never retry a payment mutation to discover its outcome. If the original amount was never retained by a legacy client, reconcile with the responsible supervisor. No new base-payment request ID is introduced. This verifies the ticket's single base payment and cannot establish which HTTP attempt succeeded.

## FIN-021 · Choosing the visitor entry flow

The Angular entrance screen should call `GET /api/ParkingConfiguration/Operational` after gate selection and on a session or gate change. Reserve `/api/ParkingConfiguration/Get` for administrative use. Discard any stale result and require the returned `gateId` to match the active gate. A numeric zero is a valid mode. Check the value explicitly.

| `priceType` | Visitor entry form |
|---|---|
| `0` Entrance Pricing | Require a valid entrance `pricingSchemaId`. For `AddTicketV2` also send the displayed `expectedBasePrice`, including an explicit zero if applicable. |
| `1` Exit Pricing | Omit both `pricingSchemaId` and `expectedBasePrice` on `AddTicket` and `AddTicketV2`. The ticket starts unpaid. Quote and confirm at exit. |

Keep submission disabled while loading and after a timeout, unexpected mode, wrong gate, `401`, `403` or `409 Configuration.OperationalUnavailable`. Show a retry or sign-in action. Never fall back to Entrance Pricing. If the server rejects a stale selection, reload the applicable configuration before starting a new attempt. Preserve existing entry-request recovery and ACK requirements.

## Customer payment transition

Keep existing clients on their current URLs until the amount, retry and error tests below pass. No deployment flag silently changes the old payload requirements. New clients switch the two paths explicitly. Do not switch paths mid-request.

* `POST /api/Ticket/AddTicketV2` uses `GenerateTicket`, the entrance gate and a registered entrance cashier or administrator. Use multipart `clientRequestId` (UUID), optional `vehicleNumber` and `cardNumber` (max 50), `isSubscriber` (default false), `pricingSchemaId` (entrance tariff UUID), optional repeated `ticketsImages` files and `scannerPhoto`, and `expectedBasePrice`. Preserve configured LPR and scanner requirements. For a visitor charged at entry, send the displayed tariff amount including zero. Subscriber and exit-priced entry requests may omit it. A changed amount fails before payment or dispatch. Retain the request UUID and file contents across retries.
* The entry result is 202 with a Location while processing or acknowledged, and 200 for a resolved state. Poll `GET /api/Ticket/EntryRequests/{entryRequestId}`. An unsuccessful attempt can have `paymentConfirmed=true`. Keep that payment and use the existing `POST /api/Ticket/EntryRequests/{entryRequestId}/Attempts` with `{ "attemptRequestId": "<new UUID>" }` only when allowed. Print only after `ticketIssued=true`. The reserved payment ID may be visible in Finance before ticket issuance.
* `POST /api/Ticket/CalculateQrCodeTicketSalary` takes `{ ticketId: UUID, sanctionIds?: UUID[] }`. The subscriber variant `CalculateSalaryForSubscriberCommand` takes `{ cardNumber: string, sanctionIds?: UUID[] }`. Both require an ExitCashier at an exit gate in the ticket's parking system. Keep entry and exit gates distinct. A quote alone never confirms payment.
* `POST /api/Ticket/CollectCashierV2` requires the appropriate entrance or exit cashier and JSON `{ "ticketId": "22222222-2222-4222-8222-222222222222", "expectedBasePrice": 30 }`. Success and same-owner duplicate confirmation return 204. Explicit zero is valid for a zero quote. A missing amount returns 422 `BaseQuoteRequired`. An uncalculated quote can return 409 with the same code. `BaseQuoteChanged` and `BaseAlreadyPaid` return 409. Refresh the ticket before collecting any more cash. A pending entry, completed exit, archived ticket or gate reservation prevents an invalid write.
* `POST /api/TicketExceedTransaction/Create` uses ExitCashier. Send `{ ticketId: UUID, sanctionIds: UUID[], idempotencyKey: string, expectedAmount: Money, expectedValidExitDate: DateOnly }`. Retain a nonblank key up to 100 characters per ticket and action. Send the observed validity date even for ordinary sanctions. Legacy ordinary calls may omit the key or date subject to duplicate and renewal checks. Overnight renewals require both. Use the positive total of distinct selected catalog IDs once. A new overdue day requires a new confirmed action. A replay returns the same transaction ID and amount, with current ticket balances. Handle `Payment.ExpectedAmountRequired`, `Payment.AmountChanged`, `Payment.AmountMustBePositive`, `Payment.ValidityChanged`, `Payment.IdempotencyKeyRequired`, `Payment.IdempotencyConflict` and `Sanction.AlreadyApplied` as conflicts. Re-read state before a new decision.
* Ticket and tariff reads require authentication. Operational ticket reads use `GetTickets`. `GetTicketForExit` shows today's exit traffic for the token gate. `GetDetails` applies the token gate to the entry-gate filter and rejects another gate with 403, except for Admin with `ViewMembershipFinance`. Both `GetTicketsForEntryAdmin` and `GetTicketsForExitAdmin` require Admin, `GetTickets` and `ViewMembershipFinance`. `Ticket/Report` requires Admin with `ViewMembershipFinance`. Use traffic totals for operational activity and Finance for cash reconciliation. Sanction catalog writes use `Create`, `Update` or `Delete` respectively. Keep the seeded role mappings.

```ts
type EntryResult = {
  entryRequestId: UUID, operationId: UUID, commandId: string, status: string, entryStatus: string,
  isAutomatic: boolean, isSubscriber: boolean, ticketIssued: boolean, paymentConfirmed: boolean,
  paidAmount: Money, retryAllowed: boolean, reasonCode: string | null, reasonMessage: string | null,
  validExitDate: DateOnly | null, entryConfirmationStatus: string | null, isCashierCollected: boolean | null,
  qrCode: string | null, ticketId: UUID | null, createdAt: string | null, price: Money | null, ticketInfo: string | null
}
type Quote = {
  ticketId: UUID, enterDate: string, totalSalary: Money, basePrice: Money, exceedPrice: Money, totalPrice: Money,
  paidAmount: Money, outstandingAmount: Money, quotedSanctions: Money, requiredOvernightAmount: Money,
  validExitDate: DateOnly, reasonCode: string, requiresOvernightPenalty: boolean, isValidForExit: boolean,
  isExitValid: boolean, isCollectByCashier: boolean
}
type SanctionReceipt = {
  ticketExceedTransactionId: UUID, ticketId: UUID, exceedAmount: Money, exceedPrice: Money, paidAmount: Money,
  outstandingAmount: Money, validExitDate: DateOnly, ticketPrice: Money, totalPriceAfterExceed: Money,
  gateId: UUID, userCollectId: UUID, superVisorCollectorId: UUID | null, sanctionIds: UUID[],
  paymentStatus: string, paymentConfirmedAtUtc: UTC | null, createdAt: string, qrCode: string, ticketInfo: string | null
}
```

## Legacy compatibility

The three legacy POSTs still accept the existing empty body and return 200 with their existing line items and totals. All require Supervisor, `CollectTickets` and a valid gate. The stored supervisor role is checked on the server.

| Path | Population | Preserve from each successful response |
|---|---|---|
| `/api/Ticket/collect-enter-tickets` | Entrance base across dates, including paid pending entry | `transactionId`, `totalTicketsCollected`, `totalOriginalPriceCollected` |
| `/api/Ticket/CollectDailyTickets` | Current Cairo business day, base payments at the gate | `transactionId`, `totalPriceCollected` |
| `/api/TicketExceedTransaction/collect-exceed-transactions` | Sanctions across dates | `collectionTransactionId`, `totalExceedAmountCollected` |

Legacy response types retain their original field names. The local timestamps below represent business time. The settlement response is the result of that specific call.

```ts
type LocalTime = string
type DailyCollection = {
  transactionId: UUID, totalPriceCollected: Money, totalTicketsCollected: number,
  ticketCollectDetails: { collectedAt: LocalTime, ticketNumber: UUID, price: Money }[]
}
type LegacyCollector = { gateId: UUID, collectedBy: UUID, collectedName: string, collectedAt: LocalTime }
type LegacyEmployee = { responsibleUserId: UUID | null, responsibleUserName: string }
type EntryCollection = LegacyCollector & {
  transactionId: UUID, totalTicketsCollected: number, totalOriginalPriceCollected: Money,
  lines: (LegacyEmployee & { ticketsCount: number, totalOriginalPrice: Money })[],
  tickets: {
    ticketId: UUID, ticketUniqueCode: string, source: "Ticket" | "TicketArchive" | "PendingEntryPayment",
    responsibleUserId: UUID | null, startDate: LocalTime, endDate: LocalTime | null,
    collectedAt: LocalTime, originalPrice: Money, vehicleNumber: string | null, cardNumber: string | null,
    isSubscriber: boolean, gateId: UUID, exitGateId: UUID | null
  }[]
}
type SanctionCollection = LegacyCollector & {
  collectionTransactionId: UUID, totalExceedAmountCollected: Money, totalTransactionsCollected: number,
  lines: (LegacyEmployee & { transactionsCount: number, totalExceedAmount: Money })[],
  ticketExceedCollectDetails: (LegacyEmployee & {
    transactionId: UUID, ticketIdSnapshot: UUID, ticketUniqueCode: string,
    transactionCreatedAt: LocalTime, supervisorCollectedAt: LocalTime, ticketPrice: Money,
    ticketOldExceedPrice: Money, exceedAmount: Money, totalPriceAfterExceed: Money,
    vehicleNumber: string | null, cardNumber: string | null, isSubscriber: boolean
  })[]
}
```

The same gate lock, source identity and unique detail index protect both generations. A settled item is excluded from a later legacy collect-all. A V2 confirmation containing it fails atomically. `Tickets.NoneToCollect` and `Ticket.DuplicateHistory` are 409 outcomes for empty and conflicting legacy batches. A legacy call can include new arrivals and has no durable client replay key. Keep each successful response even when its sibling fails. Investigate unknown outcomes through existing reports. The V2 by-request route cannot recover a legacy collect-all. Disable the old submission buttons when enabling the selected batch screen.

## Frontend release tests

* Verify both modes using a cashier without `Read`, change gates between requests, and simulate a delayed response from the previous gate. Test missing or invalid configuration without preselecting a tariff or submitting a ticket.
* Discard the confirmation response, refresh, verify during exit and after archival, then after settlement and a tariff switch. Expect one receipt with identical original evidence. Test a second read after a second login by the same operator.
* Check missing/negative/overprecision amounts, zero, unpaid, nonexistent, conflicting evidence, incorrect amount, different cashier, another lane of the same type, another parking system, expired login and supervisor login. No error or uncertain state should automatically dispatch a payment.
* Assert the three legacy success payloads above, a V2-first race, a legacy-first race, and rejection of another gate's overview. Confirm an admin can reconcile payments but cannot preview, submit, list or recover a supervisor's parking receipts.


Test empty and multi-page selections, yesterday-only filters, unknown attribution, disabled membership selection, gate-free offices, wrong gate and changed login. Exercise same-ID retries in reverse order, changed totals, another supervisor winning between preview and submit, a lost response followed by reload, and a newly arrived payment excluded from replay. Verify receipt recovery after archival. Show payment and settlement periods separately, including Cairo midnight. Check that the legacy daily and sanction calls still preserve a successful half, show each transaction ID and report an unknown result independently. Test free and changed entry/exit quotes, ACK failure after payment, subscriber quotes, catalog changes and stale overnight dates. Never run the old paired calls alongside V2 for the same selection.
