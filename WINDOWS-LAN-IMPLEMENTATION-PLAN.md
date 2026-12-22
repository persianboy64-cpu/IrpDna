# Windows-first LAN implementation plan

Status: active implementation plan. Initial LAN security hardening is committed on this branch; full multi-client readiness is not yet verified.
Target branch: `windows-lan`
Base branch: `irp-v1-mvp`

## Product direction

From 2026-12-18 onward, prioritize the Windows edition. Keep the existing standalone Windows experience working and add a supported private-LAN host/client mode. Do not spend this workstream on the hosted web edition or online synchronization. Do not remove the existing shared web UI; it remains the UI embedded by the Windows desktop shell and served to LAN clients.

## Current implementation audit

Verified against `irp-v1-mvp`:

- Windows shell is a .NET 10 Windows Forms application using WebView2 (`IRP.Desktop`), not Avalonia.
- The shell starts the ASP.NET Core API as a child process. The PostgreSQL-only launcher reads a protected local connection profile and starts the API against the local PostgreSQL service; legacy SQLite files are detected and preserved pending explicit migration.
- `--lan` already exists. It changes Kestrel's URL to `http://0.0.0.0:5187`, then shows IPv4 addresses.
- The original API configuration had preview-auth bypass enabled in the desktop shell; the current `windows-lan` branch explicitly disables it for Windows builds. In this mode, the API creates a synthetic Manager identity for all API requests, the login endpoint returns 403, and the web UI skips login. This is unsafe on a LAN and must be removed from any network-reachable mode before LAN can be considered usable.
- The current LAN implementation is therefore only a preliminary listener/demo, not a secure multi-user LAN release.
- First hardening commit (91fe872): Windows desktop now disables preview auth bypass, binds LAN mode only to detected RFC1918 IPv4 addresses on Ethernet/Wi-Fi plus loopback, and keeps standalone bound to loopback. This is source-reviewed but still awaits Windows CI and runtime LAN testing.
- The desktop shell's WebView navigation is restricted to localhost, which is correct for the host's own embedded window. LAN clients currently need a normal browser pointed at the host URL; a desktop LAN-client profile is not yet implemented.
- README already documents `--lan`, TCP 5187 and firewall guidance, but explicitly lists multi-device LAN testing as incomplete.
- The current API has JWT login and role claims. The existing frontend already has a login screen and stores the access token in browser local storage.
- The API runtime is now PostgreSQL-only: the SQLite EF Core provider and compatibility layer have been removed. The legacy SQLite import utility remains a release blocker and must not be bypassed.

## Database architecture decision: PostgreSQL only

This decision supersedes all earlier SQLite/PostgreSQL split-mode statements in this document.

- PostgreSQL is the only supported application database in every Windows deployment mode: standalone, LAN host, and future LAN desktop clients.
- SQLite is not used for new installs, runtime storage, or LAN operation. The API provider and runtime package references have been removed. A separate read-only legacy import utility may use a SQLite reader solely to transfer old data; it must not become an application storage provider.
- Standalone mode runs a local PostgreSQL service on the same Windows PC. LAN host mode uses that host's local PostgreSQL service. LAN clients access data only through the Arya API; client PCs never connect directly to PostgreSQL.
- There is one authoritative PostgreSQL database per installation/site. Do not create per-client databases, share database files, or implement background database synchronization.
- PostgreSQL listens on loopback only by default. Only the Arya API's selected private-LAN interface/port is exposed to client PCs.
- Use a dedicated least-privilege database role, strong generated credentials, bounded connection pooling, command timeouts, retry policies for transient failures, and explicit health checks.
- Use EF Core PostgreSQL migrations as the sole schema lifecycle mechanism. Replace EnsureCreated and ad-hoc startup ALTER/CREATE SQL with reviewed, ordered migrations. Never run destructive schema changes automatically.
- Installer/setup must install or provision a supported local PostgreSQL version, initialize the cluster, create the application database and restricted role, persist credentials securely, configure Windows service startup/recovery, and verify readiness before launching the API.
- Existing SQLite installations require a separate, explicit one-way import wizard/tool: stop writes, create and verify a source backup, import into a new PostgreSQL database, preserve IDs/relationships/decimal/date values, validate per-table row counts and financial totals/checksums, and provide rollback by retaining the untouched source. Do not delete or overwrite the SQLite source automatically.
- Upgrades must back up PostgreSQL before applying migrations and provide a documented restore path. Database schema and application version compatibility must be checked before startup.

### Capacity and performance target

The target remains up to 50 concurrently connected authenticated users, not merely 50 registered accounts. Capacity is a target until representative load tests pass.

- Initial host planning baseline: 4 modern CPU cores, 16 GB RAM, SSD storage, and Gigabit Ethernet; this is not a guarantee.
- Define realistic concurrent workloads: dashboard refreshes, report queries, data entry, fuel movements, and accounting posting.
- Add appropriate indexes, bounded connection pooling, query timeouts, pagination, cancellation tokens, and asynchronous I/O.
- Prevent N+1 queries and avoid loading unbounded tables into memory.
- Use background jobs for expensive exports/reports where appropriate, with progress and cancellation.
- Monitor request latency (p50/p95/p99), error rate, active DB connections, query duration, CPU, memory, disk I/O, and PostgreSQL lock/wait events.

### 50-user acceptance/load test

- Run 50 authenticated clients concurrently for a sustained test, with a mix of read and write operations representative of daily work.
- Include bursts above normal usage and simultaneous writes to the same business entities.
- Verify no lost updates, duplicate submissions, partial accounting postings, or silent write failures.
- Initial target: p95 under 2 seconds for common CRUD operations and dashboard reads under the agreed test dataset; report generation targets must be specified per report and dataset.
- Test backup/restore during realistic activity and verify restored record counts and key financial totals.
- Test host restart, client reconnect, database service restart, and network interruption.
- Record hardware, dataset size, workload mix, throughput, latency percentiles, and error counts. Do not claim support for 50 concurrent users until the test passes.

## Target Windows modes

### 1. Standalone Windows installation

- The Windows installer provisions PostgreSQL locally as a Windows service on the same PC.
- The API binds only to 127.0.0.1:5187; the database listens only on loopback.
- The desktop shell connects to the local API. The user does not need to manage PostgreSQL manually for normal daily work.
- Daily operation does not require internet access after installation and activation requirements, if any, are satisfied.
- PostgreSQL data is stored in a dedicated protected application data directory, not beside the executable and not in a user-shared folder.

### 2. LAN host

- A Windows PC runs the desktop shell, ASP.NET Core API, and local PostgreSQL Windows service.
- PostgreSQL remains bound to loopback; LAN clients cannot connect to its TCP port.
- API binds only to an explicitly selected private IPv4 interface plus loopback; do not bind indiscriminately to public, VPN, or all interfaces.
- Host UI continues to use loopback; other PCs connect to the host's private IPv4 address and TCP port 5187 through a browser.
- Host startup displays the selected LAN URL, host name, port, current connection state and firewall guidance.
- Authentication is mandatory. Each user signs in with their own account. Server-side role checks remain authoritative.
- Only allow private subnet clients at the network boundary where practical. Do not expose the API port to public networks.
- Add a clear host-stop action. Stopping the desktop shell must stop the API child process but must not stop or damage the PostgreSQL Windows service or its data.

### 3. LAN client

- First delivery: browser clients use `http://<host-private-ip>:5187`; the UI and API are same-origin.
- Follow-up delivery: optional Windows desktop client profile can connect WebView2 to a configured LAN host URL without installing or starting a local PostgreSQL service.
- Client PCs store only connection profile and permitted local UI/cache data; business records remain authoritative in the host PostgreSQL database.
- Store the selected host URL as a connection profile; validate scheme, host and port; do not silently fall back to a local database if the host is unreachable.
- Display Local/LAN and connection status clearly. No background database merging or synchronization.

## Security requirements (release blockers)

1. Remove preview authentication bypass from Windows distributables. Preview bypass remains limited to the isolated hosted preview environment, if still needed there.
2. Require JWT authentication for all protected API routes from LAN clients.
3. Replace fixed shared credentials with a first-run administrator setup or a forced password-change flow before LAN access is enabled. Never publish a known default password as a permanent credential.
4. Generate a persistent random JWT signing key for the host and protect it using Windows DPAPI; do not generate a new key on every process start, because that invalidates all active sessions.
5. Apply restrictive CORS only if cross-origin clients are supported. Same-origin browser clients should not need permissive CORS.
6. Add rate limiting to login, safe error responses, request logging and audit records with secrets/tokens redacted.
7. Bind to private IPv4 only and provide a private-network-only firewall rule/guide. Never automatically open a public firewall profile.
8. Do not trust a client-supplied role or user ID. All authorization is performed by the host API.
9. Use HTTPS for LAN when credentials traverse an untrusted or shared network; for a trusted isolated LAN, clearly label HTTP as an explicit deployment limitation and recommend VPN/TLS for routed networks.
10. Ensure backups are created on the host and are not written to shared client paths.

## Diagnostics, observability and telemetry

Diagnostics are a cross-cutting production capability, not a debug-only screen. Implement a consistent observability pipeline across the Windows desktop shell, ASP.NET Core API, EF Core/Npgsql and PostgreSQL. It must work offline by default.

### Required signals

- Structured logs with UTC timestamps, severity, event name, application version, process identity, machine/site identifier (non-identifying), user ID where authorized, request/trace ID, operation/entity IDs and exception details.
- Distributed traces for inbound HTTP requests, application handlers, EF Core database operations and outbound dependencies. Propagate W3C trace context and a stable request/correlation ID.
- Metrics for request count, status/error rate, latency histograms (p50/p95/p99), active requests, process CPU/memory/thread count, GC/heap, database connection pool usage, PostgreSQL connectivity, query duration, lock/wait events, background jobs, update lifecycle and LAN client sessions.
- Business audit records remain separate from telemetry. Audit records capture who changed which business record and when; telemetry explains system behavior and failures. Neither may silently replace the other.

### Local-first collection and privacy

- Use OpenTelemetry-compatible instrumentation and semantic conventions where supported; keep instrumentation behind a small internal abstraction so providers can evolve without rewriting business logic.
- Persist rolling, size-bounded diagnostic logs locally with retention/rotation controls. Offline standalone installations must remain fully diagnosable without internet access.
- An optional OTLP exporter may be configured by an administrator for a private collector; it is disabled by default and must never send data to a public endpoint without explicit configuration.
- Redact passwords, password hashes, JWTs, signing keys, connection strings, cookies, authorization headers, personal identifiers and sensitive request bodies before logs or diagnostic bundles are written.
- Do not log full request bodies by default. Allowlist safe fields and apply length limits.
- Diagnostic export must be user-initiated, previewable and include logs, sanitized configuration, app/database versions, health checks and recent traces/metrics; exclude secrets and business data unless the user explicitly selects a sanitized sample.
- Provide clear controls for log retention, export and optional telemetry export. Do not make external telemetry a condition for normal application use.

### Runtime diagnostics and support

- Provide liveness and readiness health checks. Readiness must verify database connectivity and migration/schema compatibility without disclosing connection details.
- Add a diagnostics screen with current app/version, host mode, API health, database health, storage free space, recent error count, last successful backup and a safe export action.
- Attach the request/trace ID to user-visible unexpected-error messages so support can locate the corresponding event.
- Capture unhandled desktop exceptions, API exceptions, background task failures, process start/exit, PostgreSQL service failures, update/install/rollback outcomes and LAN bind/firewall failures.
- Avoid swallowing exceptions silently. Where recovery is intentional, record the failure, recovery action and final outcome.
- Diagnostic endpoints must be authenticated and role-restricted; expensive benchmark/trace detail endpoints must not be exposed to ordinary users or unauthenticated LAN clients.
- Add safeguards against log flooding, disk exhaustion, unbounded in-memory buffers and high-cardinality metric labels.

### Automated quality and release gates

- Unit tests for domain rules, validation, authorization, error mapping, redaction and diagnostic event creation.
- PostgreSQL integration tests against the supported PostgreSQL major version, including clean install, upgrade migrations, legacy SQLite import, constraints, transaction rollback and backup/restore.
- API contract tests for every route, anonymous access, each role, invalid input, concurrency conflicts, idempotent retries and database outage behavior.
- End-to-end Windows tests for first-run setup, standalone startup, LAN host/client sign-in, service restart, offline operation, update, interrupted update, rollback and uninstall/repair.
- Fuel inventory tests must cover receipt, issue, configurable fuel products, independent supply-source classifications, multiple physical tanks, tank capacity, insufficient stock, concurrent transfer attempts, same-tank rejection, atomic paired ledger entries, duplicate retry prevention and reversal/audit.
- Regression tests for every reported defect must be retained so the same defect cannot silently return.
- Load tests must exercise the 50-user target and report latency percentiles, throughput, error rates, database saturation and resource usage.
- Run static analysis, dependency/security scanning, secret scanning, package verification and installer integrity checks.
- Release only when required CI workflows, PostgreSQL integration tests, Windows installer smoke tests, security checks and the documented acceptance suite pass. Publish the exact tested commit and retain its test artifacts and checksums.

### Continuous defect-review rule

For every new feature request or user-reported defect, first reproduce or isolate the behavior, inspect related code paths and data contracts, review relevant logs/traces, and assess regression/security/performance impact across dependent modules. Add a regression test, fix the root cause, run the focused tests and the broader affected suite, then record the change and verification result. Do not mark an issue resolved solely because the visible symptom disappeared.

## Data integrity and multi-user behavior

- PostgreSQL is the sole source of truth in all deployment modes.
- Use short explicit transactions for business operations; never hold transactions while generating reports or waiting for user interaction.
- Use idempotency keys or stable operation IDs for retryable writes so timeouts/retries cannot create duplicate operations or accounting entries.
- Add optimistic concurrency/version checks for editable master data where concurrent edits could overwrite each other.
- Enforce foreign keys, unique constraints, check constraints, and appropriate decimal precision at the database layer as well as in application validation.
- Audit actor, timestamp, operation, entity and result for create/update/delete actions.
- Use PostgreSQL-consistent backups (pg_dump/base backup as appropriate) and verify restore regularly; backups must be stored outside the database data directory.
- Configure PostgreSQL connection limits and pool sizes so aggregate API worker connections remain below server limits.
- Do not expose PostgreSQL to LAN clients or the public internet. The API is the only business-data access path.

## Fuel inventory and inter-tank transfers

The fuel domain must keep the fuel product, procurement source, actual supplier, and physical storage tank as separate concepts.

- `FuelTypes`: configurable fuel products such as gasoline, diesel, kerosene, fuel oil, LPG, and user-defined types.
- `FuelSupplySources`: configurable procurement classifications such as government supply from the National Oil Products Distribution Company, government supply from a designated station, open-market purchase, and user-defined sources. This is not the fuel product and is not necessarily the actual seller.
- `FuelSuppliers` (when supplier identity is captured): the actual company, station, or vendor. Keep this separate from the supply-source classification.
- `FuelTanks`: physical tanks with a unique code/name, location, capacity and active status. A tank's permitted fuel type must be validated; incompatible fuel must not be mixed.
- `FuelReceipts` / receipt lines: record incoming fuel, including date, fuel type, supply source, optional actual supplier, quantity, unit price, destination tank, delivery/reference number and notes.
- `FuelIssues` / issue lines: record fuel leaving a tank and its business destination (for example, device or operator) as the issue workflow is defined.
- `FuelTransfers` / transfer lines: a distinct internal movement between two different physical tanks. Record source tank, destination tank, fuel type, quantity, date/time, document number, responsible user and notes. A transfer is not a purchase, sale, consumption, or new receipt.
- `FuelMovements`: the auditable stock ledger. A posted transfer creates two linked movements in one database transaction: a negative movement from the source tank and an equal positive movement to the destination tank, sharing one transfer/document ID. Both entries must succeed or neither may be committed.
- Stock balances should be derived from posted movements (or maintained only as a transactionally consistent cache); users must not edit the ledger balance directly.

Transfer validation and integrity rules:

1. Source and destination tanks are required and must be different.
2. The source tank must have sufficient available quantity of the selected fuel at posting time; concurrent transfers must not overspend stock.
3. The destination tank must be active, compatible with the fuel type, and have enough remaining capacity.
4. The transfer quantity must be greater than zero and use a consistent unit of measure.
5. The source decrement and destination increment must be atomic, linked, and auditable. Use a stable operation/idempotency key to prevent duplicate transfers after retries.
6. Posted transfers must not be silently edited or deleted. Correct mistakes through a controlled reversal/correction transaction that preserves the original audit trail.
7. Provide a searchable transfer history with source, destination, fuel type, quantity, date, document reference, actor and status.
8. Define handling of measurement loss, temperature/density conversion, and cost valuation only after the business rules are agreed; do not silently invent shrinkage or accounting treatment.

The initial fuel schema should support multiple fuel types and multiple tanks, and must not hard-code the three example supply-source categories as the only possible choices.

## Windows UX

- Keep the same UI and feature set in standalone and LAN modes.
- Add a clear mode indicator: «محلی» or «میزبان شبکه».
- In LAN host mode, show copyable connection URL(s), active client count if reliably measurable, port, database health and host status.
- Provide a settings screen for LAN host enable/disable, interface selection, port, startup behavior and firewall instructions.
- Do not expose network settings throughout the app; place them in Settings.
- Keep the single-instance rule for each Windows desktop installation.
- Preserve the version suffix in every Windows installer filename.

## Delivery sequence

1. PostgreSQL foundation: remove SQLite runtime selection; define PostgreSQL-only configuration and supported version; create EF Core migrations and startup schema validation.
2. Windows provisioning: package or install PostgreSQL, initialize the local cluster, create a least-privilege database role/database, secure credentials and register a recoverable Windows service.
3. Legacy data import: build an explicit, backed-up SQLite-to-PostgreSQL import utility with row-count, relationship, sequence, precision and financial-total validation; preserve the source database.
4. Security gate: remove authentication bypass from Windows packages, establish a persistent DPAPI-protected host identity/signing key, and implement first-run administrator setup.
5. Host networking: private-interface binding, API port configuration, health/readiness endpoints and safe startup/shutdown; PostgreSQL remains loopback-only.
6. Login and authorization: per-user sign-in, role checks, login rate limiting and audit.
7. LAN browser client: same-origin host URL, session handling, error/connection status and safe reconnect behavior.
8. Multi-user integrity: idempotency, optimistic concurrency, audit and concurrent-write tests.
9. Backup/restore: PostgreSQL backup, restore validation, pre-upgrade backup and recovery testing.
10. Windows-only CI: PostgreSQL integration tests, standalone smoke tests, LAN host/client tests, multi-client concurrency tests and installer/update validation.

## Acceptance criteria

- Standalone mode remains loopback-only and works without internet.
- A LAN host is reachable from another PC on the same private subnet and not reachable through public interfaces.
- A LAN client must authenticate with its own account; anonymous requests cannot read or modify protected data.
- Viewer/Operator/Manager/Admin permissions are enforced by the host API.
- At least two clients can concurrently read and write test records without lost updates, duplicate submissions or silent failures.
- A host restart preserves data, users, signing key and valid backup state.
- A LAN client never creates or uses a separate authoritative database.
- A disconnected client clearly reports loss of host connection and does not silently write to a local database.
- The existing standalone smoke test and Windows installer/update/rollback flows continue to pass.
- No Windows release is published until the LAN security and concurrency acceptance tests pass.

## Explicit non-goals for this workstream

- Rust migration or replacement of C#.
- Hosted online product feature development.
- Automatic multi-database synchronization or merging between profiles.
- Opening the LAN host or PostgreSQL service to the public internet.
- Direct database access from LAN client PCs.
- Silent/destructive conversion of existing SQLite user data.

