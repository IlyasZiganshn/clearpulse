import os

REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
DEFAULT_APP_PATH = os.path.join(
    REPO_ROOT,
    "src", "ClearPulse.App", "bin", "Release", "net10.0-windows10.0.19041.0", "ClearPulse.exe",
)

APP_PATH = os.environ.get("APP_PATH", DEFAULT_APP_PATH)
APP_TITLE = os.environ.get("APP_TITLE", "ClearPulse")
DOTNET_ROOT = os.environ.get("DOTNET_ROOT", "")
LAUNCH_TIMEOUT = int(os.environ.get("LAUNCH_TIMEOUT", "20"))
ACTION_TIMEOUT = int(os.environ.get("ACTION_TIMEOUT", "15"))
ARTIFACT_DIR = os.path.join(os.path.dirname(__file__), "artifacts")
