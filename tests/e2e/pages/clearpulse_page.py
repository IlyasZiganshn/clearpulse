from pages.base_page import BasePage


class ClearPulsePage(BasePage):
    NAV_SCREENS = [
        ("NavDashboard", "DashboardTitle"),
        ("NavHealthCheck", "HealthTitle"),
        ("NavCustomCleanup", "CleanupTitle"),
        ("NavRegistry", "RegistryTitle"),
        ("NavUninstaller", "UninstallerTitle"),
        ("NavStartup", "StartupTitle"),
        ("NavDiskAnalyzer", "DiskTitle"),
        ("NavDuplicateFinder", "DuplicateTitle"),
        ("NavSystemInfo", "SysInfoTitle"),
        ("NavSystemMaintenance", "MaintTitle"),
        ("NavPerformanceOptimizer", "PerfTitle"),
        ("NavPrivacy", "PrivacyTitle"),
        ("NavBackupRestore", "BackupTitle"),
        ("NavSettings", "SettingsTitle"),
    ]

    def navigate_to(self, nav_id, expected_title_id):
        nav_btn = self.by_id(nav_id)
        self.click(nav_btn)
        title_ctrl = self.by_id(expected_title_id)
        self.wait_visible(title_ctrl)
        return self.get_text(title_ctrl)

    def toggle_language(self):
        self.click(self.by_id("BtnLangToggle"))

    def toggle_theme(self):
        self.click(self.by_id("BtnThemeToggle"))

    def get_lang_badge(self):
        return self.get_text(self.by_id("TxtLangBadge"))
