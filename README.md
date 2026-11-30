# MS PartnerPulse

**Zero-cloud Microsoft Partner Center analytics cockpit for Windows 10 and Windows 11 developers.**

MS PartnerPulse connects directly from your desktop to the official **Microsoft Store Analytics, Failure Hits & Reviews APIs** so you can track downloads, Pro / add-on sales, estimated net revenue, user reviews, app health/crashes, and opt-in usage metrics across your Store apps.

## Highlights

- **Windows 10 & Windows 11 Native (`.NET 10 WPF`):** Built with Fluent Dark / Light themes, vector charts, system tray integration, and Microsoft-inspired 4-tile branding.
- **Flexible Date Ranges & 90-Day Instant Slicing:** Switch instantly between **Daily**, **Weekly**, **Monthly**, **90D**, and **Custom** date ranges with an optional **Live (60s)** auto-refresh mode.
- **Clickable KPI Breakdown:** Click **Total Acquisitions** on the Overview screen to inspect exact day, full country name, Windows OS version, and Store client breakdown.
- **In-App Review Replies:** View customer reviews, star distributions, and submit public or private developer responses directly from **MS PartnerPulse** (`POST /v1.0/my/reviews/responses`).
- **Health & Release Tracking:** Inspect Windows crash/hang `failurehits` telemetry and your Store app portfolio submission status.
- **Desktop Notifications:** Optional Windows tray notifications when new installs, Pro/subscription sales, or customer reviews arrive.
- **2FA-Safe & Zero Cloud:** Uses official **Microsoft Entra ID** (`client_credentials`) keys encrypted locally with Windows DPAPI (`crypt32.dll`). Never asks for your Microsoft password and never touches third-party servers.
- **Demo Mode, Embedded Web Portal & CSV Auto-Import:** Explore immediately in Demo Mode, browse Partner Center inside the embedded WebView2 portal (auto-importing downloaded `.csv` files), or drag & drop exported Partner Center reports.

## Build, Test & Store MSIX Packaging

```powershell
# Build Release, run unit tests, and run headless --smoke-test
powershell -ExecutionPolicy Bypass -File scripts\build.ps1

# Package self-contained win-x64 Microsoft Store MSIX under dist\
powershell -ExecutionPolicy Bypass -File scripts\build-msix.ps1
```

## Privacy

See [PRIVACY.md](PRIVACY.md).
