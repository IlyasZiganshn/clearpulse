# Changelog

All notable changes to ClearPulse are documented here. This project follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html) and
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [1.0.0] - 2026-12-06

First public release.

### Added

- **Quick Clean** — a guided one-pass flow: scan, review the findings, exclude what you want to
  keep, clean. The headline total and the primary button always report the same number, because
  both are computed from the current selection.
- **System restore point offer** — when the selection touches Windows system locations, Quick Clean
  offers to create a restore point first. Checked by default; skipping requires an explicit opt-out.
- 14 module screens: Health Check, Custom Cleanup, Registry Cleaner, Uninstaller, Startup Manager,
  Privacy Sweeper, Disk Analyzer, Duplicate Finder, Performance Optimizer, Maintenance, System
  Information, Backup & Restore, Settings, Dashboard.
- Quick actions on the dashboard, so the common flows are one click from launch.
- Vector category icons, hover and press feedback on controls, and an animated scan indicator.
- English and Russian localisation with full key parity (354 strings per catalogue).
- Light and dark themes, switchable at runtime.

### Fixed

- Window caption buttons (minimize, maximize, close) rendered as empty boxes with no glyph.
- Module headers collided with their action buttons, clipping titles and subtitles — most visibly
  in Russian.
- Backup & Restore table starved its Summary column to a truncated header, and the Russian
  "Проверено" / "Восстановлено" headers were cut mid-word.

### Security

- Registry modifications require a written and verified `.reg` backup before they are applied.
- Protected system paths cannot be selected for deletion.

### Packaging

- Self-contained `win-x64` build: no .NET runtime required on the target machine.
- WiX v5 MSI installer (per-machine, Start Menu shortcut, standard uninstall entry) plus a portable
  ZIP with no registry footprint.
- `SHA256SUMS.txt` published with every release; `install.ps1` verifies it before installing.

[1.0.0]: https://github.com/IlyasZiganshn/clearpulse/releases/tag/v1.0.0
