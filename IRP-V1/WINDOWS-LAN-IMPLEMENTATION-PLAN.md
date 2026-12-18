# Windows-first LAN implementation plan

Status: active implementation plan. Initial LAN security hardening is committed on this branch; full multi-client readiness is not yet verified.
Target branch: `windows-lan`
Base branch: `irp-v1-mvp`

## Product direction

From 2026-12-18 onward, prioritize the Windows edition. Keep the existing standalone Windows experience working and add a supported private-LAN host/client mode. Do not spend this workstream on the hosted web edition or online synchronization. Do not remove the existing shared web UI; it remains the UI embedded by the Windows desktop shell and served to LAN clients.

## Current implementation audit

Verified against `irp-v1-mvp`:

- Windows shell is a .NET 10 Windows Forms application using WebView2 (`IRP.Desktop`), not Avalonia.
- The shell starts the ASP.NET Core API as a child process and uses SQLite at `%LOCALAPPDATA%\\AryaContractorManagement\\Data\\arya.db`.
- `--lan` already exists. It changes Kestrel's URL to `http://0.0.0.0:5187`, then shows IPv4 addresses.
- The API currently receives `IRP_PREVIEW_AUTH_BYPASS=true` from the desktop shell in BOTH standalone and LAN modes. In this mode, the API creates a synthetic Manager identity for all API requests, the login endpoint returns 403, and the web UI skips login. This is unsafe on a LAN and must be removed from any network-reachable mode before LAN can be considered usable.
- The current LAN implementation is therefore only a preliminary listener/demo, not a secure multi-user LAN release.
- First hardening commit (91fe872): Windows desktop now disables preview auth bypass, binds LAN mode only to detected RFC1918 IPv4 addresses on Ethernet/Wi-Fi plus loopback, and keeps standalone bound to loopback. This is source-reviewed but still awaits Windows CI and runtime LAN testing.
- The desktop shell's WebView navigation is restricted to localhost, which is correct for the host's own embedded window. LAN clients currently need a normal browser pointed at the host URL; a desktop LAN-client profile is not yet implemented.
- README already documents `--lan`, TCP 5187 and firewall guidance, but explicitly lists multi-device LAN testing as incomplete.
- The current API has JWT login and role claims. The existing frontend already has a login screen and stores the access token in browser local storage.
- The current server uses EF Core SQLite. LAN clients must only access the API; they must never open the host's SQLite file over a network share.

## Capacity decision: up to 50 simultaneous LAN users

The target is up to 50 concurrently connected users, not merely 50 registered accounts. Capacity must be validated with a representative workload before release.

### Database architecture

- Keep SQLite for standalone/single-PC mode.
- Use a local PostgreSQL server on the Windows LAN host as the authoritative database in LAN multi-user mode.
- Do not use SQLite over SMB/network shares and do not assume WAL makes SQLite a high-concurrency multi-user server.
- The API remains the only database access path for LAN clients. Client PCs never connect directly to PostgreSQL.
- Keep provider-specific persistence behind the existing data-access boundary; use EF Core provider configuration/migrations deliberately. Do not mix SQLite and PostgreSQL migrations or silently convert user data.
- LAN setup must provision PostgreSQL locally, create a dedicated least-privilege database role/database, restrict PostgreSQL to loopback and the host itself, and require strong credentials. Only the Arya API port is exposed to the LAN.
- Provide tested migration/import from an existing standalone SQLite database to the host PostgreSQL database, with a pre-migration backup, row-count/checksum validation, and rollback path. Never overwrite the source database.

### Sizing and performance

- Start with a supported host recommendation of 4 modern CPU cores, 16 GB RAM, and SSD storage; this is a planning baseline, not a guarantee. Validate 50-user load tests and adjust based on measurements.
- Define realistic concurrent workloads: dashboard refreshes, report queries, data entry, fuel movements, and accounting posting.
- Add appropriate indexes, bounded connection pooling, query timeouts, pagination, cancellation tokens, and asynchronous I/O.
- Prevent N+1 queries and avoid loading unbounded tables into memory.
- Use background jobs for expensive exports/reports where appropriate, with progress and cancellation.
- Add health checks for API, PostgreSQL, disk space, backup age and database connectivity.
- Monitor request latency (p50/p95/p99), error rate, active DB connections, query duration, CPU, memory, disk I/O, and lock/wait events.

### 50-user acceptance/load test

- Run 50 authenticated clients concurrently for a sustained test, with a mix of read and write operations representative of daily work.
- Include bursts above normal usage and simultaneous writes to the same business entities.
- Verify no lost updates, duplicate submissions, partial accounting postings, or silent write failures.
- Initial target: p95 under 2 seconds for common CRUD operations and dashboard reads under the agreed test dataset; report generation targets must be specified per report and dataset.
- Test backup/restore during realistic activity and verify restored record counts and key financial totals.
- Test host restart, client reconnect, database service restart, and network interruption.
- Record hardware, dataset size, workload mix, throughput, latency percentiles, and error counts. Do not claim support for 50 concurrent users until the test passes.

## Target Windows modes

### 1. Standalone (preserve)

- Existing Windows application starts its local API bound only to `127.0.0.1:5187`.
- One local SQLite database remains authoritative on that PC.
- No network listener, firewall rule or internet connection is required for daily work.
- Preserve current data path and compatibility during the first LAN delivery; data-path migration is a separate, backed-up task.

### 2. LAN host

- A Windows PC runs the desktop shell and the local ASP.NET Core API.
- API binds only to an explicitly selected private IPv4 interface where possible; do not bind indiscriminately to public, VPN, loopback or all interfaces.
- Host SQLite file remains local to the host PC and is the single authoritative database.
- Host UI continues to use loopback; other PCs connect to the host's private IPv4 address and TCP port 5187 through a browser.
- Host startup displays the selected LAN URL, host name, port, current connection state and firewall guidance.
- Authentication is mandatory. Each user signs in with their own account. Server-side role checks remain authoritative.
- LAN mode must never set `IRP_PREVIEW_AUTH_BYPASS=true`. Preview bypass must not be used by any distributed Windows package.
- Only allow private subnet clients at the network boundary where practical. Do not expose port 5187 to public networks.
- Add a clear host-stop action and ensure stopping the shell stops the API child process.

### 3. LAN client

- First delivery: browser clients use `http://<host-private-ip>:5187`; the UI and API are same-origin.
- Follow-up delivery: optional Windows desktop client profile can connect WebView2 to a configured LAN host URL without starting a local API or creating a local authoritative database.
- Store the selected host URL as a connection profile; validate scheme, host and port; do not silently fall back to local SQLite if the host is unreachable.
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

## Data integrity and multi-user behavior

- No client may access the SQLite database file directly or through SMB/network share.
- Enable and verify SQLite WAL mode and a bounded busy timeout for the host database.
- Use short transactions; do not hold write transactions while generating reports or waiting for user interaction.
- Handle SQLITE_BUSY/locked errors with bounded retry and a user-readable conflict/retry message; never silently drop a write.
- Add stable operation IDs/idempotency keys for retryable writes so a timeout and retry cannot create duplicate operations.
- Add optimistic concurrency/version checks for editable master data where concurrent edits could overwrite each other.
- Audit actor, timestamp, operation, entity and result for create/update/delete actions.
- Use SQLite's online backup API or a consistent database snapshot; do not copy only the main .db file while WAL writes are active.
- Establish tested limits for simultaneous clients and load. If the measured workload exceeds SQLite's write-concurrency envelope, evaluate a local PostgreSQL host as a later Windows-only option rather than sharing SQLite files.

## Windows UX

- Keep the same UI and feature set in standalone and LAN modes.
- Add a clear mode indicator: «محلی» or «میزبان شبکه».
- In LAN host mode, show copyable connection URL(s), active client count if reliably measurable, port, database health and host status.
- Provide a settings screen for LAN host enable/disable, interface selection, port, startup behavior and firewall instructions.
- Do not expose network settings throughout the app; place them in Settings.
- Keep the single-instance rule for each Windows desktop installation.
- Preserve the version suffix in every Windows installer filename.

## Delivery sequence

1. Security gate: remove authentication bypass from Windows packages and establish a persistent host identity/signing key.
2. Host networking: private-interface binding, port configuration, health/readiness endpoints and safe startup/shutdown.
3. Login and authorization: per-user sign-in, role checks and first-run credential setup.
4. LAN browser client: same-origin host URL, session handling, error/connection status and safe reconnect behavior.
5. Multi-user integrity: WAL, busy timeout, idempotency, audit and concurrent-write tests.
6. Backup/restore: consistent online backup while the host is running, restore validation and pre-upgrade backup.
7. Windows desktop LAN-client profile (optional follow-up): connect to host without starting local API.
8. Windows-only CI: standalone smoke tests, LAN host/client integration tests, multi-client concurrency tests and installer validation.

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
- Automatic SQLite/PostgreSQL synchronization or automatic merging between profiles.
- Opening the LAN host to the public internet.
- Direct shared-folder access to the SQLite file.
