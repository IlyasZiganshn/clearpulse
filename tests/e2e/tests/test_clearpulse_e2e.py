import os
import time
import pytest
from pages.clearpulse_page import ClearPulsePage


@pytest.mark.smoke
@pytest.mark.timeout(240)
def test_all_15_sections_via_simple_hubs_and_advanced_mode(app):
    win, _ = app
    page = ClearPulsePage(win)

    # Verify Dashboard loads real Windows version label and empty history notice
    page.wait_until(lambda: "Windows" in page.get_text(page.by_id("DashboardWindowsLabel")), timeout=15)
    page.wait_visible(page.by_id("DashboardNoActivityText"), timeout=10)

    # Simple Mode (default): Advanced items are hidden to avoid clutter
    assert not page.by_id("NavRegistry").exists(timeout=0.5)

    for nav_id, title_id in page.SIMPLE_NAV_SCREENS:
        title = page.navigate_to(nav_id, title_id)
        assert title.strip() != "", f"Empty title on screen {nav_id}"

    # Verify every unified Hub tab renders its screen cleanly (avoid re-clicking active nav item)
    assert page.navigate_hub_tab("NavCleanupHub", "TabCleanupQuick", "QuickCleanTitle").strip() != ""
    assert page.select_hub_tab("TabCleanupCheckup", "HealthTitle").strip() != ""
    assert page.select_hub_tab("TabCleanupCustom", "CleanupTitle").strip() != ""
    assert page.select_hub_tab("TabCleanupPrivacy", "PrivacyTitle").strip() != ""

    assert page.navigate_hub_tab("NavStorageHub", "TabStorageDisk", "DiskTitle").strip() != ""
    assert page.select_hub_tab("TabStorageApps", "UninstallerTitle").strip() != ""
    assert page.select_hub_tab("TabStorageDuplicates", "DuplicateTitle").strip() != ""

    assert page.navigate_hub_tab("NavSpeedHub", "TabSpeedStartup", "StartupTitle").strip() != ""
    assert page.select_hub_tab("TabSpeedMemory", "PerfTitle").strip() != ""

    # Turn on Advanced Mode -> reveals pro tools in sidebar
    page.set_advanced_mode(True)
    page.wait_visible(page.by_id("NavRegistry"), timeout=5)
    for nav_id, title_id in page.ADVANCED_NAV_SCREENS:
        title = page.navigate_to(nav_id, title_id)
        assert title.strip() != "", f"Empty title on advanced screen {nav_id}"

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
    assert page.navigate_hub_tab("NavCleanupHub", "TabCleanupCustom", "CleanupTitle") == "Выборочная очистка"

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

    page.navigate_hub_tab("NavCleanupHub", "TabCleanupCheckup", "HealthTitle")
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

    page.navigate_hub_tab("NavCleanupHub", "TabCleanupCustom", "CleanupTitle")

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

    page.set_advanced_mode(True)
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

    page.navigate_hub_tab("NavStorageHub", "TabStorageApps", "UninstallerTitle")
    grid = page.by_id("UninstallerGrid")
    page.wait_visible(grid, timeout=15)
    page.type_text(page.by_id("UninstallerSearchBox"), "ClearPulse_NonExistent_XYZ")

    page.set_advanced_mode(True)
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

    page.navigate_hub_tab("NavSpeedHub", "TabSpeedStartup", "StartupTitle")
    page.wait_visible(page.by_id("StartupGrid"), timeout=15)

    page.navigate_hub_tab("NavCleanupHub", "TabCleanupPrivacy", "PrivacyTitle")
    page.wait_visible(win.child_window(title="Location Permissions", control_type="Button"), timeout=10)

    page.navigate_to("NavSettings", "SettingsTitle")
    compact_toggle = win.child_window(title="Use compact table rows", control_type="CheckBox")
    compact_toggle.wrapper_object().toggle()

    settings_file = tmp_path / "AppData" / "Local" / "ClearPulse" / "settings.json"
    page.wait_until(lambda: settings_file.exists() and '"CompactTableRows": true' in settings_file.read_text(encoding="utf-8"), timeout=10)


@pytest.mark.e2e
def test_quick_clean_executes_sandboxed_cleanup(app):
    win, tmp_path = app
    page = ClearPulsePage(win)

    edge_cache = tmp_path / "AppData" / "Local" / "Microsoft" / "Edge" / "User Data" / "Default" / "Cache"
    edge_cache.mkdir(parents=True, exist_ok=True)
    cached_file = edge_cache / "qc_e2e_asset.bin"
    cached_file.write_bytes(b"Q" * 8192)
    old_ts = time.time() - 3600
    os.utime(cached_file, (old_ts, old_ts))

    page.navigate_hub_tab("NavCleanupHub", "TabCleanupQuick", "QuickCleanTitle")
    page.click(page.by_id("BtnQuickCleanScan"))
    page.wait_visible(page.by_id("BtnQuickCleanRun"), timeout=25)

    # Isolate cleanup strictly to the sandboxed Edge cache folder
    win.child_window(title="Clear", control_type="Button").wrapper_object().invoke()
    edge_toggle = win.child_window(title="Microsoft Edge Cache", control_type="CheckBox")
    edge_toggle.wrapper_object().toggle()

    page.wait_enabled(page.by_id("BtnQuickCleanRun"), timeout=5)
    page.click(page.by_id("BtnQuickCleanRun"))

    confirm_dlg = page.wait_window("Confirm cleanup", timeout=10)
    confirm_dlg.child_window(auto_id="ConfirmBtn").wrapper_object().invoke()
    confirm_dlg.wait_not("visible", timeout=10)

    page.wait_visible(win.child_window(title="Cleanup complete"), timeout=20)
    assert not cached_file.exists(), "Quick Clean should have moved sandboxed cache file to Recycle Bin"


@pytest.mark.e2e
def test_health_check_executes_sandboxed_browser_cleanup(app):
    win, tmp_path = app
    page = ClearPulsePage(win)

    edge_cache = tmp_path / "AppData" / "Local" / "Microsoft" / "Edge" / "User Data" / "Default" / "Cache"
    edge_cache.mkdir(parents=True, exist_ok=True)
    cached_file = edge_cache / "hc_e2e_asset.bin"
    cached_file.write_bytes(b"H" * 8192)
    old_ts = time.time() - 3600
    os.utime(cached_file, (old_ts, old_ts))

    page.navigate_hub_tab("NavCleanupHub", "TabCleanupCheckup", "HealthTitle")
    page.click(page.by_id("BtnHealthStartScan"))
    page.wait_visible(page.by_id("HealthSummaryText"), timeout=25)

    # Uncheck Temporary & Junk Files pillar (index 0) if selected so only sandboxed Browser pillar (index 1) is cleaned
    temp_chk = win.child_window(title="Selected", control_type="CheckBox", found_index=0).wrapper_object()
    if temp_chk.get_toggle_state() == 1:
        temp_chk.toggle()

    page.click(page.by_id("BtnHealthApplySelected"))
    confirm_dlg = page.wait_window("Confirm Cleanup Execution", timeout=10)
    confirm_dlg.child_window(auto_id="ConfirmBtn").wrapper_object().invoke()
    confirm_dlg.wait_not("visible", timeout=10)

    page.wait_visible(win.child_window(title="Health Check Complete"), timeout=20)
    assert not cached_file.exists(), "Health Check should have cleaned sandboxed browser cache file"


@pytest.mark.e2e
def test_custom_cleanup_executes_sandboxed_app_cache_cleanup(app):
    win, tmp_path = app
    page = ClearPulsePage(win)

    edge_cache = tmp_path / "AppData" / "Local" / "Microsoft" / "Edge" / "User Data" / "Default" / "Cache"
    edge_cache.mkdir(parents=True, exist_ok=True)
    cached_file = edge_cache / "cc_e2e_asset.bin"
    cached_file.write_bytes(b"C" * 8192)
    old_ts = time.time() - 3600
    os.utime(cached_file, (old_ts, old_ts))

    page.navigate_hub_tab("NavCleanupHub", "TabCleanupCustom", "CleanupTitle")

    # Uncheck default Windows categories inside WindowsCategoriesList so only sandboxed Applications cache is cleaned
    win_list = page.by_id("WindowsCategoriesList")
    for chk in win_list.wrapper_object().descendants(control_type="CheckBox"):
        if chk.get_toggle_state() == 1:
            chk.toggle()

    win.child_window(title="Applications", control_type="RadioButton").wrapper_object().select()
    page.wait_until(lambda: win.child_window(title="Microsoft Edge Cache").exists(), timeout=5)

    page.click(page.by_id("BtnCleanupAnalyze"))
    page.wait_enabled(page.by_id("BtnCleanupRun"), timeout=20)
    page.click(page.by_id("BtnCleanupRun"))

    confirm_dlg = page.wait_window("Confirm Cleanup Execution", timeout=10)
    confirm_dlg.child_window(auto_id="ConfirmBtn").wrapper_object().invoke()
    confirm_dlg.wait_not("visible", timeout=10)

    page.wait_until(lambda: "Processed" in page.get_text(page.by_id("CleanupStatusText")), timeout=20)
    assert not cached_file.exists(), "Custom Cleanup should have cleaned sandboxed Edge cache file"


@pytest.mark.e2e
def test_system_maintenance_dns_flush_executes(app):
    win, _ = app
    page = ClearPulsePage(win)

    page.set_advanced_mode(True)
    page.navigate_to("NavSystemMaintenance", "MaintTitle")
    page.wait_visible(win.child_window(title="Flush DNS Resolver Cache"), timeout=10)

    # Flush DNS is the 4th task row (index 3) and does not require elevation
    run_btn = win.child_window(title="Run Task", control_type="Button", found_index=3)
    run_btn.wrapper_object().invoke()

    page.wait_until(lambda: page.get_text(page.by_id("MaintConsoleBox")).strip() != "", timeout=15)


@pytest.mark.e2e
def test_titlebar_changes_sync_to_open_settings(app):
    win, _ = app
    page = ClearPulsePage(win)
    page.navigate_to("NavSettings", "SettingsTitle")
    page.toggle_language()
    page.wait_until(lambda: page.get_lang_badge() == "RU")
    assert "ru-RU" in page.by_id("SettingsLanguageCombo").wrapper_object().selected_text()
    page.toggle_theme()
    assert page.by_id("SettingsThemeCombo").wrapper_object().selected_text() in ("Тёмная тема", "Светлая тема")
