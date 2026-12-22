# IRP Cross-Platform Web Application Architecture — Offline, LAN, Online

Status: implementation specification for the Windows edition.
Base: irp-v1-mvp at bb5d324c2e500e5c189ce0382c34e1a055c37ccc.

## Product goals

Ship one cross-platform web application with three selectable deployment/connection modes:
1. Standalone: all services and data local to one PC; no Internet, Docker, or separately installed database required.
2. LAN host/client: one Windows PC hosts the local API and shared database; other PCs connect over the private LAN. Internet is not required.
3. Online: connect to the configured hosted IRP API.

The same responsive web application is the primary product UI. It must be installable on Windows and other supported desktop/mobile operating systems as an app-like experience. Startup and core workflows must not require Internet in standalone mode. Mode changes must never silently overwrite or merge databases.

## Consistent experience and feature parity across modes

Standalone, LAN host, LAN client, and Online are deployment/connection modes of the same IRP product, not separate editions with different feature sets.

- Use one shared web UI, navigation structure, page layouts, terminology, interaction patterns, and design system in every mode and on every supported operating system. Do not create a reduced offline UI or a separate LAN/online application.
- All business modules and user-facing capabilities must be available in every mode, including master data, operational entry, imports, report designer/library, saved reports, Excel/PDF export, print preview/settings, user/role/permission management, audit, backup/restore, and configuration, subject only to the user's permissions.
- Switching modes may change the active data profile, connection status, and a small set of mode-specific connection/host controls; it must not change the overall UI or hide modules merely because the user is offline or connected through LAN.
- Use PostgreSQL as the only database engine in every deployment mode. Keep one schema, one EF Core provider, one migration path, and identical business rules, validation, calculations, report definitions, and authorization semantics.
- A feature must not be silently unavailable in one mode. If a capability genuinely depends on infrastructure unavailable in that mode, show the same UI entry point with a clear explanation and safe disabled state; document the dependency and provide an equivalent local workflow where feasible.
- Apply the same role and per-user permission model in all modes. The identity store and authorization enforcement may be hosted locally or remotely according to the active profile, but permission keys and their meaning must remain identical.
- Use the same versioned report-definition format and report rendering/export pipeline in all modes. Saved report definitions should be portable between profiles, subject to explicit import/export and compatibility checks.
- Maintain feature-parity tests across Standalone PostgreSQL, LAN PostgreSQL host/client, and Online PostgreSQL. A feature accepted in one mode must pass equivalent functional tests in the others before release.
- Keep version numbers and release cadence aligned. Do not ship mode-specific feature omissions as permanent edition restrictions.

## Architecture

- Keep the existing ASP.NET Core API as the application service boundary and the Avalonia desktop app as the Windows shell.
- Do not introduce a second database provider. PostgreSQL is the sole database engine for standalone, LAN-host/client, and online deployments; only the connection profile and server location differ.
- In standalone mode, the installed PWA connects to a local API service. A supported desktop host/installer may manage starting, stopping, health-checking, and updating that service; a browser-only install must explain how the local service is installed and started. Do not claim a browser PWA alone can run an embedded server or bypass browser sandbox restrictions.
- Standalone data path: PostgreSQL data directory under %ProgramData%\\AryaContractorManagement\\PostgreSQL; the protected connection profile is stored in %ProgramData%\\AryaContractorManagement\\database.json.
- LAN host binds only to configured private interfaces and uses its local PostgreSQL service. LAN clients connect only through the host API; they never access the PostgreSQL data directory or database files directly.
- Online mode connects only to a user-configured HTTPS endpoint. Credentials and tokens are stored using Windows DPAPI/Credential Manager, never in plain text.
- Bundle all critical static assets, fonts, scripts, and offline resources; no CDN dependency or runtime downloads for core offline operation.
- Use versioned EF Core migrations for all new schema changes. The current legacy EnsureCreated/raw-SQL bootstrap must be replaced by a tested PostgreSQL migration chain before production release.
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
- reports.view, reports.design, reports.edit, reports.delete, reports.share
- reports.export.excel, reports.export.pdf, reports.print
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
- Report visibility and row-level data scope can be restricted per user/role (for example, limiting a contractor user to their own contractor records); enforce these restrictions in the query/API layer before aggregation and export.

## Reports, export, and printing

Build a dedicated, extensible Report Builder and Print Settings area. It must not be limited to a fixed list of predefined reports.

### Report data and design capabilities

- Provide a metadata catalogue of approved data sources, fields, data types, and safe relationships across scale records, devices, contractors, hours, fuel, rates, bases/categories, and pellas.
- Allow users with reports.design to combine multiple approved sources through validated relationships. Prevent join fan-out from multiplying weights, amounts, or service counts; define aggregation grain and relationship cardinality explicitly.
- Provide a visual field/column designer with drag-and-drop ordering, aliases/display titles, visibility, width, alignment, number/date/time formats, sorting, and conditional formatting.
- Provide a visual filter builder supporting parameters, comparison operators, nested AND/OR/NOT groups, null/blank checks, and reusable filter presets.
- Provide calculated columns and measures through a constrained, typed expression language (conditions, arithmetic, date/Jalali date functions, aggregation, conditional aggregation, percentages, and rounding). Do not execute arbitrary user SQL, scripts, or code.
- Support grouping and nested grouping, detail rows, subtotals, grand totals, distinct counts, minimum/maximum/average/sum/count, percentages, and period comparisons.
- Support multiple report sections, tables, KPI cards, charts, cross-tabs/pivot-style summaries, and drill-through/subreports where supported by the selected data model.
- Preview results with totals, warnings, page count, and paper/orientation settings before export or print.
- Run large reports asynchronously with cancellation, paging/streaming, resource limits, and safe caching; do not freeze the desktop UI.

### Saved report library and repeat execution

A report definition must be saved independently from its execution result. Users must be able to give every saved report a custom title and optional description, then find and run it repeatedly from a searchable, categorized report library.

The first saved report example to include in the product specification is:
- Title: «گزارش ماهانه کارکرد پیمانکاران»
- Description: «گزارش تجمیعی وزن و سرویس دستگاه‌ها»
- Repeat execution mode: 'editable' — when the saved report is run again, show its previously saved filter/parameter values as prefilled defaults and allow the user to change them for that run without modifying the saved report definition.

Required saved-report behavior:
- Save the full definition: selected sources and relationships, columns, expressions, filters, grouping, sorting, layout, charts, and print/export settings.
- Allow custom title, description, category, owner, visibility (private/shared), and optional tags.
- Provide run, edit, duplicate/save-as, rename, archive/delete (permission-controlled), favorite, and default-report actions.
- Support three repeat modes per saved report: 'ask' (request parameters on each run), 'fixed' (reuse saved parameter values unchanged), and 'editable' (prefill saved values and allow per-run changes).
- Per-run parameter changes must not overwrite the saved definition unless the user explicitly chooses to save those changes.
- Keep report-definition version history with creator, editor, timestamps, and restore/compare capability.
- Optionally save execution snapshots separately from definitions, including run timestamp, actor, parameter/filter values, data profile/source, and output reference. A snapshot is a historical result, not a live rerun.
- Allow a user to choose independent titles for the saved definition, exported file, and printed report; provide sensible defaults from the saved title.
- Re-check report visibility, row-level data scope, and export/print permissions on every run. Sharing a report definition must never grant access to underlying data by itself.

### Export and printing

- Excel export with real typed cells, Persian headers, filters, frozen header row, print area, totals, and appropriate number/date formats.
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
- LAN host is the sole database server for its LAN profile; clients access data only through the authenticated API and never connect directly to PostgreSQL.
- Use unique operation IDs and audit records for future sync compatibility.

## Delivery sequence

1. PostgreSQL-only persistence and versioned migrations; prove standalone operation with the local PostgreSQL service.
2. Windows service supervisor, mode/profile settings, offline self-contained publish and installer.
3. API-enforced user/role/permission administration and audit.
4. Report metadata catalogue, safe query/relationship engine, saved report definitions, visual designer, filters, calculations, grouping, preview, Excel/PDF export and Windows printing.
5. LAN host/client setup, firewall guidance, connection tests and multi-user concurrency tests.
6. Online profile and backup/restore validation.
7. CI builds Windows x64 installer and portable package; smoke tests for all three modes.

## Acceptance criteria

- IRP is installable as a PWA on supported Windows and other supported operating systems, and launches in an app-like standalone window where the platform supports it.\n- Windows desktop package (if required for local-service/native integration) installs and runs standalone with Wi-Fi disabled and no separately installed database; platform packages for macOS/Linux are validated on their target operating systems.
- Data survives app restart and Windows restart.
- Two LAN clients can work concurrently through the host API backed by the same PostgreSQL instance.
- Online mode connects to the configured hosted API and fails safely when unavailable.
- The same web frontend, modules, navigation, UI, business rules, and user-facing features are available in installed PWA, browser, optional desktop wrapper, Standalone, LAN, and Online modes; only connection/host configuration and data profile/status may differ.\n- Installable app experience is validated on supported Windows, macOS, Linux, Android, and iOS/iPadOS browser/platform combinations; unsupported OS-level features are clearly documented.
- Feature-parity automated tests pass against PostgreSQL standalone, PostgreSQL LAN host/client, and PostgreSQL online deployments.
- Read-only user cannot create, edit, delete, export, or print unless each relevant permission is granted.
- A report can be designed from approved related sources, saved under a custom title, found in the report library, and rerun with editable prefilled parameters.
- Per-run filter edits do not change the saved report definition unless explicitly saved.
- Preview, XLSX, PDF, and print produce matching filters and totals with correct Persian/RTL layout.
- Report sharing does not bypass data-level permissions; row-level restrictions apply before aggregation and export.
- Backup can be restored on a clean installation.
- No mode switch silently copies, overwrites, or merges data.
