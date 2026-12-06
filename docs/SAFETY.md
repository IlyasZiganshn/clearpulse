# Safety model

ClearPulse deletes files and edits the registry, so its safety rules are the most important thing
about it. This document describes what the app will and will not do, and how each guarantee is
enforced in code — so you can check the claims rather than trust the README.

## The four rules

1. **Scan before act.** No cleanup flow deletes anything during a scan. The scan produces a result
   set; removal is a separate, confirmed action.
2. **Preview and confirm.** Every destructive action shows what it will affect and how much space it
   will free, behind a confirmation dialog whose default is cancel.
3. **Back up before writing.** A registry change is applied only after a `.reg` backup has been
   written and verified on disk.
4. **Offer a restore point for system areas.** When the selection touches Windows system locations,
   Quick Clean offers to create a System Restore point first.

## What Quick Clean actually touches

The default cleanup categories are fixed and narrow — caches, logs, dumps and the recycle bin:

| Category id | Target |
| --- | --- |
| `win_temp` | `%TEMP%` and the Windows temp directory |
| `explorer_cache` | Explorer thumbnail and icon cache |
| `crash_dumps` | Crash dump files |
| `user_logs` | Application log files in the user profile |
| `recycle_bin` | The recycle bin |
| `edge_cache` / `chrome_cache` / `firefox_cache` | Browser caches (not cookies, not history — those are in Privacy Sweeper, separately confirmed) |

There is no "delete system files" category. System-adjacent maintenance — DISM component cleanup,
Windows Update cache — lives in the Maintenance module, runs through Windows' own tooling, and
offers a restore point before it starts.

## Protected paths

`ProtectedPathGuard` (`src/ClearPulse.Core/Safety/ProtectedPathGuard.cs`) is consulted before any
path is scheduled for removal. A path is refused if it is:

- a drive root (`C:\`, `D:\`, …);
- at or under a critical system prefix — `Windows`, `System32`, `SysWOW64`, `Program Files`,
  `Program Files (x86)`, `ProgramData\Microsoft`, and the rest of the list in
  `BuildCriticalSystemPrefixes()`;
- inside a personal folder root (Documents, Desktop, Pictures, Downloads and the other
  `BuildPersonalFolderPrefixes()` entries) when reached by a broad cleanup category rather than by
  an explicit file you selected;
- excluded by you in Settings.

The guard exposes four checks, and each destructive code path calls the relevant one:
`IsPathProtectedForCleanup`, `IsPathProtectedForDirectDelete`, `IsRegistryPathProtected`, and
`IsCriticalProcess`. The unit suite asserts them — see
`tests/ClearPulse.Tests` (protection, localization parity, `.reg` verification, disk analysis,
duplicate hashing).

## Registry rules

Protected registry hives and keys are never offered for "cleaning", regardless of what a scan finds:

`HKLM\SYSTEM`, `HKLM\SAM`, `HKLM\SECURITY`, `HKLM\BCD`, `HKLM\HARDWARE`,
`HKLM\SOFTWARE\Microsoft\Windows Defender`,
`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing`,
`HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon`,
`HKLM\SOFTWARE\Classes\CLSID`, and Explorer's `User Shell Folders`.

Everything else that the Registry Cleaner finds is classified by risk before you see it, and a
`.reg` backup is written to `%LOCALAPPDATA%\ClearPulse\Backups` and verified before anything is
applied. You can restore a backup from **Backup & Restore** inside the app, and the `.reg` files are
ordinary files you can also double-click.

## Protected processes

The Performance Optimizer will not terminate a critical process. The names are listed in
`CriticalProcessNames` — `System`, `csrss`, `lsass`, `winlogon`, `services`, `dwm`, `explorer`,
Defender's `MsMpEng`, and similar — and each row is marked as protected in the UI so the reason is
visible rather than silent.

## Privileges

ClearPulse runs as a standard user. It elevates only for the operation that needs administrator
rights: a per-machine MSI install, an HKLM registry write, System Restore point creation, and
DISM/Windows Update maintenance. Nothing else requires elevation.

## Your data stays local

No telemetry, no analytics, no crash reporting to a server, and no network calls carrying your data.
Settings and registry backups live in `%LOCALAPPDATA%\ClearPulse` and are preserved across upgrades
and uninstallation — removing the app does not silently delete your backups.

## Reporting a problem

If you find a way to make ClearPulse delete something it should have refused, that is a security
issue: report it through [SECURITY.md](../SECURITY.md) rather than a public issue.
