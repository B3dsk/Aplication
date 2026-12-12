# VCK-METROLOGY CENTER — Security baseline and acceptance gates (DEV, 2026-12-11)

Status: design and audit checklist, NOT implemented controls, NOT security certification. No production or Volvo-sensitive data in repository or test environment.

## Identity and access
- Four initially equal administrators, each with unique identity; configurable number, no super-admin. Prevent disabling/removing the last active admin; admin actions audited.
- Roles: Admin, Workshop, Department, Quality manager. Fine-grained grants per module/action: read/create/update/approve/export; per-department row scope. Deny by default. Menu visibility is presentation only, never authorization.
- For production use Microsoft Entra ID with corporate IT approval; validate identity and grants server-side on every API request and export. No shared credentials or passwords stored in config.
- Secure recovery, session expiry, account revocation, MFA per corporate policy, audit role changes. Explicitly test horizontal and vertical privilege escalation.

## Data classification and SharePoint
- Test only with sanitized synthetic Excel; inspect hidden sheets, metadata, links, comments and embedded content before sharing.
- Database is source of truth. SharePoint manager workbook is a least-privilege, filtered projection, not a backup; avoid exposing protected calibration documents or unauthorized departments.
- Prefer centrally approved Graph application identity, narrowly scoped SharePoint site permissions and protected secrets. Never commit tokens or tenant details. IT must approve tenant integration.
- Durable outbox after DB commit; idempotent worker, retry/backoff, lock/concurrency handling, last success timestamp and visible failed-sync status. Verify workbook row-level completeness and consistency after each test transaction.
- Document classification and download authorization enforced at service boundary; no public links for confidential files. Retention and DLP follow corporate policy.

## Audit and hardening
- Immutable/tamper-evident central audit of login, permission changes, receipt/issue, calibration, document access, export and sync failures; timestamp, actor, action, object, outcome; never log credentials or sensitive document contents.
- Threat model (STRIDE), OWASP ASVS controls mapped to architecture, dependency/SBOM review, SAST, secret scan, dependency vulnerabilities, signed release provenance, Windows installer/launcher integrity, TLS, encryption at rest and backup recovery tests.
- Penetration testing by approved independent party and corporate security review before go-live. Check actual Volvo requirements with its IT/security team; no claim of compliance without evidence.

## Acceptance tests (synthetic only)
1. Four distinct admins have equal rights, each action attributed; fifth admin can be added.
2. Basic user cannot open hidden module via direct route/API or query another department; deny all unauthorized export/download.
3. Admin cannot remove last active admin; changes to roles immediately affect access.
4. Receive multiple instruments, calibrate, issue individually; verify state/history/audit and Excel rows/fields match.
5. Simulate SharePoint outage, workbook open/locked, duplicate event, concurrent writes, retries and recovery; never report sync success before verification.
6. Verify secrets absent from repository, logs and build artifacts; dependency scan and vulnerability triage.
7. Restore database and documents from tested backup, compare audit and records.
8. Obtain corporate security approval before production deployment.

## Known gaps
Current desktop DEV is local/single-user. Sidebar role profiles are not authentication or authorization. Central backend, Entra integration, SharePoint sync, production audit and independent security validation are NOT complete.
