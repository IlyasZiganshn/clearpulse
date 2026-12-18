import json
import os
import subprocess
import time
import pytest
from pywinauto import Application
from config import APP_PATH, APP_TITLE, DOTNET_ROOT, LAUNCH_TIMEOUT, ARTIFACT_DIR


@pytest.fixture(scope="function")
def app(request, tmp_path):
    """Tier 1 filesystem-isolated ClearPulse process + UIA window handle."""
    if not os.path.exists(APP_PATH):
        pytest.exit(f"ClearPulse.exe not found at {APP_PATH}", returncode=1)

    sandbox_env = os.environ.copy()
    if DOTNET_ROOT:
        sandbox_env["DOTNET_ROOT"] = DOTNET_ROOT
    else:
        sandbox_env.pop("DOTNET_ROOT", None)
    sandbox_env["APPDATA"] = str(tmp_path / "AppData" / "Roaming")
    sandbox_env["LOCALAPPDATA"] = str(tmp_path / "AppData" / "Local")
    sandbox_env["TEMP"] = sandbox_env["TMP"] = str(tmp_path / "Temp")
    for folder in (sandbox_env["APPDATA"], sandbox_env["LOCALAPPDATA"], sandbox_env["TEMP"]):
        os.makedirs(folder, exist_ok=True)

    # Seed isolated temp files aged > 48h so Cleanup / Health Check finds real verifiable test files
    old_temp_file = tmp_path / "Temp" / "clearpulse_e2e_old.tmp"
    old_temp_file.write_bytes(b"X" * 4096)
    old_ts = time.time() - (48 * 3600)
    os.utime(old_temp_file, (old_ts, old_ts))

    # A test must never include the host's Windows Temp or system report directories.
    app_dir = tmp_path / "AppData" / "Local" / "ClearPulse"
    app_dir.mkdir(parents=True, exist_ok=True)
    (app_dir / "settings.json").write_text(json.dumps({
        "ExcludedPaths": [os.environ["SystemRoot"], os.environ["ProgramData"]]
    }), encoding="utf-8")

    proc = subprocess.Popen([APP_PATH], env=sandbox_env)
    pw_app = Application(backend="uia").connect(process=proc.pid, timeout=LAUNCH_TIMEOUT)
    win = pw_app.window(title=APP_TITLE)
    win.wait("visible", timeout=LAUNCH_TIMEOUT)
    win.set_focus()

    yield win, tmp_path

    if getattr(getattr(request.node, "rep_call", None), "failed", False):
        os.makedirs(ARTIFACT_DIR, exist_ok=True)
        try:
            win.capture_as_image().save(
                os.path.join(ARTIFACT_DIR, f"FAIL_{request.node.name}.png")
            )
        except Exception:
            pass

    try:
        win.close()
        proc.wait(timeout=5)
    except Exception:
        proc.kill()


@pytest.hookimpl(tryfirst=True, hookwrapper=True)
def pytest_runtest_makereport(item, call):
    outcome = yield
    setattr(item, f"rep_{outcome.get_result().when}", outcome.get_result())
