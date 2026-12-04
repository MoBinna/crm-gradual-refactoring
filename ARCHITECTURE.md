# Architecture

## Boundaries and choices

CRM owns activity registration, tenant-scoped request idempotency and Contact.LastActivityAt. API controllers translate HTTP to an Application command and map its result back to HTTP. Domain contains entities; Application owns the registration handler and persistence/delivery contracts. Infrastructure implements EF mappings, repositories, MassTransit consumers/outbox and HTTP. CQRS is lightweight: read/write contracts are separate but use one SQL database. No generic repository, mediator framework or event sourcing is required.

A separate NotificationWorker hosts both notification and webhook consumers; the API hosts neither. Consumers delegate to INotificationRepository or IWebhookDelivery; HTTP is behind IWebhookSender. Internal notifications are database records. MassTransit SQL transport avoids a separate broker for the sample; it adds messaging load to SQL Server. EF provider/design versions are aligned with MassTransit dependencies.

## Consistency and delivery

An explicit transaction updates the tenant-scoped contact monotonically, inserts Activity, creates two processing states and persists ActivityRegistered and WebhookRequested through the EF Bus Outbox. Intermediate SaveChanges does not commit. Failure rolls back the operation. Isolation is currently the SQL provider default, not explicitly configured. A unique filtered (TenantId, RequestKey) index arbitrates competing inserts. Matching replays return the original result; changed contact/title returns conflict. RequestKey comparison follows the SQL database collation; values are not normalized by the application.

Outbox delivery is asynchronous and at least once. A unique (TenantId, ActivityId) notification index, key-range locks and a transaction protect notification creation plus Completed status. The sample does not configure a consumer inbox merely because InboxState exists. Webhooks use HTTPS POST, timeout and a stable idempotency key. A crash after remote acceptance can repeat delivery; receiver deduplication is required. HTTP success and SQL completion cannot share an atomic transaction. Five retry attempts follow failures; exhausted work requires error-queue inspection and controlled replay.

Provision transport subscriptions before accepting API traffic. Producer-before-subscription safety, independent-host crash recovery and transport outages are not yet fully verified. Request tenant IDs are supplied by routes; production authentication/authorization is not implemented.

## Gradual rollout, historical state and rollback

The existing Initial migration is for an empty development database only. scripts/expand-legacy.sql provides rerunnable additive expansion for the assumed legacy schema; actual types and object definitions must be validated. Preserve old columns and old application compatibility. No long API downtime is intended.

The proposed order is: expand schema; roll out a compatibility version; retire all unmodified writers; backfill while accepting traffic; reconcile changes and validate; drain old side-effect work and transfer ownership; contract in a later release. The compatibility sample writes LegacyPending states and suppresses worker messages. Its RecordSuccess updates the legacy flag and new status in one transaction after old processing succeeds. Original legacy side effects are not included. A shared crmProcessingControl row overrides host configuration. Registration holds its shared lock through commit; switch-to-worker.sql updates it exclusively for new work. Without a row, development uses host configuration. Draining legacy effects is an operational prerequisite; historical work is not automatically transferred. API acceptance can continue while side effects queue, assuming a short processing delay is acceptable.

Backfill inserts missing Notification/Webhook state in batches of at most 1000 within short transactions. True becomes Completed; false becomes LegacyUnconfirmed, never automatic redelivery. Unique keys and missing state allow reruns/resume without a separate checkpoint. It does not overwrite existing state. LegacyStateReconciler promotes confirmed legacy successes after backfill; repeated scans also need production-scale optimization. Use one backfill instance. Validate missing states, tenant associations and mismatches, not counts alone. Do not remove old flags until old binaries and rollback dependencies are gone.

Rollback must preserve new data and stop/drain conflicting owners before restoring an earlier processing owner. Never apply the destructive Initial.Down to a populated installation. External effects cannot be undone by restoring binaries. docs/DATABASE-ROLLOUT.md defines rollback steps; full operational rollback has not been rehearsed.

## Evidence and operational gaps

27 tests last passed: unit/architecture, controller results, HTTP sender behavior and SQL integration. SQL tests exercise rollback, concurrent duplicate registration, duplicate notifications, real SQL transport/outbox with a substituted webhook sender, compatibility completion and backfill reruns. Most tests use EnsureCreated; a separate legacy-fixture test executes expansion, backfill and reconciliation scripts twice.

Existing observability is basic logging and API liveness. Before deployment, add readiness, outbox age/backlog, error-queue alerts, processing failures, backfill progress/mismatch checks and a replay procedure. Crash/outage recovery, mixed-version rollout, full webhook delivery and million-row performance remain unverified. README documents setup and limitations; this design is an implemented sample with incomplete production migration, not a zero-downtime guarantee.

## Current verification scope

Latest run: 27 tests passed. Real loopback HTTP failure/retry/completion and durable Outbox waiting for worker startup are covered. Deployment must provision subscriptions before accepting API traffic; the tests do not establish exactly-once external delivery. Receiver idempotency and compatibility-aware old writers remain operating assumptions.
