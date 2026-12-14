# Membership lifecycle and financial integration

Backend changes for `codex/membership-lifecycle-finance`, based on `master` at `50ebb5b102765ea701233225ac75ba1d8ea398a3`. Review the [contracts](API_CONTRACT_CHANGES.md), [client examples](FRONTEND_INTEGRATION.md#membership-payments-and-settlement), [upgrade and rollback procedure](DATABASE_MIGRATION.md#membership-lifecycle-upgrade) and [test evidence](TEST_RESULTS.md).

## Operating rules

| Operation | Member state | History and money |
|---|---|---|
| Create | Validate the Subscription plan, identity, phone and national ID uniqueness. Store the profile, card, vehicle and uploaded files. Set creation to the Cairo business time and calculate the first end with the existing pricing method. | One Creation event. One payment only for a positive fee. |
| Edit | Change only profile fields and attachment links. Omit the plan ID or echo the existing one, including an incompatible legacy ID. A different ID is rejected before changing files. | No event, no payment, no reactivation. |
| Renew at or after expiration | Start at the current business time. | One Renewal event. Pay the full selected price. |
| Renew early | Start at the existing expiration. Keep all remaining time, the original creation date, ID, identity, card, vehicle, attachments and ticket relationships. | Same payment and history rule. |
| Change plan on renewal | Update the current reference immediately. Add the selected duration to the later of current time and expiration. | Snapshot both references and names. No proration, refund or scheduled change. |
| Settle | No change to membership eligibility. | Transfer responsibility for complete payments to a supervisor. No new revenue. |

`PricingScheme.IsSubscriptionPlan` and `CalculateSubscriptionEndDate` remain authoritative. Hours and days use business wall time. A year uses `AddYears(1)` including leap-day semantics. The eligibility interval is `CreatedAt <= localNow < EndDate`. Existing subscriber ticket and identity checks still apply. New events take one UTC clock reading and derive the Cairo day from it. The dashboard uses the first real instant of each date, including days with a missing midnight. Existing membership dates retain their stored wall-clock interpretation. Legacy records have no assumed payments or invented creation events. The first recorded operation may be a renewal.

## Transaction and retry guarantees

The public commands use the existing serializable MediatR transaction behavior and commit receipts. Validation, current plan read, comparison against the employee's quote, state mutation, event and payment share one database transaction. A changed price or duration requires explicit review. A paid operation requires the full amount and positive employee confirmation. Zero-priced operations record only history. There are no gateways, balances, installments, cancellations or refunds.

For each write the application authenticates the actor from the principal, checks the relevant permission and loads the user from SQL. A gate claim, when present, must identify a real gate. The API never uses client actor or timestamp fields. The SQL lock adapter uses transaction-owned application locks for each request ID, membership or settlement employee. Creation and profile changes also serialize identity checks because the old data has no new uniqueness assumptions. The database holds pricing read locks through commit. Expiration and modification columns protect member writes. Renewal additionally checks the exact expected end. Two different requests based on one old end cannot both extend validity.

An accepted UUID is checked before pricing or stale-state validation. Lifecycle and settlement handlers reject reuse across operation types. SHA-256 covers operation, actor, scope, membership or creation profile, plan, normalized decimal, duration, confirmation and expected end as appropriate. Multipart file names, ordered byte digests and the sorted settlement ID set protect retries. A matching retry reconstructs the original response from durable snapshots, even after restart. It cannot recover another user's receipt. Use a fresh ledger query for current settlement status.

Uploads use unique filenames. The membership pipeline runs cleanup after the transaction and verifies ownership in a fresh database scope. A known rollback can remove unreferenced uploads. A successful edit can remove detached files. An uncertain outcome preserves files. Reconcile retained files against the attachment table and confirmed receipts before manual cleanup. Supplemental audit events use a separate scope after commit. A failed audit cannot undo a payment. History and payment rows are authoritative.

## Data model

Migration `20261214161522_AddMembershipLifecycleFinancialIntegration` creates three tables. No legacy column is added or rewritten. All 12 foreign keys restrict deletion.

| Table | Stored values | Integrity and access paths |
|---|---|---|
| MembershipHistory | UUID, member ID and name, action, request and fingerprint, prior plan ID and name, selected ID, name, price, duration and time window, prior end, appended start, new end, employee ID and name, UTC time and business day | Unique request. Filtered unique creation per member. Indexes on membership/time and business date/time. References membership, both plans and user. Positive duration and valid period checks. |
| MembershipTransactions | UUID, history and membership IDs, request, action, decimal(18,2) amount, receiving user, optional actual gate, UTC confirmation and business day, nullable settlement and UTC handover time | Unique history and request. The immutable history provides the plan and names. Positive amount and paired settlement fields. Indexes cover membership, UTC time, date/type, gate or employee with settlement and date. References history, member, employee, gate and settlement. |
| MembershipSettlements | UUID, request and fingerprint, supervisor and employee IDs and names, optional scope, decimal(21,2) total, count, UTC handover and business day | Unique request. Positive batch checks. Employee/time, supervisor/time, gate/date and date indexes. References two users and the optional gate. Each payment has one nullable settlement FK with optimistic concurrency. |

Triggers on the new tables prohibit changes to or deletion of history and settlement records, reject inconsistent payment inserts and allow only first settlement of an intact payment for the same employee and gate. The application creates matching positive history and payment pairs and computes batch counts and sums under transaction. The deployment guide includes independent reconciliation queries. Keep direct table writes restricted. A privileged database administrator can bypass database protections.

## Supervision and reporting

`Create` and `Update` protect existing profile routes. The additive seeders assign `RenewMemberships`, `ReadMembershipHistory` and `ViewMembershipFinance` to Admin, and `SettleMemberships` to Supervisor. The settlement handler also verifies the Supervisor role in the JWT and the current user record. The existing ticket permission alone grants no membership settlement rights. Membership employees can use explicitly authorized roles. No new cashier or gate grant is assumed.

The existing model has no organization or membership-employee assignment table. Settlement reads and writes use exact nullable gate equality and one receiving employee. A session without a gate handles only office payments without a gate. The dedicated finance permission is system-wide and should be assigned only to authorized reporting roles. The dashboard requires that permission because it exposes those totals. Changing permissions requires refreshing JWTs.

Preview performs no write or reservation. It reports visible selections, current eligibility, unavailable IDs and already-settled IDs. Confirmation validates the entire batch again, compares the expected amount, records the exact lines and commits as one unit. At most 100 distinct payments per employee can be selected. Payments and settlement reports calculate totals before paging within a consistent SQL read. Report pages default to 25 and cap at 100. Use settlement dates for handovers and confirmation dates for customer revenue.

```text
TotalMembershipRevenue = NewMembershipRevenue + MembershipRenewalRevenue
TotalMembershipRevenue = SettledMembershipRevenue + UnsettledMembershipRevenue
TotalRevenue = TicketBaseRevenue + TotalExceedRevenue + TotalMembershipRevenue
CollectedRevenue = CollectedTicketBaseRevenue + CollectedExceedRevenue + SettledMembershipRevenue
PendingRevenue = PendingTicketBaseRevenue + PendingExceedRevenue + UnsettledMembershipRevenue
TotalRevenue = CollectedRevenue + PendingRevenue
```

Collected and pending describe supervisor accountability. A confirmed fee activates the member before handover. Later settlement moves the fee between those two categories for its original payment period. Only the supervisor activity report shows the transfer on the later day. `membershipRelatedRevenue` continues to describe subscriber parking and sanctions. Existing ticket and sanction counts, occupancy, gate summaries and parking cashier/supervisor statistics stay separate.

## Limitations and activation

Coordinate deployment with frontend changes, backup and restore validation, permissions and JWT refresh. Existing clients cannot confirm paid operations automatically. Office workflows require a gateless Supervisor token from normal login. Maintain current Cairo timezone data on the host. Media storage is external to SQL. Profile PUT is not an idempotent financial command. The global profile identity lock can limit write throughput during large uploads. Test under site-specific load before activation. No production, physical equipment or Angular validation is implied by these backend tests.
