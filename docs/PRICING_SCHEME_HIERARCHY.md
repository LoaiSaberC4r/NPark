# NPARK-HPR-001 implementation report

## A. Repository

The starting HEAD, requested baseline, fetched `origin/master` and the task repository’s remote master all resolved to `85be2532281f9148829280e1d9b92d0bd3e46579`. There were no intervening commits. The checkout’s configured origin is `NileTronixRepositories/NPark`. The task named `LoaiSaberC4r/NPark`. Both were checked before implementation. Local branch `codex/pricing-scheme-hierarchy` was created from the verified commit. The initial tree was clean. [All changes](CHANGED_FILES.md) are local and uncommitted. No frontend edit, merge, push or deployment occurred.

## B. Implementation

- Added a separate audited, nonrecursive category entity with a fixed type. Only a pricing scheme can carry a price, duration or financial reference. The existing enum and tariff factories are intact.
- Created transactional CQRS category commands and read-only management projections. Pricing commands use the same serializable transaction pipeline. A server-owned presence flag distinguishes an omitted category from a JSON null. The name check uses the effective parent, excludes the current row and follows SQL collation.
- Added paged filters, current category labels, typed trees and an OpenAPI `oneOf` for each selection. One read projects the eligible leaves and parent labels. In-memory grouping preserves leaf order and excludes empty groups. The global exit sequence, quote calculator, payment logic, subscriber path and pending-entry workflow have no hierarchy dependency.
- Reused Create, Update, Delete and Read. Entrance and subscription selections still require authentication, and Exit selection still requires Read. Cashier grants are unchanged.

## C. Database

[Migration and deployment guide](DATABASE_MIGRATION.md) and [SQL delta](PRICING_SCHEME_HIERARCHY.sql) cover `20261216111533_AddPricingSchemeHierarchy`. The migration creates `PricingSchemeCategories`, adds nullable `PricingSchemes.CategoryId`, validates type, and uses an alternate key and restrictive composite FK for same-type assignments. There are two unique name indexes and an additional composite lookup index. Existing rows remain standalone.

SQL Server preserved seeded IDs, amounts, membership references, dates, order position, payments, history and ticket row version. The twice-applied SQL produced one history entry. Down and reapplication on a disposable populated database confirmed the loss of categories and assignments while retaining the schemes and payments.

## D. API contracts

The [endpoint matrix](API_CONTRACT_CHANGES.md#route-matrix) lists methods, routes, permissions, request parameters, success DTOs, errors and compatibility. It includes complete JSON examples and the exact [naming rules](API_CONTRACT_CHANGES.md#pricing-writes-and-naming). Omitted or flat view keeps legacy arrays. Tree view adds a complete grouped response in one request. The original `GetWithoudPagination` spelling remains public.

## E. Verification

[Commands, results and limits](TEST_RESULTS.md) cover successful restore and Release build, 31 pricing cases, 34 focused regressions and the full suite. All 180 discovered Release tests passed with no failures or skips. The focused runs overlap the suite. EF found no pending changes. The saved SQL was exercised on LocalDB, and MQTT checks used isolated loopback brokers. No external hardware or production services were involved.

## F. Frontend handover

The [Angular integration guide](FRONTEND_INTEGRATION.md) maps the consumers inspected at `6a288db24652bf045dc60b474350200aee567e77`. The available local frontend was older, so inspection used an isolated read-only copy of the reference revision.

- Admin screens should read parents by type, forward optional assignment fields and keep management paging.
- The cashier should index entrance leaves by ID and confirm `salary`. Expand groups locally.
- Registration and renewal should use subscription leaves, preserving request IDs, price, duration and renewal expiration checks.
- Exit setup should render grouped candidates separately from the one flat global order.
- Membership lists and current reports can display live category labels. Historical receipts and transactions remain unchanged.

## G. Risks and decisions

The asymmetric standalone creation policy and unrestricted standalone-to-standalone renames are deliberate compatibility decisions. Older flat selectors may show identical labels for different IDs. Existing current membership reports have no action-level authorization or application fallback policy. Address that exposure separately. The existing shared exception mapper falls back to exception text for unexpected non-SQL exceptions. The affected controllers now replace that text with a localized message, retaining the existing status and error code. Other controllers still use the shared policy. Feature-specific SQL failures use named constraint checks and the established generic database mappings.

The build still emits existing warnings including dependency advisories. Review those independently. Take and verify a database backup, confirm the previous finance migration, coordinate a schema window and apply the reviewed delta before serving the new API. Destructive downgrade requires explicit approval and a verified backup. Physical gates, production scale and a live frontend rollout remain unverified.
