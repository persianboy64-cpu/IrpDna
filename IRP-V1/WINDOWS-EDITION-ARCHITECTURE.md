# Arya Windows Edition Architecture

## Scope
The supported desktop product is a Windows x64 application. Hosted/online deployment is outside this edition's release scope.

## Runtime
- Arya Desktop is a WinForms shell hosting the Persian RTL web interface in WebView2.
- The desktop starts the local ASP.NET Core API as a child process.
- PostgreSQL 18 is installed as the Windows service `AryaPostgreSQL`, tuned for 50+ concurrent LAN users with an 80-connection API pool and PostgreSQL's 100-connection server default.
- The database listens only on loopback at port 54329. LAN clients connect to the host API on port 5187; they never connect directly to PostgreSQL.
- The API creates the schema on the first run and seeds one persistent acceptance dataset.

## Storage and security
- Database files live under `%ProgramData%\AryaContractorManagement\PostgreSQL`.
- The connection configuration is stored in `%ProgramData%\AryaContractorManagement\database.json` with a restricted Windows ACL.
- PostgreSQL application credentials are generated during installation; no fixed database password is shipped in the application.
- Existing SQLite files are not imported. They are deleted only after the new PostgreSQL API passes its readiness check.

## Offline installation
The full EXE installer bundles PostgreSQL and the WebView2 Evergreen Standalone installer. Installation and normal operation do not require Internet access. The installer provisions the database service before launching Arya.

## LAN mode
Run `AryaContractorManagement.exe --lan` on the host. The API listens on loopback and the host's LAN IPv4 addresses at port 5187. PostgreSQL remains bound to loopback and is never exposed to the LAN.

## Validation
Release acceptance covers clean installation, database readiness, authentication/RBAC, weight and hour operations, fuel inventory, financial transactions, monthly reports, backup export, and preview-mode isolation.
