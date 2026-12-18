# ClearPulse — Visual QA Report

## 1.1.0 - Windows 11 x64, December 18, 2026

The desktop suite covers 15 screens, EN/RU switching, theme selection, dashboard navigation, cleanup confirmation and cancellation, and cleanup of seeded browser cache files. Run it with the commands in the README. Windows restore point creation is a separate integration test and was excluded from this local run.

Visual review covered all 15 sections in Russian at the minimum window size and selected light and dark English views. Screenshots use a temporary profile, sample files, real system statistics, and the advanced tools toggle. The capture tools write to the ignored artifacts/visual-qa directory. Launch the published binary through the following scripts.

~~~powershell
python tests/visual/visual_qa_capture.py --phase review --theme light --lang ru --size 1000x660
python tests/visual/visual_qa_capture.py --phase review --theme dark --lang en --size 1550x975
python tests/visual/visual_qa_quickclean_flow.py --theme light --lang ru
~~~

## Historical checks

## 1.0.1 UI & Verification Addendum (2026-12-08)

Following the initial `1.0.0` release audit below, the UI, theme tokens, empty states, and control
templates received a dedicated visual polish pass verified against both `1240×780` and minimum
`1000×660` windows across Light/Dark themes and English/Russian catalogues.

| Check | Scope | Latest Result |
| --- | --- | --- |
| Release build | `dotnet build ClearPulse.sln -c Release -warnaserror` | Succeeded, 0 warnings, 0 errors |
| Unit / integration tests | `dotnet test tests/ClearPulse.Tests` | 21 passed, 0 failed, 0 skipped |
| UI automation E2E | `pytest -v` (`tests/e2e/tests/test_clearpulse_e2e.py`) | 11 passed, 0 failed |
| Objective frame metrics | `frame_metrics.py` across 6 curated PNGs in `docs/screenshots/` & QA renders | `automatedFlags: []` across all captures |
| Independent visual review | Separate reviewer inspection across Dark/Light, EN/RU, `1240×780` & `1000×660` | `PASS` (0 Critical, 0 Noticeable) |
| Locale key parity | `Strings.en-US.json` vs `Strings.ru-RU.json` | 358 keys each, 100% parity |

### Key 1.0.1 visual fixes

- Darkened Dark-theme `AccentPrimaryColor` (`#238636`) for button label contrast and added
  `AccentTextBrush` for inline text and vector icons; removed global `TextBlock` foreground override
  that darkened text on Light primary buttons.
- Replaced unstyled `CheckBox` and `DataGridCheckBoxColumn` templates (which rendered unchecked dark
  boxes as solid white squares) with custom 16×16 Fluent styles.
- Compacted sidebar navigation (`236px` width, `29px` item height) and Dashboard margins so all 15
  sections, telemetry cards, and Quick Actions fit cleanly at `1000×660`.
- Added domain-specific empty states and action-enable guards across Disk Analyzer, Registry
  Cleaner, Duplicate Finder, Health Check, and Backup & Restore, plus slim 9px themed scrollbars.
- Fixed custom numeric formatting typos (`:0.1` rendering `991%` / `01s`) in Disk Analyzer and synced
  top-bar language badges plus Quick Clean category localization on live language switches.

---

## Initial 1.0.0 Release Audit Baseline

Product: ClearPulse 1.0.0 (WPF, .NET 10, `win-x64`)
QA date: 2026-12-06
Evidence root: `artifacts/visual-qa/`

> The screenshot set referenced throughout (116 captures plus flow evidence) is produced by
> `tests/visual/visual_qa_capture.py` and `tests/visual/visual_qa_quickclean_flow.py` and is not committed to
> the repository — it is regenerated per release. A curated selection is included under
> [`docs/screenshots`](screenshots) and in the README. Paths beginning with `artifacts/visual-qa/`
> below refer to that local, reproducible evidence.

---

## A. Scope, environment, and method

The QA pass covered every user-facing module of the desktop application, driven through the real
published executable rather than through a debug host, so that what was inspected is what a user
installs and runs.

In scope: Dashboard, Quick Clean, Health Check, Custom Cleanup, Registry Cleaner, Uninstaller,
Startup Manager, Privacy Sweeper, Disk Analyzer, Duplicate Finder, Performance Optimizer,
Maintenance, System Information, Backup & Restore, Settings. For each module the pass covered
layout integrity at the default window size, theme rendering in both light and dark mode, string
coverage in both English and Russian, and the interactive path behind any action that could destroy
user data.

Out of scope by instruction: no cleanup was executed, no registry key was deleted, no program was
uninstalled, and no optimization was applied. Every destructive control was exercised up to the
confirmation dialog — the dialog was inspected, then dismissed or cancelled — so the safety
behaviour was verified without side effects on the machine.

Method. Screenshots were captured by `tests/visual/visual_qa_capture.py`, which launches
`artifacts/release/app/win-x64/ClearPulse.exe` inside an isolated environment: `LOCALAPPDATA`,
`APPDATA` and `TEMP` are redirected into `artifacts/visual-qa/_sandbox/`, and `settings.json` is
seeded per run with an explicit `LanguageCode` (`en-US` / `ru-RU`) and `AppThemeMode`
(`1` = Light, `2` = Dark). This makes every capture deterministic — the theme and language of a
shot are the ones the run asked for, not whatever the previous run happened to leave behind. The
sandbox also holds a seeded set of disposable files and directories, so scan results are
reproducible and no real user data is enumerated during QA.

The guided Quick Clean flow was captured separately by
`tests/visual/visual_qa_quickclean_flow.py`, which walks the flow state by state and screenshots each
state before continuing, so the evidence records the transitions rather than only the endpoints.

Naming convention: `<module>_<theme>_<language>_<width>x<height>.png`. Before/after captures live in
`artifacts/visual-qa/before/<module>/` and `artifacts/visual-qa/after/<module>/`; flow evidence lives
in `artifacts/visual-qa/flow/`.

Evidence inventory: 56 "before" screenshots (14 modules × light/dark × English/Russian), 60 "after"
screenshots (15 modules × 4 combinations, Quick Clean being new), and 20 flow screenshots
(5 states × 4 combinations).

---

## B. Build, test, and packaging verification

Everything below was run after the last code change, against the same tree that produced the
published binary.

| Check | Command | Result |
| --- | --- | --- |
| Release build | `dotnet build ClearPulse.sln -c Release` | Succeeded, 0 warnings, 0 errors |
| Unit / integration tests | `dotnet test tests/ClearPulse.Tests` | 18 passed, 0 failed, 0 skipped |
| UI automation E2E | `pytest tests/e2e/tests/test_clearpulse_e2e.py --timeout=180` | 7 passed, 0 failed (6 m 29 s) |
| Publish (self-contained) | `scripts/release.ps1` | 264 app files, 165,269,205 bytes |
| Installer | WiX v5 MSI | `ClearPulse-1.0.0-win-x64.msi`, 52.1 MB |
| Locale key parity | catalog diff | 354 keys in `en-US`, 354 in `ru-RU`, no key present in one and missing in the other |

The E2E suite is UIA-driven against the published executable and asserts behaviour, not pixels:
that all 14 sections navigate and render, that language and theme switching take effect, that
Health Check produces an isolated temp scan and opens its detail drawer, that Custom Cleanup
analyzes and raises its confirm modal, that Registry audit and Backups tabs work, and that the
Uninstaller and System Information sections behave. Its passing tells us the interactive surface is
intact after the visual changes; the screenshots tell us what it looks like.

Hashes and provenance for the artefacts are recorded in
`artifacts/release/release-manifest.json` (`exeSha256`
`B191BD133DE9D2048B3CE3F2EBE559D0A4E0988B2BD8C42405D61E3A7429AAF4`,
`installerSha256`
`237205AA0200350C07838FF0546DE5839BEDE7CDDFE47BAA8C00979AEEA40D2C`).

One packaging caveat, carried into the verdict: the manifest reports `"signed": false` and the
publisher string is still `[Publisher Placeholder]`. The build is honestly self-describing about
this, but an unsigned MSI with a placeholder publisher will trigger SmartScreen warnings for
end users. This is a release-engineering gap, not a UI defect, and it is listed under F.

---

## C. Visual findings — before versus after

The "before" pass established a baseline across all 14 existing modules in both themes and both
languages. Four defects were confirmed and fixed; the rest of the baseline was clean. Every "after"
shot referenced below is a fresh capture from the rebuilt binary.

### C.1 Window caption buttons rendered as empty boxes (Major, fixed)

In the "before" captures the three custom title-bar buttons — minimize, maximize, close — drew as
blank rectangles with no glyph, in light and dark alike. The buttons worked (the window responded),
but with no glyph they read as broken placeholders, and the close button in particular gave no
affordance at all. Confirmed in `before/backup-restore/backup-restore_dark_en_1240x780.png`, where
three empty boxes sit in the top-right.

Fixed in the title bar template: each button now draws a vector glyph (horizontal rule for
minimize, outline square for maximize, cross for close), with the hover fill and the close button's
red hover state intact. Verified in the "after" captures of every module — for example
`after/backup-restore/backup-restore_dark_en_1240x780.png` and
`after/dashboard/dashboard_light_en_1240x780.png`, where the three glyphs are legible at normal
size and the close button highlights on hover.

### C.2 Page headers collided with action buttons (Major, fixed)

Modules whose header carries a title, a subtitle and a group of action buttons laid all three out in
one horizontal row. Once the Russian subtitle grew past a certain length, the title and subtitle
were pushed under the buttons and truncated. The "before" Backup & Restore shot shows the title
clipped to "Backup & Resto…" and the subtitle clipped to "Inspect verified registry back…", with
the button group overlapping the text region.

Fixed by restructuring the header of Backup & Restore and Disk Analyzer into a two-row grid: a
right-aligned `WrapPanel` holding the actions sits above a `StackPanel` holding the title block.
Buttons wrap rather than compress the text, and the title block gets the full content width in both
languages. Verified in `after/backup-restore/*` and `after/disk-analyzer/*` across all four
theme/language combinations: titles and subtitles render in full, actions sit above them, and the
Russian strings no longer collide.

### C.3 Backup & Restore table columns starved the Summary column (Minor, fixed)

With six columns, five of them fixed-width, the single star-width column received whatever was left
after the fixed columns — and that remainder was small enough that the column header clipped to
"Summa…". The grid was not horizontally scrollable, so the truncation was permanent rather than a
transient layout state.

Fixed by rebalancing the fixed widths (Created 150, Size 90, Verified 130, Restored 150, Actions
170) and giving the star column `MinWidth="150"`, so the header text always has room and the
column cannot be squeezed to nothing.

### C.4 Russian grid headers clipped in the same table (Minor, fixed)

The same column work surfaced a second, language-specific case: in Russian the headers
"Проверено" and "Восстановлено" did not fit the 95 and 120 pixel columns and were cut mid-word to
"Провере" and "Восстановле". This is the classic bilingual-layout failure — the layout was
validated against the shorter English strings and broke on the longer Russian ones. The widths
above were chosen against the Russian headers, and
`after/backup-restore/backup-restore_light_ru_1240x780.png` now shows
"Создано (UTC) | Сводка | Размер | Проверено | Восстановлено | Действия" complete, with no
horizontal scrollbar.

### C.5 Modules confirmed clean

No layout, theme, contrast, or localization defects were found in Dashboard, Health Check, Custom
Cleanup, Registry Cleaner, Uninstaller, Startup Manager, Privacy Sweeper, Duplicate Finder,
Performance Optimizer, Maintenance, System Information, or Settings. In particular: no clipped or
overlapping text in either language, no unlocalized raw keys leaking into the UI, no light-mode
contrast failures in secondary text, no misaligned card grids at the default window size, and no
controls rendered with the wrong theme after a live theme switch.

---

## D. Interactive and destructive-action verification

Each potentially destructive action was driven to its confirmation dialog, inspected, and then
abandoned. Nothing was deleted.

Health Check. A scan over the isolated sandbox produced findings, and the detail drawer opened with
per-item explanation and the recommended action shown before any button. Cancellation closes the
drawer and leaves the finding list unchanged.

Custom Cleanup. Analysis populates the result tabs; the confirm modal states what will be removed
and how much space that frees before the destructive button becomes available. Cancelling returns to
the result list with the selection preserved.

Quick Clean. The full flow is verified end to end — see section E — including the confirmation
dialog and the restore-point prompt.

Registry Cleaner. The conservative scan classifies findings by risk; the audit and backups tabs
render; high-risk items are visually distinguished from low-risk ones so a bulk action cannot be
mistaken for a safe one.

Uninstaller. The list loads with publisher and size columns; the uninstall path raises its
confirmation and (for entries without an uninstaller) the manual-removal warning before any action.

Startup Manager. Enable/disable is presented as a state toggle on each entry, with protected system
entries marked, so the destructive direction is never ambiguous.

Win32 caption buttons. Minimize, maximize/restore and close were exercised through the window
chrome; all three respond and now display their glyphs.

Every confirmation dialog observed follows the same shape: a title that names the operation, a body
that quantifies the effect, a destructive primary button visually distinguished from the cancel
button, and cancel as the default. No dialog was found that could be dismissed into an irreversible
action, and no action was found that proceeds without confirmation.

---

## E. Guided Quick Clean flow, icons, animations, and quick actions

The previous design exposed capability but not a path. A user arriving cold was asked to understand
a module grid before they could do the one thing they came for. The UX work addresses that with a
single primary path and a set of secondary affordances.

One-pass flow. Quick Clean now runs as four explicit states — idle, scanning, results, completed —
and the transition between them is the whole interaction:

- *Idle* presents one primary action and one sentence describing what will happen, plus a hint about
  what is and is not touched.
- *Scanning* replaces the card with an animated indeterminate indicator and the name of the category
  currently being measured, so the wait has visible progress instead of a frozen window.
- *Results* lists categories as rows with an icon, a title, a one-line description, a size, and an
  inclusion toggle. The default is a curated selection that excludes anything risky; the user's job
  is to *exclude* what they want to keep, not to opt into each item, which is the inversion the
  request asked for. A single headline states the reclaimable total, and the primary button states
  the same number — the two are computed from the same selection, so they can never disagree.
- *Completed* reports what was removed and how much space came back, and offers the way back.

Restore point before system areas. When the current selection includes anything that touches
Windows system locations, a banner appears with a "Create a restore point first" checkbox, checked
by default, and a line of text explaining that this is strongly recommended and requires
administrator rights. The default is the safe choice and skipping it requires an explicit opt-out.
The prompt only appears when system areas are actually selected, so an ordinary cache clean stays a
single click instead of an elevation ceremony.

Icons. Categories carry vector glyphs rather than live without them, and the caption glyphs were
restored as described in C.1.

Animations. Controls respond on hover and press with fades and a subtle scale, and the scan state
has a continuously rotating indicator. These are short and functional — the intent is to confirm
that an action registered and that work is in progress, not to decorate.

Quick actions. The Dashboard exposes destination buttons for the flows a user is most likely to
want next, so the module grid is no longer the only way in.

Evidence: `artifacts/visual-qa/flow/01_idle_*`, `02_scanning_*`, `03_results_*`,
`04_results_kept_*`, `05_confirm_*` — each state captured in light/dark × English/Russian. The
"kept" state records a user excluding an item and the headline and button totals updating together.

---

## F. Not tested, and known limitations

Stated plainly so the verdict is not read as broader than the evidence:

- Window sizes other than 1240×780 were not captured. That is the configured default and the size
  at which the whole suite was inspected; 1000×660 (the declared `MinWidth`/`MinHeight`) and larger
  sizes are Not Tested.
- DPI scale factors other than the QA machine's were not varied. 125% and 150% scaling — a common
  configuration on high-density laptop panels — are Not Tested, and the column-width defect in C.3
  is a reminder that fixed pixel widths are exactly where scaling problems appear.
- Windows high-contrast themes and system accent-color variations are Not Tested; only the
  application's own light and dark themes were exercised.
- Languages other than English and Russian are Not Tested. The catalogs are at 354/354 parity for
  those two only.
- The MSI is unsigned and carries a placeholder publisher, so installation through SmartScreen is
  Not Tested in a clean environment; the application was QA'd from the published files rather than
  from an installed package.
- Empty-state messaging is absent from some data grids: an empty registry-backup list or an empty
  uninstaller list renders as a bare table with headers and no rows. This is cosmetic but it leaves
  a first-run user unsure whether the app is loading or genuinely empty.
- In a long navigation list at the minimum window height, the first item scrolls under the viewport
  edge when the last item is selected. It is ordinary scroll behaviour and the selected item is
  always visible, but the partially-cropped neighbour reads as a clipping bug at a glance.

---

## G. Verdict

Every module renders correctly in both themes and both languages at the default window size. The
four defects found in the baseline pass — empty caption glyphs, header collision with action
buttons, a starved table column, and Russian header clipping — were fixed and re-verified against
fresh captures from the rebuilt binary. The interactive surface is intact under UIA automation: 18
unit tests and 7 E2E tests pass, and every destructive path terminates in a confirmation dialog
that quantifies the effect and defaults to cancel. The guided Quick Clean flow implements the
requested shape — scan, keep what you want, clean — with a restore point offered by default before
any Windows system area is touched.

The outstanding items are environment coverage and packaging, not interface correctness: other
window sizes, other DPI scales, high contrast, further languages, and a signed installer remain
untested, and a handful of cosmetic gaps are listed under F.

**PASSED WITH MINOR ISSUES**
