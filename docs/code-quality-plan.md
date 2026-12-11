# Code quality and maintainability plan
Goal: clear, professional, reviewable code with traceable decisions, not concealment of how it was authored.

## Repository hygiene
- Align version numbers in README, release notes and application metadata; remove stale claims only after verification.
- Keep Windows desktop, import/export and suspended web components separated; explicitly mark unsupported modules.
- Establish formatting (.editorconfig), analyzers and CI checks, nullable reference types where feasible, consistent naming and structured errors.
- Separate domain models, persistence, authorization, sync services and UI. Refactor incrementally without changing receipt/issue behavior.
- No fake production readiness, dead placeholder controls, embedded credentials, debug traces or sensitive sample data.
- Document public APIs and non-obvious business rules; keep comments concise and relevant.
- Add unit/integration tests for receipt lifecycle, calibration constraints, Excel projection, authorization and recovery.
- Use branch/PR reviews, small commits, build/test evidence, dependency license audit and reproducible release artifacts.

## Priorities
P0: secrets/data scan; explicit DEV status; access-control architecture and security review.
P1: tests for receipt/issue and Excel parity; account/role enforcement; error handling.
P2: SharePoint integration and resilience; documentation, packaging and operational readiness.

## Acceptance
A refactor is complete only when build, tests, static analysis and user-visible workflow checks pass; no undocumented behavioral change.
