<div align="center">

<img src="docs/assets/clearpulse-logo.png" alt="ClearPulse logo" width="76" />

# ClearPulse

**Windows maintenance, cleanup, and optimization - fast, local, reversible.**

A native WPF desktop utility for Windows 10 and 11. It scans first, shows every finding,
writes verified `.reg` backups before touching the registry, and removes only what you leave checked.

[![Latest release](https://img.shields.io/github/v/release/IlyasZiganshn/clearpulse?label=latest&sort=semver&color=2ea043)](https://github.com/IlyasZiganshn/clearpulse/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/IlyasZiganshn/clearpulse/total)](https://github.com/IlyasZiganshn/clearpulse/releases)
[![Build](https://github.com/IlyasZiganshn/clearpulse/actions/workflows/ci.yml/badge.svg)](https://github.com/IlyasZiganshn/clearpulse/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

English · [Русский](README.ru.md)

[Download](#download) · [Screenshots](#screenshots) · [Modules](#modules) · [Safety model](#safety-model) · [Build from source](#build-from-source)

<br />

<img src="docs/screenshots/dashboard-dark.png" alt="ClearPulse System Overview in dark theme" width="880" />

</div>

---

## Download

Binaries live on the [releases page](https://github.com/IlyasZiganshn/clearpulse/releases/latest).
Both distributions are self-contained - **no separate .NET runtime required**.

### One-line PowerShell install

```powershell
irm https://github.com/IlyasZiganshn/clearpulse/releases/latest/download/install.ps1 | iex
```

`install.ps1` resolves the latest release, downloads the archive or MSI, **checks its SHA-256 hash**
against `SHA256SUMS.txt`, and installs. Run an elevated PowerShell for a per-machine MSI install, or
pass `-Portable` for a per-user folder install without UAC:

```powershell
& ([scriptblock]::Create((irm https://github.com/IlyasZiganshn/clearpulse/releases/latest/download/install.ps1))) -Portable
```

### Version 1.1.1 packages

Build this version from source below or choose a published version on the releases page.

| File | Size | Notes |
| --- | --- | --- |
| `ClearPulse-1.1.1-win-x64.msi` | ~55 MB | Choose the install folder, desktop and Start menu shortcuts, then optionally start ClearPulse. |
| `ClearPulse-1.1.1-win-x64-portable.zip` | ~64 MB | Portable archive - extract anywhere and launch `ClearPulse.exe`. |
| `SHA256SUMS.txt` | 1 KB | Published checksums for both release artifacts. |

[Shortcut options](docs/screenshots/installer-shortcuts.png) · [Installation folder](docs/screenshots/installer-folder.png)

Verify an installer before running it:

```powershell
Get-FileHash .\ClearPulse-1.1.1-win-x64.msi -Algorithm SHA256
```

> **Unsigned binaries.** Releases are not Authenticode-signed yet, so Windows SmartScreen displays
> *"Windows protected your PC"* on first launch. Compare against `SHA256SUMS.txt`, then choose
> *More info → Run anyway*. Signing setup is documented in [docs/RELEASE_AND_SIGNING.md](docs/RELEASE_AND_SIGNING.md).

**System requirements:** 64-bit Windows 10 (1809+) or Windows 11. Runs as a standard user and asks
for elevation only when an action needs it (per-machine install, HKLM writes, restore points, DISM).

---

## Screenshots

| Quick Clean (Dark, EN) | Quick Clean (Light, RU) |
| --- | --- |
| ![Quick Clean scan results](docs/screenshots/quick-clean-results.png) | ![Quick Clean in Russian light theme](docs/screenshots/quick-clean-ru.png) |

| Disk Analyzer (folder selection) | Registry Cleaner (audit & key inspector) |
| --- | --- |
| ![Disk Analyzer](docs/screenshots/disk-analyzer.png) | ![Registry Cleaner audit](docs/screenshots/registry-cleaner.png) |

<details>
<summary>Dashboard in Light theme</summary>

<p align="center">
  <img src="docs/screenshots/dashboard-light.png" alt="ClearPulse System Overview in light theme" width="840" />
</p>

</details>

---

## Modules

By default, ClearPulse groups everyday tasks into **5 simple sidebar hubs** (**Home**, **Cleanup**, **Storage & Apps**, **Startup & Speed**, **Settings**). Enabling **Advanced tools** in the sidebar footer or Settings reveals **Registry**, **System Maintenance**, **System Information**, and **Backup & Restore** across **15 screens** total:

| Module | What it does |
| --- | --- |
| **Quick Clean** | Guided single-pass scan with per-category toggles, file preview, and restore-point prompt |
| **Dashboard** | Live CPU, RAM, and drive telemetry, quick actions, and recent maintenance history |
| **Health Check** | Read-only pass across temp files, browser caches, startup items, and Windows maintenance |
| **Custom Cleanup** | Targeted Windows and app cache selection with Recycle Bin or permanent deletion mode |
| **Registry Cleaner** | Conservative scan for broken/orphaned entries; writes a `.reg` backup before any fix |
| **Software Uninstaller** | Inventory of Win32/MSI and Store apps with leftover folder scanning |
| **Startup Manager** | Enable or disable startup entries and scheduled tasks; system entries stay protected |
| **Disk Analyzer** | Interactive folder treemap, file-type distribution, and Top 100 largest files |
| **Duplicate Finder** | Exact SHA-256 content hashing (never matches by name alone) |
| **System Information** | CPU, memory, GPUs, disks, volumes, and network adapters |
| **System Maintenance** | DISM component store cleanup and Windows Update cache maintenance |
| **Performance Optimizer** | Process memory overview; critical Windows processes are marked and blocked from termination |
| **Privacy** | Selective clearing of browser caches, cookies, and browsing history |
| **Backup & Restore** | Verified `.reg` snapshots, operation audit logs, and System Restore point creation |
| **Settings** | Runtime Light/Dark theme, English/Russian UI (`377` keys each), Simple/Advanced mode, exclusions |

Everything runs locally. ClearPulse makes no network requests with your data and contains no telemetry.

---

## Safety model

No destructive operation runs without a preview, explicit confirmation, and a recovery path where
Windows supports one. Full implementation details are in [docs/SAFETY.md](docs/SAFETY.md).

- **Read-only scans.** Scanning populates results only; nothing is modified until you confirm.
- **Safe defaults.** Quick Clean pre-selects safe cache and temp categories. Logs, Recycle Bin,
  and browser history start unchecked or live in separate tools.
- **Mandatory `.reg` backups.** Every Registry Cleaner change first writes and verifies a `.reg`
  snapshot under `%LOCALAPPDATA%\ClearPulse\Backups`, restorable from inside the app.
- **Restore point option.** Cleaning Windows system areas offers a System Restore point first.
- **Protected-path guards.** `ProtectedPathGuard` blocks drive roots, Windows system prefixes,
  critical registry hives, and user-defined exclusions.
- **Minimum privilege.** Runs unprivileged by default and elevates only per operation.

Visual QA notes and screenshot verification history live in [docs/visual-qa-report.md](docs/visual-qa-report.md).

---

## Updating and uninstalling

Install a newer MSI over an existing one - major upgrades preserve settings and `.reg` backups in
`%LOCALAPPDATA%\ClearPulse`.

Uninstall via **Settings → Apps → ClearPulse** or PowerShell:

```powershell
Get-Package ClearPulse | Uninstall-Package
```

Portable builds leave no registry entries; delete the extracted folder to remove the app.

---

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows 10/11, plus
[WiX Toolset v5](https://wixtoolset.org/) (`dotnet tool install --global wix --version 5.0.2`)
when building the MSI.

```powershell
dotnet restore ClearPulse.sln
dotnet build ClearPulse.sln -c Release -warnaserror
dotnet run --project src/ClearPulse.App/ClearPulse.App.csproj -c Release
```

Build the self-contained publish folder, WiX MSI, portable ZIP, checksums, and manifest into
`artifacts/release/`:

```powershell
.\scripts\release.ps1 -Version 1.1.1
```

See [docs/RELEASE_AND_SIGNING.md](docs/RELEASE_AND_SIGNING.md) for CI release automation and code
signing details.

### Testing

```powershell
# Unit and integration tests (23)
dotnet test tests/ClearPulse.Tests/ClearPulse.Tests.csproj -c Release --filter "FullyQualifiedName!~SystemRestorePointCreation"

# Desktop UI automation (12 scenarios against a published binary)
pip install -r tests/e2e/requirements.txt
$env:APP_PATH = "artifacts\release\app\win-x64\ClearPulse.exe"
python -m pytest tests/e2e/tests -v
```

The command skips the Windows restore point creation test. Use a test machine for the full suite and MSI smoke tests. See [the installer checks](docs/RELEASE_AND_SIGNING.md#installer-checks).

### Project layout

```text
src/ClearPulse.Core            Domain models, service contracts, ProtectedPathGuard
src/ClearPulse.Infrastructure  Windows services: cleanup, registry audit, backups, localization
src/ClearPulse.App             WPF shell, MVVM view models, Light/Dark themes, controls
tests/ClearPulse.Tests         xUnit unit & integration suite
tests/e2e                      pywinauto desktop UI test suite
installer/wix                  WiX v5 MSI installer definition
tests/visual                   Screenshot capture and comparison tools
tests/installer                Install, shortcut and uninstall validation
scripts                        Release packaging, signing, and publishing
docs                           Safety model, release guide, QA report, and screenshots
```

Built with C#, .NET 10, WPF, `CommunityToolkit.Mvvm`, and `Microsoft.Extensions.DependencyInjection`.

---

## Contributing & License

Pull requests and bug reports are welcome - read [CONTRIBUTING.md](CONTRIBUTING.md) first.
Report security or path-guard bypass bugs privately via [SECURITY.md](SECURITY.md).

Licensed under the [MIT License](LICENSE).
