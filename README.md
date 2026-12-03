# CrackerBlock Guardian v2.0

**CrackerBlock Guardian** is a hardened Windows (.NET 9) **Application Blocker, HTTPS Website Filter, Parental Protection Suite, and Focus Timer** engineered with OS-level anti-tamper defense, bilingual **English & Sri Lankan Sinhala (`සිංහල`)** UI, and a standalone **Ed25519-signed License, Feedback & Update Server** supporting **Sri Lanka LKR (PayHere)** monetization.

---

## Key Features

### 1. Application & Process Enforcement (`AppBlocker.Service`)
- **Real-Time Process Locking:** Blocks distracting `.exe` apps, games, and background tools on a continuous background loop.
- **Anti-Rename Protection:** Inspects PE header `OriginalFilename` and executable paths so renaming an `.exe` does not bypass blocking.
- **Temporary Unlocks:** Master PIN-gated temporary unlocks (`15m`, `30m`, `1h`) with automatic relock.
- **Tor Browser & Bypass Guard:** Whenever website filtering is active, automatically terminates Tor daemon (`tor.exe`), pluggable transports (`lyrebird.exe`, `obfs4proxy.exe`, `snowflake-client.exe`), and Tor Browser's bundled `firefox.exe` — without affecting standard Mozilla Firefox installations.

### 2. On-Demand HTTPS Website Filtering & Redirects
- **Domain Blocking & Redirects:** Intercepts blocked domains (including subdomains and domain clusters) and either serves a clean block page or redirects to a productive destination.
- **On-Demand & Health-Verified Proxy:** Only enables the local Windows WinINet proxy (`127.0.0.1:18888`) when the proxy listener is actively bound **and** at least one website rule or Safe Child Shield is enabled.
- **Zero-Dead-Internet Reboot Safety:** Handles Windows `SessionEnding` before user registry hives (`NTUSER.DAT`) flush to disk, runs direct TCP port `18888` health fail-safes on logon, and starts `AppBlockerService` with fast non-blocking `start= auto`.
- **Browser Hardening:** Disables Incognito/Private browsing and DNS-over-HTTPS (DoH) bypasses across Chrome, Edge, Brave, and Firefox (and cleans all policies across `HKLM`, `HKCU`, and `HKEY_USERS` on uninstall).

### 3. Focus Timer, Strict Lock & Custom Time Windows
- **Interactive Focus Sprints:** Presets (`1m Quick Test`, `25m Pomodoro`, `50m Deep Work`, `90m Flow State`) plus custom durations (`1–180` minutes).
- **Live Scope Transparency:** Displays the exact Apps & Websites enforced during a sprint, live intercept counts, exact end time, and a warning when no rules are configured yet.
- **Strict Lock (Nuclear) Mode:** Disables pausing protection, early sprint cancellation, app unlocks, and `mmc.exe` (`services.msc`) until the timer finishes.
- **Custom Time Windows:** Create weekday/time-range schedules (including overnight windows across midnight) plus a one-click **Fill 2m Test** helper for fast live verification.

### 4. Safe Child Shield (Parental Protection)
- One-click protection covering **Adult & Gambling sites**, **Social Media**, **Addictive Games & Launchers**, **Strict SafeSearch** (Google, Bing, YouTube, DuckDuckGo), and **VPN / Tor / Web Proxy Unblockers**.

### 5. OS-Level Anti-Tamper Defense
- **Master PIN & Emergency Recovery Key:** Salted PBKDF2 Master PIN with brute-force lockout and Base32 `CB-XXXX-XXXX-XXXX` Emergency Recovery Key reset flow.
- **Hardened Windows Service DACL:** Applies SDDL permissions (`sc.exe sdset`) denying unauthorized `services.msc` / `sc.exe stop` attempts unless authorized via PIN-verified `AuthorizeShutdown` IPC.
- **Dual-Process Mutual Watchdog:** `AppBlocker.Service` and `AppBlocker.Watchdog` monitor each other continuously and resurrect immediately on forced termination, while distinguishing genuine OS shutdown (`OnShutdown`) from tamper attempts.
- **Authenticated Named Pipe IPC:** Sliding 30-minute session tokens with automatic revocation and audit logging if the UI closes unexpectedly.
- **Safe Mode (`SafeBoot`) & Visible Windows Auto-Start:** Registers under `SafeBoot\Minimal` and `SafeBoot\Network`, and automatically opens the CrackerBlock UI visibly (`--startup`) on power-on without triggering hidden UAC prompts.

### 6. Bilingual UI, Licensing, Feedback & Signed Updates
- **English & Natural Everyday Sinhala (`සිංහල`):** Instant live switching across every screen without restarting.
- **Online & Offline-Capable Licensing:** `fp_v2` hardware fingerprinting (3-of-5 fuzzy match for hardware upgrades), direct proxy-bypassing HTTPS client, pinned **Ed25519** signature verification, 14-day offline lease grace, 24-hour background heartbeat, and self-service PC transfer.
- **In-App User Feedback & About/Updates:** Users can send bug reports/feature requests directly to the encrypted server database and check for **Ed25519-signed software updates** from **Settings → About CrackerBlock**.

---

## Architecture

```text
d:\Locker
├── AppBlocker.Core/                  # Shared engines, EF Core SQLite DB, crypto, IPC, diagnostics
├── AppBlocker.Service/               # Windows Service (LocalSystem) enforcement & heartbeat host
├── AppBlocker.Watchdog/              # Mutual anti-tamper companion & PIN-gated CLI helper
├── AppBlocker.UI/                    # WPF (.NET 9) Dashboard UI, Tray, English/Sinhala localization
├── CrackerBlock.Launcher/            # Single-file launcher (CrackerBlock.exe)
├── AppBlocker.Tests/                 # xUnit test suite (91 tests)
├── CrackerBlock.LicenseServer/       # Standalone stealth ASP.NET Core 9 + SQLCipher + Ed25519 API
│   ├── src/CrackerBlock.LicenseServer/
│   ├── tests/CrackerBlock.LicenseServer.Tests/   # Integration & crypto test suite (11 tests)
│   ├── checkout-demo/                # LKR Buy Page (buy.html) & Zero-Account PayHere Simulator
│   ├── nginx/                        # Stealth TLS 1.3 reverse proxy config
│   └── scripts/                      # admin-cli.sh, setup-ssl.sh, backup-to-s3.sh
├── build_release_v2.ps1 / .bat       # Automated Release_v2.0 packager
├── install_service.bat               # Developer Debug service installer
└── uninstall_service.bat             # Full clean service/policy/proxy uninstaller
```

---

## Prerequisites

- **OS:** Windows 10 / Windows 11 (x64)
- **SDK / Runtime:** [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) (Desktop Runtime + ASP.NET Core Runtime)
- **Administrator Privileges:** Required for installing/uninstalling `AppBlockerService`, browser enterprise policies, and Machine Root CA trust.

---

## Build, Test & Package

### 1. Build & Run All Unit Tests (Desktop — 91 Tests)
```powershell
dotnet build AppBlocker.sln -c Release
dotnet test AppBlocker.sln -c Release --no-build
```

### 2. Build & Run License Server Tests (11 Tests)
```powershell
dotnet test CrackerBlock.LicenseServer\CrackerBlock.LicenseServer.sln -c Release
```

### 3. Create the `Release_v2.0` Distribution Package
Make sure any running `AppBlockerService` is stopped first, then run:
```powershell
.\build_release_v2.ps1
```
*(or double-click `build_release_v2.bat`)*

This produces `Release_v2.0\` containing:
- `CrackerBlock.exe` (single-file launcher)
- `Dashboard\` (`AppBlocker.UI.exe` and dependencies)
- `Service\` (`AppBlocker.Service.exe` + `AppBlocker.Watchdog.exe`)
- `Start_CrackerBlock.bat` & `Uninstall_CrackerBlock.bat`
- Automatically preserves any local `license_server.json` inside `Release_v2.0\`.

---

## Installation & Clean Uninstall

### Install & Launch
- Double-click **`Release_v2.0\CrackerBlock.exe`** (or run `Release_v2.0\Start_CrackerBlock.bat`).
- Accept the one-time Windows UAC prompt to install and start `AppBlockerService`.
- Create your **Master PIN (4–8 digits)** and save your **Emergency Recovery Key**.

### Clean Uninstall
- Right-click **`Release_v2.0\Uninstall_CrackerBlock.bat`** → **Run as administrator**.
- Verify your Master PIN (or Emergency Recovery Key) when prompted.
- Choose **`N`** to keep your rules/license (ideal before upgrading), or **`Y`** for a complete factory wipe.
- Cleanly removes `AppBlockerService`, Watchdog, SafeBoot entries, Startup entries, Chrome/Edge/Brave/Firefox policies, and restores `ProxyEnable = 0` across all Windows registry hives.

---

## Online Licensing, Feedback & Updates Configuration

CrackerBlock Desktop reads `license_server.json` (gitignored) from any of:
1. `%ProgramData%\AppBlocker\license_server.json`
2. `<AppDirectory>\license_server.json`
3. `Release_v2.0\license_server.json`

Example `license_server.json`:
```json
{
  "serverBaseUrl": "https://sync.yourdomain.com",
  "pinnedPublicKeyBase64": "<32-byte-Ed25519-public-key-base64>",
  "requestHmacSecret": "<64-char-hex-hmac-secret>",
  "buyWebsiteUrl": "https://yourdomain.com/buy"
}
```

### Operator Admin CLI (on AWS EC2 via SSH on `127.0.0.1:5051`)
See [`CrackerBlock.LicenseServer/README.md`](CrackerBlock.LicenseServer/README.md) for full Docker + Nginx + Let's Encrypt EC2 deployment instructions. Common operator commands:

```bash
./scripts/admin-cli.sh stats                                           # View active licenses, devices & LKR revenue
./scripts/admin-cli.sh pubkey                                          # Print pinned Ed25519 public key
./scripts/admin-cli.sh issue lifetime_1pc buyer@gmail.com "Note"       # Manually issue a CB-XXXX-XXXX-XXXX key
./scripts/admin-cli.sh revoke <licenseIdOrPrefix> "Reason"             # Remotely revoke a license
./scripts/admin-cli.sh feedback                                        # Read user feedback submitted from the app
./scripts/admin-cli.sh release                                         # View active published version
./scripts/admin-cli.sh set-release 2.1.0 "<url>" "<sha256>" "<notes>"  # Publish a signed update to all users
```

### Testing PayHere LKR Checkout Without a Live Merchant Account
Run the included local checkout page and zero-account PayHere webhook simulator:
```powershell
& "D:\Locker\CrackerBlock.LicenseServer\checkout-demo\run-checkout-simulator.ps1" -FetchFromEc2
```
Open `http://127.0.0.1:8088/buy.html` to test checkout initialization, tampered `md5sig` rejection, card declines, duplicate webhook idempotency, and real SQLCipher license key issuance end-to-end.

---

## Data & Persistence Paths

- **Desktop Database & Config:** `C:\ProgramData\AppBlocker\` (`appblocker.db`, `license.dat`, `safechild.json`, `ui_language.txt`)
- **Server Encrypted Database:** `CrackerBlock.LicenseServer/data/cb_licenses.db` (AES-256 SQLCipher)
- **Secrets Policy:** `.env`, `license_server.json`, `Release_v2.0/`, and `*.db` are gitignored and must never be committed to source control.
