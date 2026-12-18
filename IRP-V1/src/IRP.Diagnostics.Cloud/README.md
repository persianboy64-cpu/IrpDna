# Arya diagnostics receiver (Render + PostgreSQL)

This service is a separate Render web service. It accepts technical diagnostic batches from Windows test builds and stores them in the dedicated PostgreSQL schema `diagnostics`, table `diagnostic_events`. It does not expose a public report-reading endpoint. Event IDs are primary keys, so retries are idempotent.

## Render configuration

The Render service is configured to build this directory with Docker and expose:

- Health: `/health`
- Readiness (checks PostgreSQL and creates the diagnostics schema/table/indexes): `/health/ready`
- Ingest: `POST /v1/diagnostics/ingest`

Required environment variable:

- `DATABASE_URL`: Render's internal database URL reference. Do not copy the database password into source control or the Windows client.

The service applies a 256 KiB request-body limit, a 30-request/minute per-IP rate limit, batch size limit (50), strict event metadata validation, server-side field filtering/redaction, hashed client IPs, and duplicate-safe inserts. There is intentionally no public read/list endpoint.

## Windows client

The Windows diagnostic uploader uses this HTTPS endpoint by default:

```
https://arya-diagnostics.onrender.com/v1/diagnostics/ingest
```

An explicit `ARYA_DIAGNOSTICS_ENDPOINT` environment variable can override it. The client keeps a durable local JSONL outbox, retries bounded batches, and retains events while offline or when the receiver is unavailable.

## Storage and current limits

The receiver uses the existing Render free PostgreSQL instance through a dedicated schema named `diagnostics`; it does not create or alter the application tables. The current free database is scheduled to expire on **2027-01-07**. This is suitable only for pre-release testing and is not durable production telemetry storage. A permanent deployment requires a separately provisioned persistent database or a paid plan, which must be reviewed before enabling charges.

The Render web service is on the free plan and may spin down while idle. The first request after inactivity can therefore be delayed.

## Privacy and retention

Only technical diagnostics are accepted. Do not send screenshots, form payloads, database backups, tokens, credentials, or user-entered business records. The receiver has no public query API; inspect reports through authorized database access. Define a retention/cleanup policy before production use.
