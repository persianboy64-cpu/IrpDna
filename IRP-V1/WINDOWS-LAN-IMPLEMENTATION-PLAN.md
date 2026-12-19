# Arya Windows PostgreSQL Implementation Plan

## Release scope
This plan applies to the Windows x64 edition only. Online hosting and Render deployment are not release dependencies.

## Required architecture
1. PostgreSQL 18 runs as a local Windows service named `AryaPostgreSQL`.
2. The database is bound to 127.0.0.1 on port 54329.
3. Arya Desktop starts the local API; LAN clients access the host API on port 5187.
4. The EXE installer bundles PostgreSQL, WebView2 Evergreen Standalone, the API, desktop shell, and updater.
5. The installer creates a fresh database. No legacy database import is performed.
6. The API creates the initial schema and inserts a persistent, coherent sample dataset on first run.
7. Old SQLite files are removed only after PostgreSQL readiness succeeds.

## Installer requirements
- Generate unique PostgreSQL credentials during installation.
- Store the application connection configuration under ProgramData with a restrictive ACL.
- Preserve the PostgreSQL data directory across application upgrades.
- Stop and restart the database service safely during database maintenance.
- Keep the installer self-contained so a clean Windows installation works offline.

## Acceptance checks
- Clean install on Windows 10/11 x64 without network access.
- PostgreSQL service starts automatically and is not exposed beyond loopback.
- API readiness confirms database connectivity before the desktop UI loads.
- At least 300 permanent weight-operation sample records exist after first startup.
- Weight, hours, fuel, fuel purchase, finance, reports, RBAC and backup endpoints pass smoke tests.
- Upgrade preserves PostgreSQL data and does not recreate or overwrite the database.
- LAN clients use the host API and never access database files or PostgreSQL directly.

## Release gate
Do not publish an installer until GitHub Actions has passed restore, build, PostgreSQL provisioning, API smoke tests, desktop publish, and Inno Setup compilation.
