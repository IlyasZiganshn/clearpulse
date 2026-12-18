# Changelog

All notable changes to ClearPulse are documented here. This project follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html) and
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [1.1.1] - 2026-12-18

- Batched Recycle Bin operations in Quick Clean, Custom Cleanup and Health Check.
- Added progress, processing speed and cancellation to Quick Clean. Interrupted cleanups now record completed work.
- Clarified when moving files to the Recycle Bin releases disk space.

## [1.1.0] - 2026-12-18

- Grouped cleanup, storage and startup tools into tabs, with an advanced mode for system tools.
- Reworked the dashboard with disk usage, resource meters and local activity timestamps. Updated both themes.
- Added a destination picker, independent desktop and Start menu shortcuts, and an optional launch step to the MSI.
- Prevented duplicate cache counts, rejected invalid deletion modes and skipped files changed after scanning.
- Separated permanent Recycle Bin emptying from normal cleanup and kept it out of Select All.
- Added atomic settings writes and a previous-version backup. Kept the language and theme selectors in sync.
- Isolated test profiles and added regression coverage for cleanup, settings and installation.

## [1.0.1] - 2026-12-08

UI/UX polish and accessibility improvements across Light and Dark themes.

### Changed

- Refined Light and Dark theme surface/accent tokens (`#238636` primary button fill in dark mode with `#FFFFFF` text for WCAG >= 4.5:1 contrast, plus dedicated `AccentTextBrush` for inline text and icons).
- Redesigned disabled states for primary/secondary buttons, added custom 16×16 Fluent `CheckBox` templates for clean dark-mode rendering, slim 9px themed scrollbars, tabular numerals, hover/selection `DataGridRow` styling, and `AppFocusVisual` keyboard focus rings.
- Compacted sidebar navigation (`236px` width, `29px` row height) and Dashboard card grid so all 15 navigation sections, hero actions, telemetry cards, and quick actions fit cleanly at `1000×660`.
- Upgraded empty states, button/action enabling guards, and layout polish across Quick Clean, Health Check, Disk Analyzer, Registry Cleaner, Duplicate Finder, Performance Optimizer, and Backup & Restore, with complete EN/RU parity (4 new localization keys).

### Fixed

- Fixed top-bar language badge (`EN` / `RU`) synchronization when switching languages at runtime.
- Fixed Light-theme primary button label contrast caused by an un-scoped global `TextBlock` foreground override.
- Fixed mixed decimal formatting on the Dashboard CPU & Memory summary card by formatting percentages with invariant decimal points alongside memory units.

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

[1.0.1]: https://github.com/IlyasZiganshn/clearpulse/releases/tag/v1.0.1
[1.0.0]: https://github.com/IlyasZiganshn/clearpulse/releases/tag/v1.0.0
