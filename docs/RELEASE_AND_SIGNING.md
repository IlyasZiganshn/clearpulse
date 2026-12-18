# Releasing ClearPulse

Two audiences here: how a release is published to GitHub (section 1, the normal case), and how the
build is produced locally and eventually code-signed (sections 2–4).

---

## 1. Publishing a release

Releases are built by CI, not by hand. `.github/workflows/release.yml` runs on any tag matching
`v*.*.*`, and does the whole job: restore, build, unit tests, self-contained publish, MSI, portable
ZIP, checksums, manifest, and the GitHub Release with all assets attached.

### First-time setup: create the repository

`scripts/publish.ps1` does the one-time work — creates the repository on GitHub, applies the
description and topics, pushes `main`, and pushes the version tag that starts the first build:

```powershell
gh auth login          # once, if you have not already
.\scripts\publish.ps1  # creates github.com/IlyasZiganshn/clearpulse and releases 1.1.0
```

It refuses to run if the working tree is dirty, if you are not on `main`, or if the version in
`Directory.Build.props` and `CHANGELOG.md` does not match the one being tagged — those three checks
are what keep a published release from disagreeing with its own source.

### Every release after that

```powershell
git tag v1.1.0
git push origin v1.1.0
```

That is the entire procedure. A few minutes later the release exists at `/releases/tag/v1.1.0`, and
`/releases/latest/download/install.ps1` points at it automatically.

Before tagging:

1. Update [CHANGELOG.md](../CHANGELOG.md) — the workflow lifts the matching `## [1.1.0]` section
   straight into the release notes, so the changelog *is* the announcement.
2. Bump `VersionPrefix` in [Directory.Build.props](../Directory.Build.props), and update the version
   numbers in the README download table if they are spelled out there.
3. Optionally run the **E2E (UI automation)** workflow manually first — UI tests need an
   interactive desktop session, so they are not part of the tag pipeline.

You can also publish without a tag from the Actions tab (`Release` → *Run workflow*), supplying a
version and an optional pre-release flag.

### What gets attached

| Asset | Purpose |
| --- | --- |
| `ClearPulse-<version>-win-x64.msi` | Installer, per-machine |
| `ClearPulse-<version>-win-x64-portable.zip` | Portable build |
| `SHA256SUMS.txt` | Checksums for both, verified by `install.ps1` |
| `release-manifest.json` | Build metadata, hashes, signing state |
| `install.ps1` | Served from the release so the one-line install link always resolves |

### Related workflows

- `.github/workflows/ci.yml` — on every push and pull request: build with `-warnaserror`, unit
  tests, plus a packaging dry run that proves a release can still be built from that commit.
- `.github/workflows/e2e.yml` — manual only, runs the pywinauto suite against a fresh publish.

---

## 2. Building a release locally

Prerequisites: **.NET 10 SDK** and **WiX Toolset v5 CLI**
(`dotnet tool install --global wix --version 5.0.2`, then
`wix extension add -g WixToolset.UI.wixext/5.0.2` and `wix extension add -g WixToolset.Util.wixext/5.0.2`).

```powershell
.\scripts\release.ps1 -Version 1.1.0
```

If the tools are not on `PATH`:

```powershell
.\scripts\release.ps1 `
  -Version 1.1.0 `
  -DotNetExe "C:\path\to\dotnet.exe" `
  -WixExe "C:\path\to\wix.exe"
```

Outputs in `artifacts/release/`:

- `app/win-x64/` — self-contained x64 application (`ClearPulse.exe` plus the .NET 10 / WPF runtime;
  the target machine needs no .NET installed)
- `installer/ClearPulse-<version>-win-x64.msi` — WiX v5 MSI, per-machine, selectable shortcuts,
  standard uninstall entry, major-upgrade handling
- `installer/ClearPulse-<version>-win-x64-portable.zip` — the app directory as a ZIP
- `SHA256SUMS.txt` — lowercase SHA-256 for the MSI and the ZIP
- `release-manifest.json` — build metadata, hashes, and signing state

`-SkipTests` skips the build/test phase when you have already run it (this is what CI's packaging
dry run uses).

---

## 3. Code signing

Without a signing certificate, the build is **unsigned**, and the release notes say so. That is a deliberate, documented
limitation rather than an oversight: an unsigned MSI with a placeholder publisher invites
SmartScreen warnings, and the honest fix is a real certificate, not a longer disclaimer.

To sign, obtain one of:

- **Azure Trusted Signing** — cheapest and simplest for an individual; no hardware token.
- **OV code-signing certificate** — identity-validated, hardware token or HSM.
- **EV code-signing certificate** — immediate SmartScreen reputation, highest cost.

Then either sign locally:

```powershell
.\scripts\release.ps1 `
  -Version 1.1.0 `
  -PfxPath "C:\secure\clearpulse.pfx" `
  -PfxPassword "<password>" `
  -TimestampUrl "http://timestamp.digicert.com"
```

or, for CI, store the certificate as repository secrets and the workflow signs automatically:

| Secret | Value |
| --- | --- |
| `WINDOWS_CERT_PFX_BASE64` | base64 of the `.pfx` file |
| `WINDOWS_CERT_PASSWORD` | its password |

When those secrets are absent the workflow logs "No signing certificate configured; the release will
be unsigned" and continues, so the pipeline never depends on them existing.

`scripts/sign.ps1` signs `ClearPulse.exe`, the `ClearPulse.*.dll` assemblies, and the MSI, with
RFC 3161 timestamping so signatures stay valid after the certificate expires.

Verify afterwards:

```powershell
signtool.exe verify /pa /all artifacts\release\app\win-x64\ClearPulse.exe
signtool.exe verify /pa /all artifacts\release\installer\ClearPulse-1.1.0-win-x64.msi
Get-AuthenticodeSignature artifacts\release\app\win-x64\ClearPulse.exe
```

---

## 4. After switching to a signed build

- Update the SmartScreen note in the [README](../README.md#download) and the release-notes template
  in `.github/workflows/release.yml` — both currently tell users the build is unsigned.
- Keep publishing `SHA256SUMS.txt`. A signature covers integrity; the checksum still gives users a
  manual verification path when they want one.

## Installer checks

Open the MSI to review the license, desktop and Start menu choices, destination folder and final confirmation. The Finish page offers to launch ClearPulse. The wizard is in English. The application offers English and Russian.

Run the following from elevated PowerShell on a Windows test machine with no ClearPulse installation. It installs twice in unique folders under the repository's ignored artifacts directory, checks both combinations of shortcuts, and uninstalls each copy.

~~~powershell
.\tests\installer\Smoke.ps1 -Msi .\artifacts\release\installer\ClearPulse-1.1.0-win-x64.msi
~~~

For automated deployments use MSI properties. Both shortcuts default to enabled. Set either to 0 to omit it.

~~~powershell
msiexec.exe /i "ClearPulse-1.1.0-win-x64.msi" /qn INSTALLFOLDER="C:\Tools\ClearPulse" DESKTOP_SHORTCUT=0 STARTMENU_SHORTCUT=1
~~~

The PowerShell downloader opens the MSI wizard by default. Use the -Force switch to request silent installation.
