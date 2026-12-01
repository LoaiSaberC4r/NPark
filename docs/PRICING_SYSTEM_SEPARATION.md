# Pricing separation implementation

The backend now stores an immutable business category on each pricing scheme. Entrance ticket issuance uses the tariff selected for that ticket. Memberships take their duration from a Subscription plan. Exit quote calculation validates the entire stored order before applying the existing hourly formulas.

The branch `codex/pricing-system-separation` started from `527f4b1a63a77d5e731176d4fa27fa94df46fde6`. The working tree was clean and that commit matched the configured origin's `master`. The last existing migration was `20261126140423_AddGateOperationCompletionMode`.

## Root causes and implementation

| Root cause | Previous location | Implemented change |
| --- | --- | --- |
| Business purpose inferred from two flags | `PricingScheme` factories and `UpdatePricingSchemaCommandHandler` | The persisted `PricingSchemeType` controls validation. Explicit domain factories and category-specific updates preserve the classification and set consistent legacy flags. |
| Overlapping subscriptions and entrance options | `GetPricingSchemaQuerySpecification` and membership add/update handlers | Registration selects Subscription only. Both handlers validate before changing membership fields or attachments, and the domain rejects incompatible assignments. |
| Redundant global Entrance selection | `UpdateParkingConfigurationCommandValidator` and `UpdateParkingConfigurationCommandHandler` | Configuration saves in either mode without a tariff. A successful save clears any stored reference. Per-ticket Entrance selection remains required for ordinary visitor issuance. |
| Validation queried for any repeated tariff, then committed deletion separately | `AddOrderSchemaCommandValidation` and `AddOrderSchemaCommandHandler` | Validate structural input and every selected scheme inside a serializable replacement transaction. SQL Server serializes writers and the transaction rolls back the deletion when replacement fails. |
| Invalid order entries could be filtered out during fee calculation | `CalculateSalaryCommandHandler` and `OrderPriceSchemaSpec` | Validate every stored tier before using it. Invalid persisted orders return a conflict. Paid and subscriber base amounts are never recalculated. |
| Historical usage needed inspection before classification | `PricingSchemes`, membership records, Exit Orders and parking configuration | Backfill deterministic rows and individually approved unused candidates. Fail on conflicts before enforcing category constraints. |

## Business rules and test coverage

| Rule | Implemented behavior | Coverage |
| --- | --- | --- |
| BR-PRC-013 | Pricing schemes have a category with stable values 1, 2 and 3. | PRC-001 through PRC-007, PRC-012 through PRC-016, PRC-050 |
| BR-PRC-014 | Ordinary Entrance tickets require a valid Entrance tariff selected per ticket. | PRC-009, PRC-025 through PRC-028, PRC-035 |
| BR-PRC-015 | Membership creation and editing require a Subscription scheme. Hours, days and one calendar year retain their expiration rules. | PRC-010, PRC-018 through PRC-024 |
| BR-PRC-016 | Exit selection and configuration use valid repeated hourly Exit schemes. | PRC-011, PRC-037 through PRC-040 |
| BR-PRC-017 | Persisted categories are immutable through normal updates. | PRC-008, API category and flag mismatch assertions |
| BR-PRC-018 | Configuration saves in either mode without a global pricing scheme. | PRC-047 through PRC-049 |
| BR-PRC-019 | Exit Order replacement commits or rolls back as a whole. | PRC-041 and PRC-042 |
| BR-PRC-020 | Invalid exit orders cannot generate a quote. Existing valid rounding, grace, final-tier repetition and paid/subscriber amounts are preserved. | PRC-029 through PRC-036, PRC-043 through PRC-046 and overnight sanction regressions |
| BR-PRC-021 | Migration preserves tariff IDs and amounts, valid relationships, membership dates and financial history. | PRC-050 through PRC-056 and the legacy cash and settlement migration regression |

## Concurrency and financial behavior

Exit Order replacement uses the existing serializable transaction pipeline. A transaction-owned SQL Server application lock named `NPark.ExitPricingOrder` serializes replacements even when no prior order exists. A writer waits up to five seconds. If it cannot acquire the lock, the API returns a conflict. Under the lock the handler loads and validates the selected tariffs, deletes previous slots and inserts the new slots. Serializable reads and the transaction's commit boundary protect calculations from partially saved orders. The stored order has positive unique positions. Reusing a tariff at a different position remains supported.

Pricing updates and exit quotes also use the existing serializable transaction pipeline. Quotes read the relevant configuration and ordered tariffs within the transaction. Tariff edits and replacement cannot change a quote's tariff rows partway through calculation. Entrance issuance reads one persisted tariff and captures its fixed amount in the ticket's existing base payment state. A later tariff edit only affects later reads. Membership creation and updates read one persisted tariff to calculate expiration. A competing deletion either succeeds before a membership references the row, causing the membership write to fail, or is blocked by the existing restricted foreign key once the membership references it.

The quote handler rejects incompatible stored tiers even during grace. When no order exists, a nonpositive elapsed stay or a stay within grace retains the existing zero-fee behavior. An elapsed stay outside grace requires a configured order. Subscriber tickets remain free of base charges in both modes and may owe independent sanctions. Eligibility and overnight renewal retain their existing policies. The migration preserves cash receipts, ticket history, archives and settlements.

The database enforces category values, tariff field consistency, foreign-key existence and Exit Order positions. Application handlers enforce compatible categories when writing membership and order relationships. The exit quote also guards against inconsistent relationships from out-of-band database writes. Production data and deployment settings still require the documented preflight and rollout review.

## Deliverables

- [API examples, error mapping and compatibility](API_CONTRACT_CHANGES.md#pricing-categories)
- [Angular handoff and acceptance scenarios](FRONTEND_INTEGRATION.md#pricing-separation-handoff)
- [SQL Server migration and rollback](DATABASE_MIGRATION.md#pricing-category-separation)
- [Verification results](TEST_RESULTS.md)
- [Changed files and reasons](CHANGED_FILES.md#pricing-system-separation)
