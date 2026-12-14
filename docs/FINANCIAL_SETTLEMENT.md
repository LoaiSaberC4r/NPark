# Financial settlement

## Finance V2

[Source resolution, collection lifecycle and metric definitions](FINANCIAL_MANAGEMENT_V2.md) and the [frontend contract](FINANCE_V2_HANDOVER.md) supersede older scope guidance below. Historical base payments require the actual payment gate for gate-scoped collection. The supervisor's pending summary is gate-scoped, or global for an authorized administrator, and is excluded from that supervisor's collections. Use Finance V2 for prior-day exit payments. The existing daily and sanction calls preserve their different periods and independent response contracts.

| Amount | Meaning |
|---|---|
| Base price | Parking fee assessed by entry or exit pricing |
| Exceed price | Accumulated assessed sanctions |
| Total price | Base price plus accumulated sanctions |
| Paid amount | Confirmed base payment plus confirmed sanctions |
| Outstanding amount | Assessed total less confirmed payment |

Entrance Pricing records the cashier, gate, tariff amount and confirmation time on the pending entry request before dispatch. The request retains payment after an unsuccessful attempt and preserves the amount on retry. Exit Pricing records the cashier and gate at CollectCashier. A paid base fee remains fixed. Subscribers and other valid zero-fee cases satisfy the base requirement without generating a cash receipt. Salary quotations show prospective sanctions separately from assessed balances. Sanction Create confirms customer payment, captures the applied catalog amounts, and assigns an independent transaction ID. The backend verifies the cashier's confirmed amount against the selected catalog total.

When validity expires, one newly confirmed positive payment for any existing catalog selection authorizes exit through the current business date. The transaction records one coverage row for that date, regardless of the number of missed days. The same catalog item may be selected on a later overdue date with a new payment key. A replay preserves the original charge, and a same-day ordinary payment leaves validity unchanged. Business dates come from `ParkingBusiness:TimeZoneId`. An empty or unusable catalog leaves the overnight requirement in effect.

The existing settlement header, lines and items are retained. Base payments use the reserved ticket ID across pending, active and archived records. A pre-issuance settlement item uses `PendingEntryPayment` as its source and the eventual ticket inherits the collector and date. Sanctions use their independent transaction IDs. These identities are unique across batches by financial item type. Daily settlements use business-date payment windows and create the same history as supervisor batches. A history item records the individual amount and responsible cashier when known. Historical unknown cashiers remain null for new settlements of legacy base payments. Supervisor settlement affects administrative collection fields independently of entry and exit authority.

The current-state report shows collected base and exceed payments for the requested supervisor and identifies its separate global pending exceed summary. The historical endpoint reads immutable collection snapshots by collection timestamp. Existing historical snapshots retain their recorded amounts and attribution.

Authorized cashier and supervisor reports show outstanding pre-issuance payments, including abandoned paid requests. The supervisor current-state report can show pre-issuance settlements before the ticket is available. The historical settlement retains its source classification after issuance. Operational handling of abandoned payments requires a separate business decision.
