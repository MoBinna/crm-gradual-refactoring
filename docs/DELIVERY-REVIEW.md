# Delivery review and remaining work

## How to read status

Implemented means code exists. Verified means a named automated scenario exercised it. Partial means an acceptance claim still needs work. Environment-specific prerequisites are distinguished from missing sample behavior. No production certification is claimed.

## Assignment acceptance matrix

| Requirement | Evidence | Status / exact boundary |
| --- | --- | --- |
| ASP.NET Core and SQL Server | API, Infrastructure and Docker SQL tests | Implemented and exercised |
| Explicit Activity + Contact transaction | ActivityRepository, rollback SQL test | Verified for injected publish failure; provider default isolation |
| Tenant RequestKey idempotency | Unique index, handler replay/conflict, eight parallel requests | Verified for covered cases; key collation/space policy still needs definition |
| Remove API dependency on webhook delivery | Both messages persisted through EF Bus Outbox; separate worker | Implemented; external failure does not occur inside registration HTTP handler |
| At least one complete event flow | Real SQL transport/outbox to internal Notification | Verified; integration also checks Webhook completion with sender replaced |
| No event loss on failure/outage | Durable transactional outbox configured | Partial evidence: full crash and transport outage recovery tests absent; topology must exist first |
| No duplicate notifications | Unique index, transaction and SQL locks | Repeated consumption tested; hostile concurrent delivery deserves additional coverage |
| Separate processing state | Independent table, old flags retained for compatibility | Implemented; final column removal intentionally deferred |
| Rerunnable migration/backfill | Expansion, backfill and reconciliation scripts + worker | Legacy fixture runs scripts twice with preserved history; not arbitrary-schema compatibility |
| Ongoing writes during migration | Concurrent legacy insertion/update and backfill/reconciliation test | Verified sample convergence after final writer drain |
| Old/new coexistence and deploy order | Shared SQL gate, compatibility completion, rollout runbook | Partially implemented: original binaries unavailable; admission/drain adapter and full mixed-host rehearsal absent |
| Recovery and migration indicators | Validation SQL, failure logs, error-queue behavior, rollout guide | Basic; readiness/backlog metrics, replay automation and operational drill absent |
| At least two scenario tests | SQL duplicate requests, duplicate message effects and backfill reruns | Met for sample; 23 total passing cases |
| README setup, assumptions, limits | README plus this review/runbook | Supplied; clean-machine setup has not been independently rehearsed |
| ARCHITECTURE max two pages | Concise architecture rationale | Content supplied; exact rendered two-page layout not verified |
| Repository delivery | All files exist in local checkout | Source is delivered through the repository commit history |

## Test evidence

Last verified result: 27 passed, zero failed/skipped. Breakdown: 6 unit/architecture, 14 SQL integration, 2 sender and 5 controller cases. See Crm.Tests. SQL tests create/delete unique disposable databases. Most use EnsureCreated; the legacy fixture separately exercises script-based expansion. Controllers are invoked directly; HTTP pipeline behavior is not covered.

The 12,000-activity test commits one batch, disposes the context, resumes in new contexts and verifies 24,000 unique states with no historical notifications re-created. Its measured local seeding/backfill/assertions time was 896 ms in the recorded run, not a production benchmark. Concurrent writing test verifies 40 activities and 80 Completed states after final reconciliation. The shared gate test confirms a database decision overrides stale host configuration and preserves historical ownership.

## Additional delivery verification

Two SQL integration scenarios were added and passed: messages remain persisted while workers are not started and are delivered when hosted services start; a real loopback HTTP receiver responds 503 once, then 204, and MassTransit retries delivery with the same idempotency key before Completed is stored. The receiver test uses a test-only handler to connect to local plain HTTP; production HTTPS enforcement is unchanged. This verifies delayed worker availability, not process-kill recovery or a full database/transport outage.

## Deployment prerequisites and optional hardening

Original old binaries/schema are not supplied. Assume compatibility-aware writers, monotonic success flags, GUID tenants and bigint IDs; document deviations before adapting. Shared control serializes registrations only, not arbitrary old code. False historical flags remain uncertain and are not automatically resent. External accepted effects cannot be undone. Retain old columns until compatibility and rollback windows close.

Before real exposure, integrate authenticated tenant authorization, webhook destination authentication/signing, SQL/runtime permissions, readiness/lag/error monitoring and operator recovery. Per-tenant destinations and million-row benchmarks are additional deployment work; do not imply the 12,000-row test proves them. No destructive contract script is provided. Notification means internal database record, not email/push.

## Review order and delivery steps

1. Read ARCHITECTURE.md, then inspect controller → command handler → repository/outbox → consumers and delivery interfaces.
2. Follow README configuration and run the independent tests, then all tests against disposable SQL Server.
3. Read DATABASE-ROLLOUT.md alongside every scripts/*.sql file; confirm assumptions and stop conditions.
4. Review the assumptions and test evidence above against the requested deployment scenario.
5. Inspect git status and ignored files; ensure no credentials or generated artifacts are included in publication.

## Current verification scope

Latest run: 27 tests passed. Real loopback HTTP failure/retry/completion and durable Outbox waiting for worker startup are covered. Deployment must provision subscriptions before accepting API traffic; the tests do not establish exactly-once external delivery. Receiver idempotency and compatibility-aware old writers remain operating assumptions.

## Final code review evidence

The review corrected webhook result regression: a failed competing attempt can no longer overwrite Completed. Shutdown cancellation is propagated without recording a destination failure; failure recording is time-bounded. Duplicate-request rollback does not reuse an already-cancelled request token. SQL tests verify eight concurrent notification deliveries create one effect, and a late webhook failure preserves a competing successful completion. The final run passed all 27 cases. Formatting was normalized; no additional framework or generic abstraction was introduced. External webhook requests remain at least once even though Completed state no longer regresses.
