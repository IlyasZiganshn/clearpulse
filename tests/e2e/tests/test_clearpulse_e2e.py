import pytest
from pages.clearpulse_page import ClearPulsePage


@pytest.mark.smoke
def test_all_14_sections_navigate_and_render(app):
    win, _ = app
    page = ClearPulsePage(win)

    # Verify Dashboard loads real Windows version label and empty history notice
    page.wait_until(lambda: "Windows" in page.get_text(page.by_id("DashboardWindowsLabel")), timeout=15)
    page.wait_visible(page.by_id("DashboardNoActivityText"), timeout=10)

    for nav_id, title_id in page.NAV_SCREENS:
        title = page.navigate_to(nav_id, title_id)
        assert title.strip() != "", f"Empty title on screen {nav_id}"

    page.screenshot("smoke_settings_en")


@pytest.mark.e2e
def test_bilingual_en_ru_and_theme_switching(app):
    win, _ = app
    page = ClearPulsePage(win)

    assert page.get_lang_badge() == "EN"
    assert page.navigate_to("NavDashboard", "DashboardTitle") == "System Overview"

    # Toggle to Russian and verify live localized titles across screens
    page.toggle_language()
    page.wait_until(lambda: page.get_lang_badge() == "RU", timeout=5)
    assert page.get_text(page.by_id("DashboardTitle")) == "Обзор системы"
    assert page.navigate_to("NavCustomCleanup", "CleanupTitle") == "Выборочная очистка"

    # Toggle Dark/Light theme and capture visual artifact
    page.toggle_theme()
    page.screenshot("cleanup_ru_dark")

    # Toggle back to English
    page.toggle_language()
    page.wait_until(lambda: page.get_lang_badge() == "EN", timeout=5)
    assert page.get_text(page.by_id("CleanupTitle")) == "Custom Cleanup"


@pytest.mark.e2e
def test_health_check_isolated_temp_scan_and_detail_drawer(app):
    win, _ = app
    page = ClearPulsePage(win)

    page.navigate_to("NavHealthCheck", "HealthTitle")
    page.click(page.by_id("BtnHealthStartScan"))

    # Wait until Review stage summary appears
    page.wait_visible(page.by_id("HealthSummaryText"), timeout=25)
    summary = page.get_text(page.by_id("HealthSummaryText"))
    assert "findings" in summary.lower()

    # Regression check: clicking Inspect Details must actually reveal the detail drawer
    inspect_btn = win.child_window(title="Inspect Details", control_type="Button", found_index=0)
    inspect_btn.wrapper_object().invoke()
    page.wait_visible(page.by_id("HealthDetailList"), timeout=5)
    page.screenshot("health_check_review")


@pytest.mark.e2e
def test_custom_cleanup_tabs_analyze_and_confirm_modal(app):
    win, tmp_path = app
    page = ClearPulsePage(win)

    page.navigate_to("NavCustomCleanup", "CleanupTitle")

    # Regression check: switching between Windows and Applications tabs updates visible category list
    app_tab = win.child_window(title="Applications", control_type="RadioButton")
    app_tab.wrapper_object().select()
    page.wait_until(lambda: win.child_window(title="Microsoft Edge Cache").exists(), timeout=5)

    win_tab = win.child_window(title="Windows", control_type="RadioButton")
    win_tab.wrapper_object().select()
    page.wait_until(lambda: win.child_window(title="Windows & User Temp Files").exists(), timeout=5)

    page.click(page.by_id("BtnCleanupAnalyze"))
    page.wait_enabled(page.by_id("BtnCleanupRun"), timeout=20)
    status = page.get_text(page.by_id("CleanupStatusText"))
    assert "Selected" in status

    # Click Run Cleanup and verify explicit ConfirmationDialog opens with Cancel safety
    page.click(page.by_id("BtnCleanupRun"))
    confirm_dlg = page.wait_window("Confirm Cleanup Execution", timeout=10)
    assert confirm_dlg.child_window(auto_id="TitleText").window_text() == "Confirm Cleanup Execution"
    confirm_dlg.child_window(auto_id="CancelBtn").wrapper_object().invoke()
    confirm_dlg.wait_not("visible", timeout=5)

    # Seeded file must still exist because user cancelled!
    assert (tmp_path / "Temp" / "clearpulse_e2e_old.tmp").exists()


@pytest.mark.e2e
def test_registry_audit_conservative_scan_and_backups_tabs(app):
    win, _ = app
    page = ClearPulsePage(win)

    page.navigate_to("NavRegistry", "RegistryTitle")
    page.click(page.by_id("BtnRegistryScan"))
    page.wait_until(
        lambda: page.by_id("RegistryStatusText").wrapper_object().window_text().strip() != "",
        timeout=20,
    )

    page.navigate_to("NavBackupRestore", "BackupTitle")
    # Regression check: switching Backup tabs works properly
    win.child_window(title="Operation Logs", control_type="RadioButton").wrapper_object().select()
    win.child_window(title="System Restore Points", control_type="RadioButton").wrapper_object().select()
    win.child_window(title="Registry Backups", control_type="RadioButton").wrapper_object().select()

    # Verify Create Restore Point button triggers confirmation dialog when elevated (safe cancel)
    page.click(page.by_id("BtnCreateRestorePoint"))
    dlg = page.wait_window("Create Restore Point", timeout=10)
    dlg.child_window(auto_id="CancelBtn").wrapper_object().invoke()
    dlg.wait_not("visible", timeout=5)


@pytest.mark.e2e
def test_uninstaller_and_system_info_tabs_real_data(app):
    win, _ = app
    page = ClearPulsePage(win)

    page.navigate_to("NavUninstaller", "UninstallerTitle")
    grid = page.by_id("UninstallerGrid")
    page.wait_visible(grid, timeout=15)
    page.type_text(page.by_id("UninstallerSearchBox"), "ClearPulse_NonExistent_XYZ")

    page.navigate_to("NavSystemInfo", "SysInfoTitle")
    page.wait_until(lambda: "Windows" in page.get_text(page.by_id("SysInfoHeaderSummary")), timeout=15)
    # Regression check: System Info tabs switch cleanly
    win.child_window(title="Storage & GPU", control_type="RadioButton").wrapper_object().select()
    page.wait_until(lambda: win.child_window(title="Graphics Adapters (GPU)").exists(), timeout=5)
    win.child_window(title="Motherboard & BIOS", control_type="RadioButton").wrapper_object().select()
    win.child_window(title="Network Adapters", control_type="RadioButton").wrapper_object().select()
    page.screenshot("system_info")


@pytest.mark.e2e
def test_settings_persistence_and_privacy_startup_render(app):
    win, tmp_path = app
    page = ClearPulsePage(win)

    page.navigate_to("NavStartup", "StartupTitle")
    page.wait_visible(page.by_id("StartupGrid"), timeout=15)

    page.navigate_to("NavPrivacy", "PrivacyTitle")
    page.wait_visible(win.child_window(title="Location Permissions", control_type="Button"), timeout=10)

    page.navigate_to("NavSettings", "SettingsTitle")
    compact_toggle = win.child_window(title="Use compact table rows", control_type="CheckBox")
    compact_toggle.wrapper_object().toggle()

    settings_file = tmp_path / "AppData" / "Local" / "ClearPulse" / "settings.json"
    page.wait_until(lambda: settings_file.exists() and '"CompactTableRows": true' in settings_file.read_text(encoding="utf-8"), timeout=10)
