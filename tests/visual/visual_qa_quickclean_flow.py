"""Quick Clean interaction capture.

Launches the published ClearPulse binary in an isolated profile, drives the
Quick Clean flow with UI Automation, and saves a screenshot of every state:
idle, scanning, results, one area kept, and the confirmation dialog.

Safety: the confirmation dialog is opened and then CANCELLED. Nothing is
deleted and no restore point is created. The script asserts that the seeded
temporary files are all still present afterwards.

Dialogs are located and captured through plain Win32 because UIA queries time
out while the app's UI thread sits in the modal loop.

Usage:
    python tests/visual/visual_qa_quickclean_flow.py --theme dark --lang en
"""

from __future__ import annotations

import argparse
import ctypes
import glob
import json
import os
import shutil
import subprocess
import sys
import time
from ctypes import wintypes

from pywinauto import Application
from visual_qa_capture import capture

REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
DEFAULT_APP = os.path.join(REPO_ROOT, "artifacts", "release", "app", "win-x64", "ClearPulse.exe")
QA_ROOT = os.path.join(REPO_ROOT, "artifacts", "visual-qa")
THEME_ENUM = {"light": 1, "dark": 2}
MAIN_TITLE = "ClearPulse"

user32 = ctypes.windll.user32
EnumProc = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)


def pid_windows(pid: int) -> list[tuple[int, str, bool]]:
    """Every top-level HWND owned by ``pid`` as (hwnd, title, visible)."""
    found: list[tuple[int, str, bool]] = []

    def _cb(hwnd, _lparam):
        owner = wintypes.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(owner))
        if owner.value == pid:
            length = user32.GetWindowTextLengthW(hwnd)
            buf = ctypes.create_unicode_buffer(length + 1)
            user32.GetWindowTextW(hwnd, buf, length + 1)
            found.append((hwnd, buf.value, bool(user32.IsWindowVisible(hwnd))))
        return True

    user32.EnumWindows(EnumProc(_cb), 0)
    return found


def wait_dialog_hwnd(pid: int, timeout: float = 30.0) -> tuple[int, str] | None:
    """Wait for a visible top-level window that is not the main shell window."""
    deadline = time.time() + timeout
    while time.time() < deadline:
        for hwnd, title, visible in pid_windows(pid):
            if visible and title and title != MAIN_TITLE:
                return hwnd, title
        time.sleep(0.3)
    return None


def seed_settings(local_appdata: str, theme: str, lang: str) -> None:
    app_dir = os.path.join(local_appdata, "ClearPulse")
    os.makedirs(app_dir, exist_ok=True)
    payload = {"ExcludedPaths": [os.environ["SystemRoot"], os.environ["ProgramData"]], "LanguageCode": "ru-RU" if lang == "ru" else "en-US", "ThemeMode": THEME_ENUM[theme]}
    with open(os.path.join(app_dir, "settings.json"), "w", encoding="utf-8") as fh:
        json.dump(payload, fh, indent=2)


def seed_temp_files(temp_dir: str, count: int = 40, age_hours: int = 72) -> None:
    old = time.time() - age_hours * 3600
    for i in range(count):
        path = os.path.join(temp_dir, f"clearpulse_qa_{i:02d}.tmp")
        with open(path, "wb") as fh:
            fh.write(b"Q" * 8192)
        os.utime(path, (old, old))


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--theme", default="dark", choices=["light", "dark"])
    ap.add_argument("--lang", default="en", choices=["en", "ru"])
    ap.add_argument("--size", default="1240x780")
    ap.add_argument("--app", default=DEFAULT_APP)
    args = ap.parse_args()

    width, height = (int(v) for v in args.size.lower().split("x"))
    sandbox = os.path.join(QA_ROOT, "_sandbox")
    shutil.rmtree(sandbox, ignore_errors=True)
    local = os.path.join(sandbox, "Local")
    roaming = os.path.join(sandbox, "Roaming")
    temp = os.path.join(sandbox, "Temp")
    for folder in (local, roaming, temp):
        os.makedirs(folder, exist_ok=True)
    seed_settings(local, args.theme, args.lang)
    seed_temp_files(temp)
    seeded = len(glob.glob(os.path.join(temp, "clearpulse_qa_*.tmp")))

    env = os.environ.copy()
    env["LOCALAPPDATA"] = local
    env["APPDATA"] = roaming
    env["TEMP"] = env["TMP"] = temp

    shot_dir = os.path.join(QA_ROOT, "flow")
    tag = f"{args.theme}_{args.lang}"

    proc = subprocess.Popen([args.app], env=env)
    win = None
    exit_code = 0
    try:
        pw_app = Application(backend="uia").connect(process=proc.pid, timeout=60)
        win = pw_app.window(title=MAIN_TITLE)
        win.wait("visible", timeout=60)
        win.set_focus()
        time.sleep(2.0)

        # Park the shell window at a known spot so captures and clicks are stable.
        handle = user32.GetAncestor(win.handle, 2)
        user32.SetWindowPos(handle, -1, 0, 0, width, height, 0x0004 | 0x0010)
        time.sleep(1.0)

        win.child_window(auto_id="NavCleanupHub").wrapper_object().select()
        win.child_window(auto_id="QuickCleanTitle").wait("visible", timeout=30)
        time.sleep(0.8)
        capture(win, os.path.join(shot_dir, f"01_idle_{tag}.png"))

        win.child_window(auto_id="BtnQuickCleanScan").invoke()
        time.sleep(0.4)
        capture(win, os.path.join(shot_dir, f"02_scanning_{tag}.png"))

        run_btn = win.child_window(auto_id="BtnQuickCleanRun")
        run_btn.wait("visible", timeout=300)
        time.sleep(1.5)
        capture(win, os.path.join(shot_dir, f"03_results_{tag}.png"))

        # Keep one area untouched: switch the first cleanup area off.
        boxes = [b for b in win.descendants(control_type="CheckBox") if b.element_info.automation_id != "ChkAdvancedMode"]
        if boxes:
            boxes[0].toggle()
            time.sleep(0.8)
            capture(win, os.path.join(shot_dir, f"04_results_kept_{tag}.png"))

            boxes[0].toggle()

        # Open the confirmation dialog, capture it, then cancel.
        run_btn.invoke()
        found = wait_dialog_hwnd(proc.pid)
        if found is None:
            print("[FAIL] confirmation dialog did not appear", flush=True)
            exit_code = 1
        else:
            hwnd, title = found
            time.sleep(1.0)
            capture(hwnd, os.path.join(shot_dir, f"05_confirm_{tag}.png"))
            user32.PostMessageW(hwnd, 0x0010, 0, 0)  # WM_CLOSE == cancel
            time.sleep(1.2)
            if any(h == hwnd for h, _, _ in pid_windows(proc.pid)):
                print("[FAIL] confirmation dialog stayed open", flush=True)
                exit_code = 1
            else:
                print(f"[ok] dialog '{title}' cancelled with WM_CLOSE", flush=True)
    finally:
        if win is not None:
            try:
                win.close()
            except Exception:
                pass
        try:
            proc.wait(timeout=8)
        except Exception:
            proc.kill()

    remaining = len(glob.glob(os.path.join(temp, "clearpulse_qa_*.tmp")))
    print(f"[safety] seeded={seeded} remaining={remaining}", flush=True)
    if remaining != seeded:
        print("[FAIL] seeded temp files changed - cleanup ran unexpectedly", flush=True)
        exit_code = 1
    return exit_code


if __name__ == "__main__":
    sys.exit(main())
