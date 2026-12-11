# SharePoint certificate storage per instrument — proposed design
Date: 2026-12-11. DESIGN ONLY. No SharePoint upload implementation or IT approval claimed.

## Storage convention
Approved SharePoint document library /Meradla/{immutable-instrument-id}/Certifikaty/{year}/ and /Ostatne-dokumenty/. IDs must be unique, stable and sanitized; never derive folder names solely from display names or serial numbers. Create folders idempotently, avoid collisions, preserve old certificates and use versioning. Actual library and site names subject to IT approval.

## Upload flow
1. Authenticated authorized user selects instrument and certificate; validate record scope, file extension/content, size, malware scanning policy, and metadata.
2. Upload to a staging location with least-privilege Graph permissions; verify success, integrity/hash and file identity; commit approved metadata and SharePoint driveItem ID to application database. On partial failure show pending/failed state and retry safely; never claim success prematurely.
3. Record uploader, timestamp, instrument ID, certificate number, calibration date, file version, hash, document classification and audit event. Preserve prior versions and support controlled correction with reason.
4. View/download uses server-side authorization, with access to SharePoint governed by corporate policy. Do not store long-lived public sharing links or access tokens in database.
5. Handle duplicates, concurrent upload, missing folder, permissions revoked, network loss, large file, malicious file and orphan cleanup.

## UI
Instrument detail > Documents / Certificates: upload, version history, verified storage status, metadata, controlled replacement; show unavailable/offline state. Basic users only see permitted documents. Admin audit includes uploader and correction events.

## Corporate gate
Approve site/library, retention, sensitivity labels, DLP, audit, Graph app scope, malware scanning and document ownership with IT. No production data or tenant secrets in public GitHub.
