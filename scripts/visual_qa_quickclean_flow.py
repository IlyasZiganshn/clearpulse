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
    python scripts/visual_qa_quickclean_flow.py --theme dark --lang en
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

REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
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


def capture_hwnd(hwnd: int, path: str) -> bool:
    """Capture a window bitmap with PrintWindow (works for WPF surfaces)."""
    rect = wintypes.RECT()
    if not user32.GetWindowRect(hwnd, ctypes.byref(rect)):
        return False
    width = rect.right - rect.left
    height = rect.bottom - rect.top
    if width <= 0 or height <= 0:
        return False

    hwnd_dc = user32.GetWindowDC(hwnd)
    mem_dc = ctypes.windll.gdi32.CreateCompatibleDC(hwnd_dc)
    bitmap = ctypes.windll.gdi32.CreateCompatibleBitmap(hwnd_dc, width, height)
    ctypes.windll.gdi32.SelectObject(mem_dc, bitmap)

    # PW_RENDERFULLCONTENT (2) is required for DirectX-composed WPF windows.
    printed = user32.PrintWindow(hwnd, mem_dc, 2)

    from PIL import Image

    class BITMAPINFOHEADER(ctypes.Structure):
        _fields_ = [
            ("biSize", wintypes.DWORD),
            ("biWidth", wintypes.LONG),
            ("biHeight", wintypes.LONG),
            ("biPlanes", wintypes.WORD),
            ("biBitCount", wintypes.WORD),
            ("biCompression", wintypes.DWORD),
            ("biSizeImage", wintypes.DWORD),
            ("biXPelsPerMeter", wintypes.LONG),
            ("biYPelsPerMeter", wintypes.LONG),
            ("biClrUsed", wintypes.DWORD),
            ("biClrImportant", wintypes.DWORD),
        ]

    info = BITMAPINFOHEADER()
    info.biSize = ctypes.sizeof(BITMAPINFOHEADER)
    info.biWidth = width
    info.biHeight = -height  # top-down rows
    info.biPlanes = 1
    info.biBitCount = 32
    info.biCompression = 0

    buffer = ctypes.create_string_buffer(width * height * 4)
    ctypes.windll.gdi32.GetDIBits(mem_dc, bitmap, 0, height, buffer, ctypes.byref(info), 0)

    ctypes.windll.gdi32.DeleteObject(bitmap)
    ctypes.windll.gdi32.DeleteDC(mem_dc)
    user32.ReleaseDC(hwnd, hwnd_dc)

    image = Image.frombuffer("RGBA", (width, height), buffer, "raw", "BGRA", 0, 1).convert("RGB")
    os.makedirs(os.path.dirname(path), exist_ok=True)
    image.save(path)
    print(f"[captured] {path} (PrintWindow={printed})", flush=True)
    return bool(printed)


def seed_settings(local_appdata: str, theme: str, lang: str) -> None:
    app_dir = os.path.join(local_appdata, "ClearPulse")
    os.makedirs(app_dir, exist_ok=True)
    payload = {"LanguageCode": "ru-RU" if lang == "ru" else "en-US", "ThemeMode": THEME_ENUM[theme]}
    with open(os.path.join(app_dir, "settings.json"), "w", encoding="utf-8") as fh:
        json.dump(payload, fh, indent=2)


def seed_temp_files(temp_dir: str, count: int = 40, age_hours: int = 72) -> None:
    old = time.time() - age_hours * 3600
    for i in range(count):
        path = os.path.join(temp_dir, f"clearpulse_qa_{i:02d}.tmp")
        with open(path, "wb") as fh:
            fh.write(b"Q" * 8192)
        os.utime(path, (old, old))


def save(win, path: str) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    img = win.capture_as_image()
    if img.mode != "RGB":
        img = img.convert("RGB")
    img.save(path)
    print(f"[captured] {path}", flush=True)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--theme", default="dark", choices=["light", "dark"])
    ap.add_argument("--lang", default="en", choices=["en", "ru"])
    ap.add_argument("--size", default="1240x780")
    ap.add_argument("--app", default=DEFAULT_APP)
    ap.add_argument("--no-minimize", action="store_true", help="keep other windows untouched")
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
    env.pop("DOTNET_ROOT", None)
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

        win.child_window(auto_id="NavQuickClean").click_input()
        win.child_window(auto_id="QuickCleanTitle").wait("visible", timeout=30)
        time.sleep(0.8)
        save(win, os.path.join(shot_dir, f"01_idle_{tag}.png"))

        win.child_window(auto_id="BtnQuickCleanScan").invoke()
        time.sleep(0.4)
        save(win, os.path.join(shot_dir, f"02_scanning_{tag}.png"))

        run_btn = win.child_window(auto_id="BtnQuickCleanRun")
        run_btn.wait("visible", timeout=300)
        time.sleep(1.5)
        save(win, os.path.join(shot_dir, f"03_results_{tag}.png"))

        # Keep one area untouched: switch the first cleanup area off.
        boxes = [b for b in win.descendants(control_type="CheckBox")]
        if boxes:
            boxes[0].toggle()
            time.sleep(0.8)
            save(win, os.path.join(shot_dir, f"04_results_kept_{tag}.png"))

        # Open the confirmation dialog, capture it, then cancel.
        run_btn.invoke()
        found = wait_dialog_hwnd(proc.pid)
        if found is None:
            print("[FAIL] confirmation dialog did not appear", flush=True)
            exit_code = 1
        else:
            hwnd, title = found
            time.sleep(1.0)
            capture_hwnd(hwnd, os.path.join(shot_dir, f"05_confirm_{tag}.png"))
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
