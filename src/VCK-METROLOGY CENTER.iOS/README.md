# VCK-METROLOGY CENTER — iPhone DEV 0.1.0

Native SwiftUI prototype for iPhone, iOS 17+. Only synthetic records. No company data, networking, credentials, PDF downloads or real writes. Windows source and release workflow are unchanged. Android remains planned.

## What to test
- Dashboard: six fictional instruments, valid/due soon/overdue/unknown/failed counts; tapping a tile filters the list.
- Search ID, name, department, serial; detail screen and due dates.
- Slovak, English and Czech UI, live language switch and persistent preferences; sample instrument names remain original English.
- Configurable alert horizon (1–52 weeks). Failed state takes precedence over date status. Refresh sample data.
- iPhone layout, accessibility text sizes and light/dark appearance require physical validation.

## Free physical-device test with a Mac
1. Clone the repository, open src/VCK-METROLOGY CENTER.iOS/CCKMobile.xcodeproj in Xcode.
2. Add your Apple Account in Xcode Settings → Accounts. Select CCKMobile target → Signing & Capabilities → your Personal Team. If bundle identifier conflicts, choose an unused identifier.
3. Connect iPhone, trust the Mac and enable Developer Mode if prompted. Select iPhone as run destination and press Run.
4. Xcode signs the app using your team. Free personal signing has limitations and may require periodic reinstallation. Do not share passwords or private signing keys.

## If you only have Windows
GitHub Actions can compile an **unsigned simulator** build on macOS, but it cannot be installed on a real iPhone. To test a native app via TestFlight, obtain an authorized Apple Developer Program account, configure Apple signing and App Store Connect, upload a signed archive and invite the tester. No Apple account or signing credentials are configured here. TestFlight is not enabled. Do not publish company data or unapproved enterprise branding.

## Future integration
iOS client → approved internal HTTPS API → central database and authorized document service. No direct SQLite/Excel or SharePoint secrets in mobile client. Entra ID or approved identity, secure token storage, per-request server-side department scope, audit and server validation. Build real intake/release and certificates only after API and authorization are implemented. Avoid local business-data caches until IT policy is agreed. Native SwiftUI is chosen for iPhone-first testing; Android may use Kotlin/Compose or a cross-platform client after evaluation, sharing API contracts rather than UI.

## Windows: physical iPhone via personal signing
The iOS workflow also builds an unsigned ARM64 iphoneos IPA, checks its platform and publishes a separate ios-dev-commit prerelease. Download CCK-MC.ipa from Releases, not the simulator artifact. Use https://sideloadly.io/ on Windows with a USB-connected iPhone and your own Apple Account. Sign/install locally; enable Developer Mode if prompted. Free personal signing normally expires after seven days. No Apple credentials belong in GitHub. Device installation is not validated by CI. Use only synthetic data.
