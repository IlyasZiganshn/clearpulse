from pages.base_page import BasePage


class ClearPulsePage(BasePage):
    SIMPLE_NAV_SCREENS = [
        ("NavDashboard", "DashboardTitle"),
        ("NavCleanupHub", "QuickCleanTitle"),
        ("NavStorageHub", "DiskTitle"),
        ("NavSpeedHub", "StartupTitle"),
        ("NavSettings", "SettingsTitle"),
    ]

    ADVANCED_NAV_SCREENS = [
        ("NavRegistry", "RegistryTitle"),
        ("NavSystemMaintenance", "MaintTitle"),
        ("NavSystemInfo", "SysInfoTitle"),
        ("NavBackupRestore", "BackupTitle"),
    ]

    def navigate_to(self, nav_id, expected_title_id):
        nav_btn = self.by_id(nav_id)
        self.click(nav_btn)
        title_ctrl = self.by_id(expected_title_id)
        self.wait_visible(title_ctrl)
        return self.get_text(title_ctrl)

    def select_hub_tab(self, tab_id, expected_title_id):
        tab = self.by_id(tab_id)
        self.wait_visible(tab)
        tab.wrapper_object().select()
        title_ctrl = self.by_id(expected_title_id)
        self.wait_visible(title_ctrl)
        return self.get_text(title_ctrl)

    def navigate_hub_tab(self, nav_id, tab_id, expected_title_id):
        self.click(self.by_id(nav_id))
        return self.select_hub_tab(tab_id, expected_title_id)

    def set_advanced_mode(self, enabled=True):
        chk = self.by_id("ChkAdvancedMode").wrapper_object()
        current = chk.get_toggle_state() == 1
        if current != enabled:
            chk.toggle()

    def toggle_language(self):
        self.click(self.by_id("BtnLangToggle"))

    def toggle_theme(self):
        self.click(self.by_id("BtnThemeToggle"))

    def get_lang_badge(self):
        return self.get_text(self.by_id("TxtLangBadge"))
