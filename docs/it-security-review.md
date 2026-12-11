# VCK Metrology Center — IT/security review packet
Status: DEV proposal; not approved for corporate production. Prepared 2026-12-11.

## Purpose and scope
Windows desktop metrology application: instrument inventory, receipts/issues, calibration records and controlled manager Excel projection to SharePoint. Only synthetic data used in development. Source repository is public; no corporate data, URLs, tokens, credentials, document metadata or internal architecture may be committed.

## Current verified boundaries
- Desktop DEV uses local SQLite and local role/menu profiles; these do not enforce multi-user authentication or server-side authorization.
- Receipt/issue is partially implemented; full Windows acceptance and Excel field reconciliation are pending.
- Excel mirror is a local export prototype; live SharePoint integration, reliable retries and multi-user permissions are not complete.
- Corporate production suitability, penetration testing and policy alignment are unverified.

## Requested architecture decisions from corporate IT
1. Confirm corporate security classification, approved hosting/data residency, retention and backup requirements.
2. Approve Entra ID sign-in, MFA and role/group mapping, including four equal admins with individual identities.
3. Approve service-side enforcement of least privilege and department row-level restrictions.
4. Approve Graph app registration and narrowly scoped site access to a designated test SharePoint workbook. Do not grant tenant-wide permissions.
5. Decide whether management workbook is read-only and which fields/labels can be disclosed.
6. Approve code-signing and software deployment/update process; determine whether public GitHub distribution is permitted.
7. Agree on audit logging, incident response, vulnerability remediation SLAs, independent penetration test and formal go-live gate.

## Demonstration (synthetic data only)
- Four admin accounts, separate audit identities; basic account denied restricted module and export.
- Receipt -> calibration -> issue; database, history and generated workbook field-by-field comparison.
- SharePoint sync failure, retry, concurrent edits and stale status; no false success.
- Dependency/SBOM and secret scanning evidence; restore test and signed build verification.

## Evidence required before approval
Architecture/data-flow diagram, threat model, RBAC matrix, data inventory/classification, test results, dependency license inventory, SBOM, vulnerability reports, security assessment, operations/runbook, rollback and backup evidence. See security-audit-plan.md.

## Open source
Public source visibility is not a license grant. Select a license only after confirming ownership and third-party rights with employer/legal; add LICENSE, copyright attribution and third-party notices. Public source does not substitute for corporate security review.
