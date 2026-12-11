# Desktop UX review and restrained redesign — 2026-12-11
Status: review criteria and implementation plan; not a verified visual redesign.

## Observed baseline
Windows Forms desktop application. Sidebar width is adjustable, scrollable and persisted; sidebar profiles and quick overview exist. Documentation explicitly says physical mouse/DPI visual checks remain to be done. Mockups/screenshots are not proof of actual app appearance.

## UX goals
- First-time basic user can receive an instrument, locate calibration and issue it without training.
- Keep existing workflows, business rules, role visibility and keyboard access.
- Calm visual system: consistent spacing, typography, contrast, input widths, labels and status chips; no decorative animation.
- Main dashboard: overdue/due soon, active receipts, awaiting issue, actionable alerts. No invented data; show empty/error states.
- Sidebar: grouped navigation, keyboard accessible, vertical scroll, clear selected state, collapsible sections, resize persistence; avoid clipping at 125/150/200% DPI.
- Receipt/issue: guided sections with explicit primary action, required field markers, validation next to fields, clear confirmation and error recovery.
- Settings: My preferences for all; Users & permissions and system settings only for authorized admins; visibility is not security.
- Accessible defaults: keyboard-only workflow, tab order, screen-reader labels where possible, >=4.5:1 text contrast target, non-color-only status indicators.
- Confirm before irreversible actions; show last Excel export timestamp and sync failure without claiming real-time status.

## Visual acceptance matrix
Test Windows 11 at 100%, 125%, 150%, 200% DPI; 1366x768 and 1920x1080; light/dark where supported; long Slovak labels; basic and admin profiles; empty/large tables; mouse/keyboard; offline and sync error. Capture actual app screenshots before and after and review with users.

## Implementation sequence
1. Capture real current UI and list layout defects; no redesign from conceptual mockups.
2. Centralize typography, spacing, component styling and responsive layout constraints.
3. Improve dashboard/sidebar and receipt/issue first; keep UI behavior covered by regression tests.
4. Run actual Windows screenshot and interaction review; fix clipping, focus, scrolling and visual hierarchy.
5. Only then update documentation and screenshots to match released build.

## Security boundary
Do not expose hidden/unauthorized modules through keyboard shortcuts, export or direct actions. Backend authorization is separate and required before corporate use.
