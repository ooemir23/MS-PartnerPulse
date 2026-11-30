# Privacy Policy — MS PartnerPulse

**Effective Date:** November 30, 2026  
**Publisher:** OOE CO  

MS PartnerPulse is a local, zero-cloud desktop analytics client for Microsoft Store and Microsoft Partner Center developers.

## 1. Data We Process Locally
- **Entra ID API Credentials:** Your `Tenant ID`, `Client ID`, `Client Secret`, and optional `Store Product ID(s)` are encrypted and stored strictly on your Windows device using Windows Data Protection API (**DPAPI**, `crypt32.dll` `CryptProtectData`) under `%LocalAppData%\PartnerPulse\credentials.dpapi`.
- **Cached Analytics & Preferences:** Your most recent analytics snapshot, optional support reply email address, and imported `.csv` / `.tsv` report data are stored locally on your device so the app can load quickly and operate offline.
- **No Microsoft Account Password Prompt:** MS PartnerPulse never asks for or stores your personal Microsoft account password; API authentication uses official Microsoft Entra ID OAuth 2.0 `client_credentials` keys.

## 2. Network Connections
MS PartnerPulse communicates **only** directly from your device to official Microsoft endpoints:
- `https://login.microsoftonline.com` (Entra ID OAuth 2.0 token acquisition)
- `https://manage.devcenter.microsoft.com` (Microsoft Store Analytics, Failure Hits, and Reviews APIs)
- `https://partner.microsoft.com` (when using the optional built-in WebView2 Live Portal tab)

MS PartnerPulse operates with **zero third-party servers**, zero analytics trackers, and zero advertising SDKs.

## 3. Data Deletion
You can permanently delete all locally stored credentials, cached snapshots, and saved reply email from inside the app via **Account & Connect → Delete Saved Key** (`Anahtarı Kalıcı Sil`), or by uninstalling the app and deleting `%LocalAppData%\PartnerPulse`.

## 4. Contact
For privacy or support inquiries, please open an issue on the [MS PartnerPulse GitHub repository](https://github.com/ooemir23/MS-PartnerPulse).
