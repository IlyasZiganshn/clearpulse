"""ClearPulse visual QA capture harness.

Launches the real ClearPulse binary in an isolated user profile, walks every
navigation section, and saves one screenshot per section.

Usage:
    python tests/visual/visual_qa_capture.py --phase before --theme dark --lang en
    python tests/visual/visual_qa_capture.py --phase after --theme light --lang ru --size 1280x720
"""

from __future__ import annotations

import argparse
import ctypes
import json
import os
import shutil
import subprocess
import sys
import time

from pywinauto import Application

REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
DEFAULT_APP = os.path.join(REPO_ROOT, "artifacts", "release", "app", "win-x64", "ClearPulse.exe")
QA_ROOT = os.path.join(REPO_ROOT, "artifacts", "visual-qa")

SECTIONS = [
    ("quick-clean", "NavCleanupHub/TabCleanupQuick", "QuickCleanTitle"),
    ("dashboard", "NavDashboard", "DashboardTitle"),
    ("health-check", "NavCleanupHub/TabCleanupCheckup", "HealthTitle"),
    ("cleanup", "NavCleanupHub/TabCleanupCustom", "CleanupTitle"),
    ("registry", "NavRegistry", "RegistryTitle"),
    ("uninstaller", "NavStorageHub/TabStorageApps", "UninstallerTitle"),
    ("startup", "NavSpeedHub/TabSpeedStartup", "StartupTitle"),
    ("disk-analyzer", "NavStorageHub/TabStorageDisk", "DiskTitle"),
    ("duplicate-finder", "NavStorageHub/TabStorageDuplicates", "DuplicateTitle"),
    ("system-information", "NavSystemInfo", "SysInfoTitle"),
    ("maintenance", "NavSystemMaintenance", "MaintTitle"),
    ("performance", "NavSpeedHub/TabSpeedMemory", "PerfTitle"),
    ("privacy", "NavCleanupHub/TabCleanupPrivacy", "PrivacyTitle"),
    ("backup-restore", "NavBackupRestore", "BackupTitle"),
    ("settings", "NavSettings", "SettingsTitle"),
]

THEME_ENUM = {"light": 1, "dark": 2}
user32 = ctypes.windll.user32


def resize_window(handle: int, width: int, height: int) -> None:
    hwnd = user32.GetAncestor(handle, 2)  # GA_ROOT
    user32.SetWindowPos(hwnd, 0, 0, 0, width, height, 0x0004 | 0x0010)


def seed_settings(local_appdata: str, theme: str, lang: str) -> None:
    app_dir = os.path.join(local_appdata, "ClearPulse")
    os.makedirs(app_dir, exist_ok=True)
    payload = {
        "LanguageCode": "ru-RU" if lang == "ru" else "en-US",
        "ThemeMode": THEME_ENUM[theme],
        "AdvancedMode": True,
        "ExcludedPaths": [os.environ["SystemRoot"], os.environ["ProgramData"]],
    }
    with open(os.path.join(app_dir, "settings.json"), "w", encoding="utf-8") as fh:
        json.dump(payload, fh, indent=2)


def capture(win, path: str) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    import win32gui
    import win32ui
    from PIL import Image

    hwnd = getattr(win, "handle", win)
    left, top, right, bottom = win32gui.GetWindowRect(hwnd)
    w, h = max(1, right - left), max(1, bottom - top)
    hwnd_dc = win32gui.GetWindowDC(hwnd)
    mfc_dc = win32ui.CreateDCFromHandle(hwnd_dc)
    save_dc = mfc_dc.CreateCompatibleDC()
    bmp = win32ui.CreateBitmap()
    bmp.CreateCompatibleBitmap(mfc_dc, w, h)
    save_dc.SelectObject(bmp)
    user32.PrintWindow(hwnd, save_dc.GetSafeHdc(), 2)
    bmp_info = bmp.GetInfo()
    bmp_str = bmp.GetBitmapBits(True)
    img = Image.frombuffer("RGB", (bmp_info["bmWidth"], bmp_info["bmHeight"]), bmp_str, "raw", "BGRX", 0, 1)
    img.save(path)
    win32gui.DeleteObject(bmp.GetHandle())
    save_dc.DeleteDC()
    mfc_dc.DeleteDC()
    win32gui.ReleaseDC(hwnd, hwnd_dc)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--phase", default="before")
    ap.add_argument("--theme", default="dark", choices=["light", "dark"])
    ap.add_argument("--lang", default="en", choices=["en", "ru"])
    ap.add_argument("--size", default="1240x780")
    ap.add_argument("--app", default=DEFAULT_APP)
    ap.add_argument("--sections", default="")
    ap.add_argument("--tag", default="")
    args = ap.parse_args()

    width, height = (int(v) for v in args.size.lower().split("x"))
    wanted = {s.strip() for s in args.sections.split(",") if s.strip()}

    sandbox = os.path.join(QA_ROOT, "_sandbox")
    shutil.rmtree(sandbox, ignore_errors=True)
    local = os.path.join(sandbox, "Local")
    roaming = os.path.join(sandbox, "Roaming")
    temp = os.path.join(sandbox, "Temp")
    for folder in (local, roaming, temp):
        os.makedirs(folder, exist_ok=True)
    seed_settings(local, args.theme, args.lang)
    sample = os.path.join(temp, "clearpulse-sample.tmp")
    with open(sample, "wb") as fh:
        fh.truncate(24 * 1024 * 1024)
    old = time.time() - 72 * 3600
    os.utime(sample, (old, old))

    env = os.environ.copy()
    env["LOCALAPPDATA"] = local
    env["APPDATA"] = roaming
    env["TEMP"] = env["TMP"] = temp

    proc = subprocess.Popen([args.app], env=env)
    win = None
    try:
        app = Application(backend="uia").connect(process=proc.pid, timeout=40)
        win = app.window(title="ClearPulse")
        win.wait("visible", timeout=40)
        win.set_focus()
        time.sleep(2.0)

        resize_window(win.handle, width, height)
        time.sleep(1.2)

        shot_dir = os.path.join(QA_ROOT, args.phase)
        count = 0
        for slug, nav_id, title_id in SECTIONS:
            if wanted and slug not in wanted:
                continue
            for control_id in nav_id.split("/"):
                nav = win.child_window(auto_id=control_id)
                nav.wait("visible", timeout=20)
                nav.wrapper_object().select()
            win.child_window(auto_id=title_id).wait("visible", timeout=25)
            if slug == "disk-analyzer":
                win.child_window(auto_id="DiskDriveCombo").wrapper_object().select(1)
            time.sleep(0.9)
            suffix = f"_{args.tag}" if args.tag else ""
            path = os.path.join(
                shot_dir, slug, f"{slug}_{args.theme}_{args.lang}_{width}x{height}{suffix}.png"
            )
            capture(win, path)
            count += 1
            print(f"[captured] {path}", flush=True)

        print(f"TOTAL {count} screenshots", flush=True)
    finally:
        if win is not None:
            try:
                win.close()
            except Exception:
                pass
        try:
            proc.wait(timeout=6)
        except Exception:
            proc.kill()
    return 0


if __name__ == "__main__":
    sys.exit(main())
