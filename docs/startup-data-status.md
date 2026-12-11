# Startup data-source status — functional specification (DEV)
Date: 2026-12-11. Specification only; no implementation or live Excel connection claimed.

## User-facing status
Show a compact data-source panel on the startup/dashboard view for every role. Source-of-truth is the local SQLite database; Excel is an import source and (separately) an export projection. Do not call either one a live database.

Statuses:
- NOT_CONFIGURED: no source or import history; primary action "Importovať Excel".
- IMPORTING: progress, source and cancellation if supported; never show success before transaction commits.
- READY_VERIFIED: local data loaded and source metadata verified unchanged since successful import.
- LOADED_UNVERIFIED: data loaded, but source freshness cannot be checked (offline/unreachable); last import time shown.
- SOURCE_CHANGED: file metadata/hash differs since import; offer reimport after preview and conflict warning.
- IMPORT_FAILED: preserve last valid local data, show actionable error and retry.
- TEST_MODE: prominent persistent label for synthetic test environment; never label it production/live.
Production/live mode requires explicit configuration and authorization, not mere presence of Excel.

## Fields
Data environment (TEST/PRODUCTION), local database status, configured Excel filename and location (redact sensitive paths for basic users), last successful import timestamp, imported record count, source last-modified/hash where available, verification timestamp, Excel accessibility, export/sync status (separate), error summary.

## Safety and workflow
- First launch must not silently overwrite database. Offer import wizard, file validation, preview, mapping and transactional commit; allow sample data.
- Source missing or locked must not erase cached data. Indicate offline/unknown distinctly from stale.
- Refresh status on launch, after import and on explicit refresh; avoid expensive hashing on every UI redraw.
- Multi-user source configuration and automatic refresh need backend and corporate IT approval.
- SharePoint synchronization is not currently implemented. Do not show a green 'connected' indicator based on local export alone.
- Restrict import/configuration by actual authorization when implemented, not just menu visibility.

## Acceptance tests
Fresh install, valid Excel, missing Excel, changed Excel, corrupt Excel, locked file, partial import rollback, offline source, no permission, duplicate rows, and TEST/PRODUCTION banner correctness. Verify timestamps and counts against persisted import log.
