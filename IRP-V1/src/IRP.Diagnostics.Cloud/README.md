# Arya diagnostics receiver (Google Cloud Run + Firestore)

This service is separate from the operational Arya PostgreSQL database. It accepts technical diagnostic batches and stores one Firestore document per event. Event IDs are document IDs, so retries are idempotent.

## Required Google Cloud setup

1. Create/select a Google Cloud project and enable billing.
2. Enable Cloud Run, Cloud Build, Artifact Registry, and Firestore APIs.
3. Create a Firestore database in Native mode. Select a region deliberately; the Cloud Storage and Cloud Run free quotas are region-dependent.
4. Deploy this service to Cloud Run with a dedicated runtime service account that has only **Cloud Datastore User** access to the target Firestore database.
5. Keep the receiver unauthenticated only for the ingest API; it exposes no read/list endpoints. Rate limiting, request-size limits, schema validation, event allowlisting, server-side redaction, and IP hashing are applied. Review abuse/cost controls before production use.

## Deploy

From the repository root, after setting your own project and region:

```bash
gcloud config set project YOUR_PROJECT_ID
gcloud services enable run.googleapis.com cloudbuild.googleapis.com artifactregistry.googleapis.com firestore.googleapis.com
gcloud run deploy arya-diagnostics --source IRP-V1/src/IRP.Diagnostics.Cloud --region YOUR_REGION --allow-unauthenticated --set-env-vars GOOGLE_CLOUD_PROJECT=YOUR_PROJECT_ID --memory 256Mi --cpu 1 --max-instances 1 --concurrency 40
```

The deploy command is a template, not an executed deployment. Set a budget alert and inspect the pricing calculator before enabling billing. A budget alert is not a hard spending cap.

After deployment, set the Windows application environment variable `ARYA_DIAGNOSTICS_ENDPOINT` to:

```
https://YOUR_CLOUD_RUN_URL/v1/diagnostics/ingest
```

The Windows client writes to a durable local outbox and retries on a timer and at shutdown. If this variable is absent or not HTTPS, reports remain local and queued; no Render endpoint is contacted.

## Inspect reports

Use the Firestore console to inspect documents in `diagnosticEvents`. Do not grant the desktop client Firestore credentials or direct database access. The desktop client must send only through this receiver.

## Privacy and retention

The receiver intentionally has no public query API. Event detail fields with potentially identifying or business-content keys are removed on both client and server. Configure Firestore TTL or a scheduled cleanup policy after choosing a retention period. Never store screenshots, form payloads, database backups, tokens, or user-entered records in this collection.
