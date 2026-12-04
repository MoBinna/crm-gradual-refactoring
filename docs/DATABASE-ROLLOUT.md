# Database rollout and handover

## Scope and preconditions

This runbook applies to the sample schema: bigint activity/contact IDs, GUID tenants, datetime2 timestamps and monotonic legacy success flags. Validate actual schemas, indexes, permissions and legacy behavior before adapting it. No original legacy binaries are included. A compatibility version must record both representations and support stopping legacy side-effect admission while API traffic continues. The repository does not implement a distributed admission/drain controller. Without this prerequisite, safe ownership handover is blocked; do not activate both processors for the same work.

## Execution order

1. Take a normal database backup and rehearse restore separately. Check free disk, log capacity and blocking. Preserve the original application and old columns.
2. Review and apply `scripts/expand-legacy.sql` using a GO-aware SQL client. It is additive and rerunnable. Existing object names do not prove compatible definitions. A five-second lock timeout bounds waiting, not overall execution or impact. Retry failed steps after resolving contention. Do not mix this script path with EF Initial.Up.
3. Provision MassTransit SQL topology before enabling producer traffic. Deploy compatibility hosts with Processing__Owner=Legacy. Complete their rolling rollout; confirm no unmodified writer remains. LegacyProcessingCompletion must be called after legacy effects succeed. Setting the flag alone does not implement old side effects.
4. On one designated worker, enable Backfill__Enabled=true. Each iteration inserts missing historical states then reconciles confirmed legacy successes. The manual equivalents are backfill.sql and reconcile-legacy.sql. Repeat reconciliation until ReconciledRows=0; new old-version successes may require another pass. False values stay LegacyUnconfirmed and do not send messages.
5. Run validate-migration.sql repeatedly. MissingStates, OrphanStates and ConfirmedLegacyMismatches must reach zero. Duplicate request-key results must be empty. Review remaining state counts, unknown statuses and tenant/contact consistency separately. These snapshots are not an atomic cutover gate while old processing continues.
6. Coordinate the deployment boundary: prevent old processors from admitting new effects, allow existing effects to finish, and keep activity acceptance available through the new producer. New worker-owned records generate outbox messages. Never let the old handler execute those records. Reconcile one final time after the last old effect completes. A load-balancer/deployment drain mechanism is an external prerequisite, not supplied by this sample.
7. Verify subscriptions, activate workers, and monitor outbox backlog, error queues and processing states. Existing LegacyPending/LegacyUnconfirmed work is NOT automatically transferred: reconcile against actual effects before explicitly scheduling anything. Do not mark all false flags Pending or blindly replay webhooks.
8. Disable backfill after validation stabilizes. Retain flags and compatibility code through the rollback window. Drop legacy columns only in a separately reviewed contract release. No destructive contract script is provided deliberately.

## Interruption and rollback

A backfill batch is transactional; rerunning selects missing state. Reconciliation only promotes legacy-owned unconfirmed/pending states when an old flag confirms success. It never demotes Completed or modifies Pending/Failed worker work. If old flags can reset, this policy is invalid and requires an explicit business rule.

Before ownership handover, roll back to the compatibility version while preserving expanded tables. After handover, drain worker processing and inventory Completed/Pending/Failed/outbox/error-queue work before switching owners. Old binaries must not blindly retry activities handled by workers. There is no safe universal SQL rollback for external effects: accepted HTTP requests cannot be undone. Never run Initial.Down or restore a stale backup over continuing writes as an application rollback.

## Evidence and limits

The SQL integration test constructs legacy tables, inserts history, expands twice, backfills twice, changes an old flag afterward, reconciles twice, and verifies both states become Completed with history preserved. This demonstrates rerunnability and delayed success propagation on the sample. It does not prove a coordinated multi-host cutover, crash at every boundary, live million-row throughput, online index availability, backup restore, or production rollback. Repeated scans need performance tuning on representative data. Authentication, operational metrics and explicit historical rescheduling remain separate gaps.

## Latest Docker verification

Latest run: all 27 tests passed against local Docker SQL Server. Added coverage:
- Concurrent legacy inserts and flag updates alongside backfill/reconciliation, followed by a final pass after writer drain: 40 activities and 80 Completed states, no notifications re-created.
- 12,000 historical activities, first batch committed, context disposed, continuation in fresh contexts and extra reruns: exactly 24,000 states, 12,000 Completed and 12,000 LegacyUnconfirmed, no notifications created. Local seeding/backfill/assertions took 896 ms in this run; this is not a production benchmark.

Restart-between-batches is verified; killing SQL during a transaction, million-row contention, backup restore and actual distributed admission/drain are not. These results do not prove the ownership handover prerequisite described above.

## Shared ownership switch

Expansion now initializes dbo.crmProcessingControl row 1 to Legacy. Registrations read it with HOLDLOCK inside their transaction; the switch update waits for prior registrations and new registrations subsequently see Worker. Apply switch-to-worker.sql only after legacy side-effect admission is disabled and existing legacy effects drain. This gate serializes new registration ownership, not arbitrary old code that ignores it. The original code must be compatibility-aware. Do not flip back to Legacy until workers drain and historical effects are reconciled. Fresh EF-only development without the row uses the documented host fallback. Latest verification: all 27 tests passed; the new SQL test confirms shared ownership overrides stale host settings and preserves old/new per-record states.

## Script inventory and success checks

| File | Purpose | Repeat behavior |
| --- | --- | --- |
| expand-legacy.sql | Adds sample schema objects, RequestKey, indexes and shared Legacy ownership | Guards names/existence; mismatched definitions require review |
| backfill.sql | One batch of at most 1000 activities with missing states | Existing state is preserved; repeat until MissingStates=0 |
| reconcile-legacy.sql | One batch of at most 1000 confirmed legacy success updates | Repeat until ReconciledRows=0 after legacy writers drain |
| validate-migration.sql | Read-only missing/orphan/mismatch counts, state totals and duplicate keys | Safe to rerun; inspect results, it does not enforce a gate |
| switch-to-worker.sql | Shared ownership update for future registrations | Rerunning Worker assignment is harmless; no historical transfer |
| legacy-test-schema.sql | Creates original assumed tables for automated fixtures | Test-only; never apply to a populated database |

Use a GO-aware SQL client connected explicitly to the intended database; expansion contains multiple batches and can partially complete before a later step fails. Inspect the error, resolve its cause and rerun. Do not assume one all-or-nothing transaction for the whole expansion. Backfill and reconciliation each use short transactions. There is no automatic production script runner in this sample.

### Review checklist before handover

- Record schema assumptions, rollout owner, intended database, backup reference and transport readiness.
- Confirm every active old writer is compatibility-aware; record how its effect admission is disabled and how drain is observed.
- Record validation counts before and after each stage. Resolve unknown/legacy work explicitly rather than replaying automatically.
- After switch, register a fresh request and verify two Pending states, outbox delivery, one internal notification and successful receiver acceptance/Completed.
- Check replay with the same key returns the original activity; inspect error queues and Failed states.
- Preserve the deployment and database evidence with the delivery. Keep legacy columns through the rollback window.

### Stop conditions

Do not switch if old effect admission cannot be controlled, unknown writers remain, validation shows missing/orphan/mismatched data, or transport is not ready. An old binary ignoring the shared gate can still duplicate effects. If flags regress from true to false, stop reconciliation and define business semantics; the sample assumes monotonic success.

## Current verification scope

Latest run: 27 tests passed. Real loopback HTTP failure/retry/completion and durable Outbox waiting for worker startup are covered. Deployment must provision subscriptions before accepting API traffic; the tests do not establish exactly-once external delivery. Receiver idempotency and compatibility-aware old writers remain operating assumptions.
