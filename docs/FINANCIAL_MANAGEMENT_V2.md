# NPark financial management V2

[API and frontend handover](FINANCE_V2_HANDOVER.md) · [Migration](DATABASE_MIGRATION.md) · [Read-only diagnostics](PARKING_FINANCE_DIAGNOSTICS.sql) · [Verification](TEST_RESULTS.md)

## Source of truth

The customer pays once. The employee later transfers custody of the collected cash. A supervisor receipt records a handover and creates no new revenue. The application projects existing payment records instead of copying them into another revenue ledger. The key is the pair of payment category and source record ID.

| Category and stable ID | Representation | Employee and scope | Date |
|---|---|---|---|
| Base, reserved TicketId | Positive confirmed PendingEntryRequest until issued | Entry UserId and GateId | PaymentConfirmedAtUtc |
| Base, same TicketId | Paid or cashier-confirmed legacy Ticket, then TicketArchive | BasePaymentCashierId and BasePaymentGateId | BasePaymentConfirmedAtUtc |
| Sanction, transaction ID | Positive TicketExceedTransaction, confirmed or historical legacy, excluding assessed-only rows | PaymentCashierId and PaymentGateId, with the transaction's UserCollectId and GateId for legacy records | PaymentConfirmedAtUtc |
| Membership, transaction ID | MembershipTransaction for paid creation or renewal | ReceivedByUserId and optional GateId | Recorded BusinessDate and PaymentConfirmedAtUtc |

For a duplicated positive base identity, the archive takes precedence, then active, then the original confirmed entry request. Suppression checks all gates, employees and dates. A normally issued request contributes no second payment. If issuance left no confirmed successor, retain the original positive entry as `PendingEntry` with `ambiguous=true` for review. A positive explicit Paid status also remains visible if the cashier flag was lost. Unpaid quotes, NoCharge and assessed sanctions contribute no revenue. Contradictory records are evidence for investigation and cannot establish the final amount of any shortage. Conflicting live representations raise `ambiguous` and block handover pending review. A missing parking payment gate remains unknown. Ticket creator, entrance gate and exit gate cannot fill missing financial identities. Membership office is a valid scope distinct from unknown parking attribution.

The SQL projection joins immutable parking detail on `(FinancialItemType, SourceRecordId)`. An existing detail prevents re-collection even with a stale flag. A recorded collector or positive settled flag also blocks a second handover when old detail is absent. A conflict between these signals requires review. A settled flag by itself does not prove a historical handover took place. See the diagnostics before relying on historical totals. The report never changes the stored records.

`FinancialSources` uses EF projections, anti-joins, a union and a left join. Filtering, grouping, sums and pagination run in SQL. The finance query holds a serializable read across totals and data. A payment detail page loads at most 100 items. Preview and confirmation push the selected IDs into each applicable source query. Employee totals and the number of groups are combined in one SQL summary. Empty and out-of-range pages skip detail loading. Legacy collect-all operations still load the complete matching batch. The dashboard aggregates by payment gate, category, supervisor, subscriber status and settlement status. Operational vehicle counts use entry and exit events.

The payment overview can include review-only items. The screen must show their ambiguity. Cross-system gate mappings, incompatible pricing lanes, conflicting issued confirmations, lost cashier flags and mismatched immutable details are examples. The operational entry list and supervisor outstanding report check settlement evidence even if a stale flag would otherwise show money due. The dashboard reads financial aggregates in a serializable transaction. Vehicle traffic can change outside that read. Exit counts and duration statistics are aggregated in SQL.

## Payment integrity and time

New entrance confirmation validates the chosen tariff inside preparation, before any command is dispatched. Reuse the exact request and image content on replay. A failed hardware attempt retains the payment. Issuance transfers its amount, payment time and any collection to the ticket. A valid zero fee permits entry or exit without a positive financial item. Legacy `AddTicket` preserves its original fingerprint when the amount is omitted.

At exit the cashier must quote first. Quotation and confirmation use the same server calculator, gate configuration, tier ordering, grace and rounding rules. The transaction-owned ticket lock serializes them with sanctions. A price crossing a tier between quote and confirmation requires another quote. Confirmed fees are never recalculated. The exit operator may use another exit gate in the same parking configuration. The entry gate is required only for entrance collection. A paid visitor ticket cannot become a free subscriber ticket.

An issued ticket has a [read-only confirmation check](FINANCE_V2_HANDOVER.md#base-payment-recovery) under the original cashier and payment gate. A single serializable query reads the active and archive representations and requires exactly one. The handler also checks the entry request and any stored settlement detail within the transaction. It returns the recorded UTC time, mode and amount without consulting today's tariff. Conflicting evidence cannot be used to manufacture a new price or a new payment. No-charge, unknown and unpaid states do not constitute cash receipts.

Sanctions remain separate transactions. The existing ticket and idempotency key form their replay identity. Selection order does not matter. The accepted amount, cashier, gate, selection and recorded expected validity date must match. Earlier rows lack the new observed-date evidence. Their original expected date cannot be recovered. A keyed overdue payment extends validity through the current Cairo day once. Ordinary duplicate restrictions and the unique coverage guard remain. No elapsed-day multiplication applies. A replay after archival recovers the original payment identity. Cumulative balances reflect the current ticket.

Payment windows use `[StartOfDayUtc(from), StartOfDayUtc(to + 1))`. The configured default is Africa/Cairo. Keep that setting on every instance. A skipped midnight starts at the first valid minute, and an ambiguous midnight uses the earlier UTC instant. Hardware times with no unique instant remain unresolved. Existing local entry, exit and settlement timestamps stay in their original representation. New V2 receipts retain UTC settlement time as well as the existing local handover time.

When a payment timestamp is unavailable, use the historical local start date for active tickets, archived entrance tickets and archived tickets with unknown mode. Use local end date for archived exit-priced payments and creation date for sanctions. This is a reporting fallback only. Return `legacyDate=true` and a null confirmation timestamp. No timestamp is backfilled. Undated anomalies need review. A changed price configuration is independent of a recorded payment.

## Settlement lifecycle

1. A supervisor authenticates for a gate. Handlers validate the current persisted role, permission claims and gate. Membership office reads are separate. Cashiers cannot invoke supervisor actions.
2. Discovery includes all outstanding dates by default. Preview is read-only and releases its read transaction immediately. It omits unavailable amounts, gives conflicts by selected key and creates no reservation.
3. A confirmation selects 1–100 whole, distinct, positive Base or Sanction items for one gate and one employee. The fingerprint is SHA-256 over the actor, gate, employee, ordinal category and GUID-sorted keys, and invariant decimal total using G29. The UUID is unique across parking handovers. Membership identities remain in their existing namespace.
4. The serializable MediatR command obtains transaction-owned SQL Server application locks for request then gate. A legacy batch uses the same gate lock. Matching replay loads only the original header, line and detail snapshots. Different parameters conflict. Current scope and ownership are required before recovery. Existing source rows need not still be active.
5. For a new request, re-resolve all keys and validate the total. The shared writer loads tracked entities by source type, applies collection, builds immutable details and employee lines, and saves the header, lines, items and flags in one transaction. The header records the supervisor, gate, UTC/local times, request, fingerprint and totals. Each item records the payment, cashier, physical source, pricing mode and UTC confirmation when known. These rows are the financial audit record.
6. A failed business result rolls back through the existing transaction behavior. SQL uniqueness and row versions protect the final write, including against older writers. Concurrent issuance or archival can produce a retryable conflict. Retry the exact request after recovery checks. The existing transaction verifier covers uncertain commits. Recovery reads never create new revenue or handovers.
7. Parking V2 uses transaction type `ParkingBatch=4`. Historical reports split its details by category and recorded pricing mode. Legacy types 1–3 are preserved. An unknown-mode base payment contributes to the total without inventing an entrance or exit classification. Historical amount and identity come from immutable snapshots. Existing name labels may reflect current user records. A current-state report follows the latest representation.

## Metrics and periods

| Metric | Definition |
|---|---|
| Assessed customer amount | Ticket base price plus assessed sanctions. Catalog selections awaiting payment are quotes. |
| Confirmed customer revenue | Positive distinct confirmed base payments + independent confirmed sanctions + paid membership transactions. |
| Outstanding customer obligation | Assessed ticket total less credited base and sanctions, floored at zero. A future overdue selection has no assessed amount yet. |
| Unsettled employee balance | Confirmed funds awaiting handover, grouped by actual employee and payment scope. |
| Settled revenue | Portion of the same payment-date population currently settled, even when the handover occurs later. |
| Settlement activity | Immutable batches filtered by handover date. Use the dedicated membership settlement report for membership activity. |

For a fixed population, `confirmedRevenue = settledRevenue + unsettledRevenue`. Never subtract today's handovers from today's payments. Payment views show **current** settlement status of payments made in the window. They do not reconstruct historical balances as of a past closing time. The cashier ticket report's traffic totals remain assessed amounts. `confirmedBasePaidToCashier` is separately attributed. The dashboard keeps entry traffic and exit traffic independent of payment dates. Entry financial totals use the payment gate and exit gates include `totalBaseAmount`, `collectedBaseAmount` and `pendingBaseAmount`. The supervisor current-state response labels pending amounts with `outstandingScope` and `outstandingGateId`. These are separate from that supervisor's collected total.

## Compatibility and open decisions

| Existing operation | Meaning during transition |
|---|---|
| POST `/api/Ticket/CollectDailyTickets` | All eligible base payments at the authenticated gate for the current business day. No automatic catch-up. |
| POST `/api/Ticket/collect-enter-tickets` | Eligible entrance payments across dates at the entrance gate, including pending entry. |
| POST `/api/TicketExceedTransaction/collect-exceed-transactions` | Eligible sanctions across dates at the payment gate. |
| POST `/api/ParkingMemberships/settlements` | Existing independent membership-only atomic batch for a gate or office. |

Legacy responses and their separate success IDs remain available. The paired frontend calls can still succeed independently. Avoid retrying a legacy collect-all after an ambiguous response because its population can change. Use existing historical reports to investigate. The V2 receipt endpoints cover requests carrying the new parking request UUID. Transactions without sufficient employee attribution cannot be selected for V2. A missing base cashier or gate requires review. A legacy collect-all rejects a batch containing an ambiguous candidate. V2 can still select other verified items independently. Legacy sanctions retain the actual recorded transaction collector and gate when dedicated payment fields are absent. No bulk repair runs.

Refunds, reversals, abandoned paid-entry cancellation, shortage/overage handling, partial handover of a payment, reopening and historical reassignment remain undecided. Preserve the existing payment evidence. Do not create balancing payments or infer a cashier. No cross-ledger atomic handover is provided.
