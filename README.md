# Review navigation

Start with [Delivery review](docs/DELIVERY-REVIEW.md) for exact acceptance status, then [Architecture](ARCHITECTURE.md) for design and [Database rollout](docs/DATABASE-ROLLOUT.md) for execution. This README contains local setup and API/test usage. Status reflects the last verified run: 27 passing tests; remaining gaps are explicitly listed, not marked Done.

# CRM gradual refactoring

ASP.NET Core sample for registering tenant-scoped activities and moving internal notification creation and external
webhook delivery to background processing. SQL Server stores application data, the MassTransit transport and the
transactional EF Bus Outbox.

The main registration and notification flows are implemented and tested. Webhook production and consumption are wired,
with HTTP behavior tested separately. **Legacy database rollout is not complete:** the included migration creates an
empty development database; it must not be used as an expansion migration against existing CRM tables.
See [ARCHITECTURE.md](ARCHITECTURE.md) for boundaries, guarantees and rollout assumptions.

## Solution

| Project                | Responsibility                                                               |
|------------------------|------------------------------------------------------------------------------|
| Crm.Domain             | Entities, without EF or messaging dependencies                               |
| Crm.Application        | RegisterActivity command/handler, results and persistence/delivery contracts |
| Crm.Infrastructure     | EF mappings, repositories, transaction/outbox, consumers, HTTP and backfill  |
| Crm.Api                | ActivitiesController and HTTP hosting; no message consumers                  |
| Crm.NotificationWorker | Hosts both Notification and Webhook consumers; optional backfill             |
| Crm.Tests              | Unit, architecture, controller, HTTP sender and SQL integration tests        |

Open `Crm.sln` in Rider and select Solution view. Generated `bin`/`obj` and local IDE files are ignored by Git.

## Prerequisites

- .NET 8 SDK or a compatible newer SDK; target framework is net8.0.
- SQL Server accessible from the hosts. Local verification used SQL Server 2022 in Docker. SQL Server images require an
  appropriate supported host/platform; the local Apple Silicon run used amd64 emulation.
- EF CLI 9.0.1 for the commands below. MassTransit is pinned to 8.5.7 and EF provider/design packages to 9.0.1; do not
  upgrade major versions independently.
- An operator-controlled HTTPS endpoint for actual webhook delivery. Authentication/signing and per-tenant destinations
  are not implemented.

```sh
dotnet restore Crm.sln
dotnet build Crm.sln
dotnet tool install dotnet-ef --tool-path ./.tools --version 9.0.1
```

Keep `.tools/` local and untracked. Install Docker SQL Server using Microsoft's image instructions and supply a strong
local password; do not commit credentials.

## Empty development database only

Generate a reviewable script without changing any database:

```sh
./.tools/dotnet-ef migrations script --idempotent \
  --project Crm.Infrastructure --startup-project Crm.Infrastructure \
  --output /tmp/crm-development-schema.sql
```

The equivalent script-generation command was verified locally. Inspect the script, then apply it to a **new disposable
development database** using SQL Server tooling. It creates Contact, Activity, processing, Notification and EF outbox
tables. It does not initialize SQL transport tables.

For an existing legacy database, stop here: use scripts/expand-legacy.sql after schema/type validation and a deployment rehearsal. An idempotent initial script does not make it compatible with pre-existing tables.

## Configuration and running

Supply configuration through environment variables in **both terminals** (replace placeholders locally):

```sh
export ConnectionStrings__Crm='Server=localhost,14339;Database=Crm;User Id=sa;Password=<local-password>;TrustServerCertificate=True'
export Processing__Owner=Worker
export Webhook__Url='https://your-controlled-receiver.example/events'
```

`TrustServerCertificate=True` is for the local setup; use a properly validated SQL certificate in deployment. Never
paste secrets into source files or repository URLs.

Start the worker first to provision durable subscriptions before the API can publish:

```sh
MassTransit__InitializeTransport=true dotnet run --project Crm.NotificationWorker
```

The initialization identity needs permission to create transport objects. In a deployment, provision transport
separately and run normal hosts with initialization disabled and appropriate runtime permissions. This sample has no
standalone topology deployment command. Starting a producer before its subscriptions exist is not supported by the
current procedure.

In another configured terminal:

```sh
dotnet run --project Crm.Api --no-launch-profile --urls http://localhost:5080
```

`GET /health/live` checks only that the API process responds; it is not database or worker readiness. There is no
contact-management API. Seed a disposable contact using SQL, recording its Id and a GUID TenantId, before registering an
activity.

```sh
curl -i http://localhost:5080/tenants/<tenant-guid>/activities \
  -H 'Content-Type: application/json' \
  -d '{"contactId":1,"title":"Call customer","requestKey":"REQ-001"}'
```

Responses: 201 created, 200 matching replay, 409 reused key with changed contact/title, 404 contact absent from that
tenant, 400 invalid input. Title is required and limited to 500 characters; RequestKey to 128. Created responses contain
Id and CreatedAt. The Location header identifies the resource; a GET-by-id endpoint is not implemented. Tenant identity
currently comes from the route: authentication and tenant authorization must be integrated before real deployment.

## Delivery behavior

In Worker mode, Activity, monotonic Contact.LastActivityAt, both processing states and both outgoing messages commit in
one transaction. Outbox delivery happens afterward. Notifications are internal database records, not email or push
messages. Notification insertion and Completed state use one transaction, SQL locking and a unique tenant/activity
index.

WebhookConsumer delegates through IWebhookDelivery and IWebhookSender. HTTP uses POST JSON, a 10-second timeout,
disabled redirects and a stable `Idempotency-Key` of `activity:{tenantId:N}:{activityId}:webhook`. Non-success responses
fail processing; the shared MassTransit policy retries five times at five-second intervals. Exhausted messages go
through MassTransit's error handling; operator replay is not automated. Missing/invalid HTTPS configuration also fails
visibly. Success records Completed; a handled send failure records Failed.

Delivery is at least once. A destination can accept a webhook before the worker crashes while recording completion. The
receiver must deduplicate the stable key; exactly-once external effects are not guaranteed. Concurrent duplicate webhook
handling and crash recovery still need dedicated validation.

## Compatibility and backfill

`Processing__Owner=Legacy` creates LegacyPending states and suppresses both messages. A compatibility caller must run
its existing side effects, then call LegacyProcessingCompletion.RecordSuccess to update the old flag and new state
atomically. The original legacy application is not included. Configuration is local to each host, **not** a coordinated
ownership switch; changing it does not transfer historical work.

`Backfill__Enabled=true` enables backfill on the worker. Use one designated instance after the schema exists. Each
transaction handles at most 1000 activities with missing processing state. True flags become Completed; false flags
become LegacyUnconfirmed. Re-execution preserves existing states and never sends historical side effects. Missing states
are the resume marker; there is no separate checkpoint. `scripts/backfill.sql` provides the manual equivalent. The
worker polls every two seconds, logs failures and retries later; disable it when finished.

This backfill does not reconcile later flag changes, capture unmodified legacy writers, transfer ownership or optimize
repeated scans for millions of rows. Expand → compatibility rollout → backfill/reconciliation → validation → controlled
handover → later contract is the intended sequence, not a fully implemented migration. Preserve legacy columns through
rollout and rollback. Do not use the generated Down migration for production rollback: it drops tables. No production
rollback script is supplied.

## Tests

```sh
# No SQL needed
dotnet test Crm.sln --filter 'Category!=SqlIntegration'

# Set CRM_TEST_SQL securely in your shell first, then:
dotnet test Crm.sln
```

CRM_TEST_SQL must allow creating databases. Each integration test creates a unique `CrmTests_*` database and deletes
only that database afterward. Tests use EnsureCreated, not the legacy migration procedure.

Last verified result: **27 passing tests**: 6 unit/architecture cases, 14 SQL integration cases, 2 HTTP sender cases and 5 controller status cases. SQL tests cover rollback, eight competing registrations, repeated notification consumption,
real EF Outbox/SQL transport delivery, compatibility completion and repeatable backfill. The delivery integration test
checks both consumer outcomes but substitutes IWebhookSender; sender HTTP is tested with an in-process handler.
Controller tests call actions directly, not a real HTTP server.

Unverified: real external delivery, full two-process restart/outage recovery, concurrent webhook duplicates, migration
on legacy data, mixed-version deployment and production-scale backfill. A passing build/test run is not proof of those
guarantees.

## Remaining work and assumptions

IDs are bigint and TenantId is a GUID in this sample; confirm actual legacy types before migration. RequestKey is
retained with the activity; database collation/case/space semantics still need an explicit policy. LastActivityAt means
the latest committed server-created activity time. There are no tenant foreign-key guarantees or production
authentication, no webhook signing, no readiness/lag metrics and no operator replay tooling. Processing statuses are
strings. The worker role is selected through a shared DI method with a boolean parameter and still merits cleanup.

Before claiming completion: finalize additive migration, coordinated cutover and reconciliation, migration
validation/rollback, failure-recovery tests, performance checks and operational monitoring. The original assignment
remains the acceptance source; these limitations are part of the deliverable rather than hidden assumptions.

## Additive legacy expansion: tested sample path

`scripts/expand-legacy.sql` now expands the assumed sample legacy schema, preserves old tables/flags, adds nullable RequestKey, creates missing processing/notification/EF outbox tables, and guards index creation by name. Run it using a SQL client supporting GO batches. It does not initialize MassTransit transport or stamp the EF Initial migration as applied. Use this script-based path consistently; do not subsequently run Initial.Up against the expanded database.

A SQL integration test constructs the original sample tables, inserts history, runs expansion twice and backfill twice, and verifies preserved activity/flags and two unique states. Current total: 27 passing tests. `scripts/legacy-test-schema.sql` is a test fixture only, not a deployment script.

Before a real rollout, validate actual column types, existing indexes and object definitions against the assumptions; name/existence guards do not validate mismatched objects. DDL/index creation can block and consume log space. The script uses a five-second lock timeout and can be rerun after contention; this is not a zero-locking guarantee. Rehearse on a representative copy. No historical records are deleted or reprocessed by these scripts. Success reconciliation and a shared new-registration ownership gate are implemented. Operational drain, full rollback rehearsal and production-scale performance remain unverified.

Latest migration evidence and exact remaining rollout prerequisites are in [docs/DATABASE-ROLLOUT.md](docs/DATABASE-ROLLOUT.md). Concurrent historical writes and restart-between-batches are now tested; distributed ownership handover is still an external, unverified prerequisite.

## Final sample handover

The expansion script initializes shared ownership to Legacy. After compatible legacy processors stop admitting effects and in-flight work drains, run `scripts/switch-to-worker.sql`. It serializes against registrations and switches NEW work to Worker; existing historical work is not rescheduled. Verify using `scripts/validate-migration.sql`. See [database rollout](docs/DATABASE-ROLLOUT.md) and [delivery review](docs/DELIVERY-REVIEW.md).

Latest verification: 27 tests passed, including shared ownership overriding stale host configuration. The handover script is supplied; actual old-application draining is assumed because original binaries are unavailable. This is a sample-level implementation with explicitly documented operational limitations, not a fully validated production rollout.

## Current verification scope

Latest run: 27 tests passed. Real loopback HTTP failure/retry/completion and durable Outbox waiting for worker startup are covered. Deployment must provision subscriptions before accepting API traffic; the tests do not establish exactly-once external delivery. Receiver idempotency and compatibility-aware old writers remain operating assumptions.
