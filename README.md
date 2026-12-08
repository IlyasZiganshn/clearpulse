<div align="center">

# ClearPulse

**Windows maintenance, cleanup and optimization — fast, transparent, reversible.**

A native WPF desktop app for Windows 10 and 11. It scans first, shows you exactly what it found,
and only removes what you leave selected. Registry changes are backed up before they happen, and
system-area cleanups offer a restore point first.

[![Latest release](https://img.shields.io/github/v/release/IlyasZiganshn/clearpulse?label=latest&sort=semver&color=2ea043)](https://github.com/IlyasZiganshn/clearpulse/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/IlyasZiganshn/clearpulse/total)](https://github.com/IlyasZiganshn/clearpulse/releases)
[![Build](https://github.com/IlyasZiganshn/clearpulse/actions/workflows/ci.yml/badge.svg)](https://github.com/IlyasZiganshn/clearpulse/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

[Download](#download) · [Screenshots](#screenshots) · [Safety](#safety-model) · [Build from source](#build-from-source)

</div>

---

## Download

Everything is published on the [releases page](https://github.com/IlyasZiganshn/clearpulse/releases/latest).
Two ways to install, both self-contained — **no .NET runtime needed**.

### Option 1 — one line in PowerShell

```powershell
irm https://github.com/IlyasZiganshn/clearpulse/releases/latest/download/install.ps1 | iex
```

The script resolves the newest release, downloads it, **verifies its SHA-256 checksum** against the
release's `SHA256SUMS.txt`, and installs. Run PowerShell as administrator for the standard install,
or add `-Portable` for a per-user install that needs no elevation:

```powershell
& ([scriptblock]::Create((irm https://github.com/IlyasZiganshn/clearpulse/releases/latest/download/install.ps1))) -Portable
```

### Option 2 — download and run

| File | Size | What it is |
| --- | --- | --- |
| `ClearPulse-1.0.0-win-x64.msi` | ~52 MB | Installer. Per-machine install in `Program Files`, Start Menu shortcut, normal uninstall entry. |
| `ClearPulse-1.0.0-win-x64-portable.zip` | ~64 MB | Portable. Unpack anywhere, run `ClearPulse.exe`, no registry footprint. |
| `SHA256SUMS.txt` | 1 KB | Checksums for both files above. |

Verify a download before running it:

```powershell
Get-FileHash .\ClearPulse-1.0.0-win-x64.msi -Algorithm SHA256
```

> **Unsigned build.** ClearPulse is not code-signed yet, so Windows SmartScreen shows
> "Windows protected your PC" on first run. Click *More info → Run anyway*, or verify the checksum
> first — that is the check the signature would otherwise provide. See
> [docs/RELEASE_AND_SIGNING.md](docs/RELEASE_AND_SIGNING.md) for the signing plan.

**Requirements:** Windows 10 (1809+) or Windows 11, 64-bit. Administrator rights are requested only
for operations that need them (per-machine install, registry changes, system restore points).

The one-line install above downloads a script and runs it, so it needs PowerShell. If your security
policy blocks that, either use the explicit download below or run the script's actions by hand — it
only downloads the MSI, checks its SHA-256 against `SHA256SUMS.txt`, and runs `msiexec`.

---

## Screenshots

| Dashboard (light) | Dashboard (dark) |
| --- | --- |
| ![Dashboard light](docs/screenshots/dashboard-light.png) | ![Dashboard dark](docs/screenshots/dashboard-dark.png) |

| Quick Clean — scan, keep what you want, clean | Registry cleaner with risk classification |
| --- | --- |
| ![Quick Clean results](docs/screenshots/quick-clean-results.png) | ![Registry cleaner](docs/screenshots/registry-cleaner.png) |

| Disk analyzer | Russian UI, light theme |
| --- | --- |
| ![Disk analyzer](docs/screenshots/disk-analyzer.png) | ![Russian localisation](docs/screenshots/quick-clean-ru.png) |

---

## What it does

**Quick Clean** is the one-pass path: scan, review, exclude what you want to keep, clean. Everything
else is available when you need it.

| Module | What it does |
| --- | --- |
| Quick Clean | Guided scan and cleanup across the usual space consumers, with per-category opt-out |
| Health Check | Read-only assessment of disk, startup and update state with per-finding explanations |
| Custom Cleanup | Point it at any folder, preview matches, remove what you select |
| Registry Cleaner | Conservative scan, risk-classified findings, `.reg` backup required before any change |
| Uninstaller | Inventory of installed programs with publisher, size and silent-uninstall support |
| Startup Manager | Enable or disable startup entries, system entries marked and protected |
| Privacy Sweeper | Browser cache, cookies and history across installed browsers |
| Disk Analyzer | Treemap and table views of what is actually using space |
| Duplicate Finder | SHA-256 based duplicate detection — identical content, not similar names |
| Performance Optimizer | Process memory view with system processes protected from termination |
| Maintenance | DISM component cleanup and Windows Update cache maintenance, with restore point offer |
| System Information | CPU, memory, GPUs, disks, volumes, network adapters |
| Backup & Restore | Registry backup history and Windows restore point creation |
| Settings | Light/dark theme, English/Russian, scan scope, confirmation behaviour |

Everything is local. ClearPulse makes no network calls with your data and has no telemetry.

---

## Safety model

The design rule is that nothing destructive happens without a preview, a confirmation, and a way
back.

- **Scan before act.** Every cleanup flow populates a results list first; nothing is removed during
  the scan.
- **You opt out, not in.** Quick Clean pre-selects only categories that are safe to remove. Anything
  risky starts excluded.
- **Registry writes are backed up.** A `.reg` backup is written to `%LOCALAPPDATA%\ClearPulse\Backups`
  and verified before a change is applied, and it can be restored from inside the app.
- **System areas offer a restore point.** When the selection touches Windows system locations, a
  *Create a restore point first* option appears, checked by default.
- **Protected paths.** Known system-critical paths are guarded and cannot be selected for deletion.
- **Least privilege.** The app runs as a standard user and elevates only for the operation that
  needs it.

QA for the current release — screenshot evidence, fix list and verdict — is in
[artifacts/visual-qa/report.md](docs/visual-qa-report.md).

---

## Updating and uninstalling

Update by running the installer for a newer version: MSI major upgrades are handled automatically
and your settings and registry backups in `%LOCALAPPDATA%\ClearPulse` are preserved.

Uninstall from **Settings → Apps → ClearPulse**, or from PowerShell:

```powershell
Get-Package ClearPulse | Uninstall-Package
```

Portable builds: delete the folder. Settings in `%LOCALAPPDATA%\ClearPulse` persist until you remove
them yourself.

---

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) and, for packaging, the
[WiX Toolset v5](https://wixtoolset.org/) (`dotnet tool install --global wix`).

```powershell
dotnet restore ClearPulse.sln
dotnet build ClearPulse.sln -c Release
dotnet run --project src/ClearPulse.App/ClearPulse.App.csproj -c Release
```

To produce the same artefacts the releases ship — self-contained `win-x64` build, MSI, portable ZIP,
checksums and a manifest:

```powershell
.\scripts\release.ps1 -Version 1.0.0
```

Output lands in `artifacts/release/`. Details in
[docs/RELEASE_AND_SIGNING.md](docs/RELEASE_AND_SIGNING.md).

### Testing

```powershell
# Unit and integration tests (18)
dotnet test tests/ClearPulse.Tests/ClearPulse.Tests.csproj -c Release

# Desktop UI automation (7 scenarios, needs a published build)
pip install -r tests/e2e/requirements.txt
$env:APP_PATH = "artifacts\release\app\win-x64\ClearPulse.exe"
python -m pytest tests/e2e/tests -q
```

### Project structure

```
src/ClearPulse.Core            Domain models, service contracts, protected-path guards
src/ClearPulse.Infrastructure  Windows services: cleanup, registry, backups, disks, localization
src/ClearPulse.App             WPF shell, MVVM view models, themes, custom controls
tests/ClearPulse.Tests         xUnit suite
tests/e2e                      pywinauto UI automation suite
installer/wix                  WiX v5 MSI definition
scripts                        Release packaging, signing, QA capture tools
docs                           Release notes, signing guide, QA report
```

Built with C# and .NET 10 LTS, WPF, MVVM via `CommunityToolkit.Mvvm`, and dependency injection.

---

## Contributing

Bug reports and pull requests are welcome — see [CONTRIBUTING.md](CONTRIBUTING.md). Security issues
should go through [SECURITY.md](SECURITY.md) rather than the public issue tracker.

## License

MIT — see [LICENSE](LICENSE). Use it, fork it, ship it; just keep the copyright notice.
