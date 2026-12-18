# VCK IT audit evidence

Run Security System Audit Center on the target workstation and export the IT ZIP.
The ZIP contains local findings, report ID, build identity and SHA-256 manifest.
A hash manifest detects changed contents but does not authenticate the producer.

The local audit reads the live database. The backup check restores the latest
locally accessible SQLite backup to a temporary database and checks integrity,
relations and attachment hashes within the documented size limits. It does not
replace a full operational restore or verify external files and cloud delivery.
The 24-hour age threshold is diagnostic. IT must define RPO and RTO.

Source/IT-Evidence contains the build commit, run, UTC timestamp, transitive NuGet
package inventory and known-vulnerability query. This inventory is not a full
SBOM of native libraries and bundled OCR models. Query results must be reviewed.
SAST, license review, Authenticode, endpoint protection and penetration testing
are not performed by this module.

IT acceptance record
- Confirm exact build, signature and trusted distribution source.
- Review dependency findings and native dependencies, licenses and SAST results.
- Confirm SharePoint ACL, MFA, DLP, device access and account revocation.
- Test full restore in isolation and record RPO/RTO and retention.
- Verify recent workstation reports and cloud delivery.
- Record evidence, date, responsible reviewer and accepted residual risks.

Metrology acceptance must separately cover methods, competence, uncertainty,
decision rules and validated calculation cases before operational release.
No completed status is implied by a successful software build.
