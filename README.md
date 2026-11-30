# MS PartnerPulse

<p align="center">
  <img src="packaging/msix/Assets/Square300x300Logo.png" alt="MS PartnerPulse Logo" width="110" />
</p>

**Zero-cloud Microsoft Partner Center analytics cockpit for Windows 10 and Windows 11 developers.**

MS PartnerPulse connects directly from your desktop to the official **Microsoft Store Analytics, Failure Hits & Reviews APIs** so you can track downloads, Pro / add-on revenue, estimated net payout, user reviews, app health/crashes, and opt-in usage metrics across your Microsoft Store portfolio.

---

## Who Is MS PartnerPulse For? / Kimler İçin?

- **Microsoft Store App & Game Publishers:** Built specifically for **Windows developers and publishers** with apps listed in Microsoft Partner Center who want an instant native analytics dashboard without waiting on heavy browser portals.
- **Indie Developers Selling Pro Add-ons & Subscriptions:** Track daily/weekly/monthly/custom sales, compare against the previous period, and see estimated net proceeds (`~85%` Store developer share).
- **Support-Focused Makers:** Monitor star ratings and reply directly to Microsoft Store customer reviews (`POST /v1.0/my/reviews/responses`) from one desktop screen.
- **Privacy & 2FA-First Developers:** Designed for accounts protected with Passkeys/2FA — never asks for your Microsoft password, stores Entra ID keys locally with Windows DPAPI, and sends zero telemetry to third-party servers.
- *(Note: MS PartnerPulse is an independent developer tool built on official Microsoft Partner Center APIs and is not an official Microsoft product.)*

> **Kimler için tasarlandı?** Microsoft Partner Center'da uygulaması yayınlanan bağımsız geliştiriciler, Windows uygulama yayıncıları ve Pro/abonelik geliriyle kullanıcı yorumlarını tek masaüstü panelden, şifre paylaşmadan ve üçüncü taraf bulut sunucusu olmadan takip etmek isteyen mağaza sahipleri için tasarlanmıştır.

---

## Screenshots

### Overview & Clickable Acquisition Details (Dark Theme)
![Overview Dark](docs/screenshots/02_overview_dark.png)

### Detailed Acquisitions, Windows OS Breakdown & Usage Engagement
![Acquisitions Dark](docs/screenshots/05_acquisitions_dark.png)

### Customer Reviews & Direct In-App Replies
![Reviews Dark](docs/screenshots/06_reviews_dark.png)

### Fluent Light Theme & Guided 2-Minute Entra ID Setup
| Overview (Light) | Guided API Setup (Turkish / English) |
| --- | --- |
| ![Overview Light](docs/screenshots/03_overview_light.png) | ![Onboarding Setup](docs/screenshots/04_onboarding_step2.png) |

---

## Key Features

- **Flexible Timeframes & Instant 90-Day Slicing:** Switch instantly between **Daily**, **Weekly**, **Monthly**, **90D**, and **Custom** date ranges, plus optional **Live (60s)** auto-refresh.
- **Clickable Executive KPI Cards:** Click **Total Acquisitions** to inspect day-by-day installs by full country name, Windows OS (`Windows 11` / `Windows 10`), and Store client source.
- **Desktop Tray Alerts:** System tray icon (`Aç / Yenile / Çıkış`) with native Windows balloon notifications whenever new installs, Pro/subscription sales, or customer reviews arrive.
- **Health & Release Tracking:** Inspect Windows crash/hang `failurehits` telemetry and live Store portfolio status.
- **Embedded WebView2 Live Portal & CSV Auto-Import:** Browse Partner Center inside the app (auto-importing downloaded `.csv` reports), drag & drop reports offline, or export cleaned `.csv` tables.
- **Zero Cloud & Local DPAPI Encryption:** Credentials are encrypted locally under `%LocalAppData%\PartnerPulse\credentials.dpapi` via `crypt32.dll` (`CryptProtectData`).

---

## Build, Test & Store MSIX Packaging

```powershell
# Build Release, run unit tests, and run headless --smoke-test
powershell -ExecutionPolicy Bypass -File scripts\build.ps1

# Package self-contained win-x64 Microsoft Store MSIX under dist\
powershell -ExecutionPolicy Bypass -File scripts\build-msix.ps1
```

## Privacy Policy

See [PRIVACY.md](PRIVACY.md).
