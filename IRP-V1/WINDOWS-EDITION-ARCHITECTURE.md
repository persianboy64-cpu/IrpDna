# Windows Edition Architecture — Offline, LAN, Online

Status: implementation specification for the Windows edition.
Base: irp-v1-mvp at bb5d324c2e500e5c189ce0382c34e1a055c37ccc.

## Product goals

Ship one Windows desktop application with three selectable operating modes:
1. Standalone: all services and data local to one PC; no Internet, Docker, or separately installed database required.
2. LAN host/client: one Windows PC hosts the local API and shared database; other PCs connect over the private LAN. Internet is not required.
3. Online: connect to the configured hosted IRP API.

The desktop package must contain everything needed to run locally. Startup must not require network access in standalone mode. Mode changes must never silently overwrite or merge databases.

## Architecture

- Keep the existing ASP.NET Core API as the application service boundary and the Avalonia desktop app as the Windows shell.
- Introduce a database-provider abstraction. SQLite is the embedded provider for standalone and LAN-host deployments; PostgreSQL remains the hosted online provider.
- The desktop app owns a local service supervisor: start/stop the bundled local API, wait for its health endpoint, open the UI, and shut it down cleanly.
- Standalone data path: %ProgramData%\\IRP\\Data\\irp.db (with per-user logs under %LocalAppData%\\IRP\\Logs).
- LAN host binds only to a configured private interface, has an explicit firewall setup step, and uses the same SQLite database. LAN clients do not keep an independent authoritative database.
- Online mode connects only to a user-configured HTTPS endpoint. Credentials and tokens are stored using Windows DPAPI/Credential Manager, never in plain text.
- Package offline prerequisites and static assets; no CDN fonts, scripts, or runtime downloads.
- Use versioned EF Core migrations. Do not rely on EnsureCreated or PostgreSQL-specific SQL in the cross-provider path.
- Backup/restore before migrations and before any data-mode conversion. Make export/import explicit and auditable.

## User and permission management

Create users, activate/deactivate, force password reset, reset passwords, assign roles, and assign per-user permissions. Enforce permissions on the API/server side, not only by hiding UI controls.

Permission keys:
- users.view, users.manage
- contractors.view, contractors.create, contractors.edit, contractors.status
- devices.view, devices.create, devices.edit, devices.status
- rates.view, rates.create, rates.edit, rates.delete
- scale.view, scale.import, scale.create, scale.edit, scale.delete
- hours.view, hours.create, hours.edit, hours.delete
- pellas.manage, baseMappings.manage, baseCategories.manage
- reports.view, reports.export.excel, reports.export.pdf, reports.print
- settings.view, settings.manage
- audit.view, backup.manage, dataMode.manage

Authorization rules:
- Default deny; explicit allow per user or assigned role.
- A user can have read-only access independently from entry/edit rights.
- Export Excel, export PDF, and printing are three separate permissions.
- Printing/exporting must also require reports.view and the relevant action permission.
- Administrators can manage users/roles/permissions; prevent removing the last active administrator.
- Audit security-sensitive actions and record actor, timestamp, operation, target, and result.
- Re-check permission on every API request and on every export/print job.

## Reports, export, and printing

Build a dedicated Reports and Print Settings area:
- Report catalogue, date range, device, contractor, base/category, pella, and work-group filters where relevant.
- On-screen preview with totals, page count, and selected paper size/orientation.
- Excel export with real typed cells, Persian headers, filters, frozen header row, print area, and totals.
- PDF export with embedded Persian-capable fonts, correct RTL shaping, selectable text, and page numbering.
- Direct printing through Windows print dialog and selected installed printer; support print preview and copies.
- Print setup: printer, paper (A4/A3/custom where supported), portrait/landscape, margins, scaling/fit, repeat header rows, page numbering, report title, date/time, company name/logo, and optional signature areas.
- Keep report generation independent from UI; apply the same filters and totals to preview, Excel, PDF, and print.
- Export and print permissions are checked before generating or sending output; log successful and denied actions.

## Data integrity and mode changes

- Each mode has an explicit connection profile and visible status indicator (Local / LAN / Online).
- No automatic merge between local and online data in the first release.
- Provide explicit, previewable backup/restore and controlled import/export between profiles.
- Warn and require confirmation when switching profiles; never delete the previous profile.
- LAN host is the sole writer for its database; clients must not open the SQLite file over a network share.
- Use unique operation IDs and audit records for future sync compatibility.

## Delivery sequence

1. Cross-provider persistence and migrations; prove standalone SQLite operation.
2. Windows service supervisor, mode/profile settings, offline self-contained publish and installer.
3. API-enforced user/role/permission administration and audit.
4. Report engine, Excel/PDF export, preview and Windows printing settings.
5. LAN host/client setup, firewall guidance, connection tests and multi-user concurrency tests.
6. Online profile and backup/restore validation.
7. CI builds Windows x64 installer and portable package; smoke tests for all three modes.

## Acceptance criteria

- Fresh Windows install runs standalone with Wi-Fi disabled and no external services installed.
- Data survives app restart and Windows restart.
- Two LAN clients can work concurrently through the host; no shared-file SQLite access.
- Online mode connects to the configured hosted API and fails safely when unavailable.
- Read-only user cannot create, edit, delete, export, or print unless each relevant permission is granted.
- A report can be previewed, exported to XLSX/PDF, and printed with matching totals and Persian layout.
- Backup can be restored on a clean installation.
- No mode switch silently copies, overwrites, or merges data.
