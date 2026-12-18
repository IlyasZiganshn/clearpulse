using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using ClearPulse.Core.Safety;
using ClearPulse.Infrastructure.Localization;
using ClearPulse.Infrastructure.Services;
using Microsoft.Win32;

namespace ClearPulse.Tests;

[Collection("Windows profile")]
public sealed class SafetyAndSettingsTests : IsolatedProfile
{
    [Fact]
    public void ProtectedPathGuard_BlocksSystemPersonalAndExcludedPaths()
    {
        var guard = new ProtectedPathGuard();
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var sys32 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "drivers");

        Assert.True(guard.IsPathProtectedForCleanup(sys32));
        Assert.True(guard.IsPathProtectedForCleanup(Path.Combine(docs, "report.docx")));
        Assert.True(guard.IsPathProtectedForCleanup(@"D:\Custom\keep\file.tmp", [@"D:\Custom\keep"]));
        Assert.True(guard.IsPathProtectedForCleanup(@"C:\"));
        Assert.False(guard.IsPathProtectedForCleanup(Path.Combine(Path.GetTempPath(), "safe_temp.tmp")));
    }

    [Fact]
    public void ProtectedPathGuard_BlocksExtendedLengthTraversalAndSlashWildcards()
    {
        var guard = new ProtectedPathGuard();
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        // Extended-length \\?\ bypass attempt
        Assert.True(guard.IsPathProtectedForCleanup(@"\\?\" + Path.Combine(winDir, "System32", "cmd.exe")));
        Assert.True(guard.IsPathProtectedForDirectDelete(@"\\?\" + Path.Combine(winDir, "System32", "kernel32.dll")));

        // Relative .. traversal into personal folder
        var traversal = Path.Combine(Path.GetTempPath(), "..", Path.GetFileName(docs), "secret.docx");
        if (Path.GetFullPath(traversal).StartsWith(docs, StringComparison.OrdinalIgnoreCase))
            Assert.True(guard.IsPathProtectedForCleanup(traversal));

        // Forward-slash wildcard exclusion
        Assert.True(guard.IsPathProtectedForCleanup(@"D:\Temp\keep\file.log", ["D:/Temp/keep/*"]));
    }

    [Fact]
    public void ProtectedPathGuard_BlocksCriticalRegistryAndProcesses()
    {
        var guard = new ProtectedPathGuard();

        Assert.True(guard.IsRegistryPathProtected(@"HKLM\SYSTEM\CurrentControlSet\Services"));
        Assert.True(guard.IsRegistryPathProtected(@"HKLM\SAM\Domains"));
        Assert.True(guard.IsRegistryPathProtected(@"HKLM\SOFTWARE\Microsoft\Windows Defender\Features"));
        Assert.False(guard.IsRegistryPathProtected(@"HKCU\SOFTWARE\VendorApp\Obsolete"));

        Assert.True(guard.IsCriticalProcess("csrss.exe"));
        Assert.True(guard.IsCriticalProcess("svchost"));
        Assert.False(guard.IsCriticalProcess("notepad"));
    }

    [Fact]
    public void LocalizationService_HasCompleteEnAndRuParity()
    {
        var loc = new LocalizationService();
        var en = loc.GetAllStrings("en-US");
        var ru = loc.GetAllStrings("ru-RU");

        Assert.NotEmpty(en);
        Assert.Equal(en.Count, ru.Count);
        foreach (var key in en.Keys)
            Assert.True(ru.ContainsKey(key), $"Missing Russian translation for key: {key}");

        loc.SetLanguage("ru-RU");
        Assert.Equal("ru-RU", loc.CurrentLanguageCode);
        Assert.Equal("Главная", loc["Nav.Dashboard"]);
        Assert.Equal("Очистка", loc["Nav.Hub.Cleanup"]);
    }

    [Fact]
    public void ByteSizeFormatter_FormatsLocalizedUnits()
    {
        Assert.Equal("1 KB", ByteSizeFormatter.Format(1024, "en-US"));
        Assert.Equal("1 КБ", ByteSizeFormatter.Format(1024, "ru-RU"));
    }

    [Fact]
    public async Task SettingsService_RetriesWhenAReaderBrieflyLocksSettings()
    {
        var settings = new SettingsService();
        await settings.LoadAsync();
        var path = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")!, "ClearPulse", "settings.json");
        Task save;
        using (File.OpenRead(path))
        {
            settings.Current.CompactTableRows = true;
            save = settings.SaveAsync();
            await Task.Delay(80);
        }
        await save;
        var reloaded = new SettingsService();
        await reloaded.LoadAsync();
        Assert.True(reloaded.Current.CompactTableRows);
    }

    [Fact]
    public async Task SettingsService_PersistsAcrossReloadAndSanitizesCorruptedInput()
    {
        var isolatedLocal = Path.Combine(Path.GetTempPath(), "ClearPulseSettingsTest_" + Guid.NewGuid().ToString("N"));
        var prevLocal = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        Environment.SetEnvironmentVariable("LOCALAPPDATA", isolatedLocal);

        try
        {
            var svc1 = new SettingsService();
            svc1.Current.LanguageCode = "ru-RU";
            svc1.Current.ThemeMode = AppThemeMode.Dark;
            svc1.Current.TempFileMinAgeHours = 72;
            svc1.Current.CompactTableRows = true;
            svc1.Current.ExcludedPaths.Add(@"D:\SafeKeep");
            await svc1.SaveAsync();

            var svc2 = new SettingsService();
            await svc2.LoadAsync();
            Assert.Equal("ru-RU", svc2.Current.LanguageCode);
            Assert.Equal(AppThemeMode.Dark, svc2.Current.ThemeMode);
            Assert.Equal(72, svc2.Current.TempFileMinAgeHours);
            Assert.True(svc2.Current.CompactTableRows);
            Assert.Contains(@"D:\SafeKeep", svc2.Current.ExcludedPaths);

            // Corrupt settings.json -> safe fallback
            var settingsFile = Path.Combine(isolatedLocal, "ClearPulse", "settings.json");
            var previous = await File.ReadAllTextAsync(settingsFile);
            svc2.Current.TempFileMinAgeHours = 36;
            await svc2.SaveAsync();
            Assert.Equal(previous, await File.ReadAllTextAsync(settingsFile + ".bak"));
            await File.WriteAllTextAsync(settingsFile, "{ invalid json !!!");
            await svc2.LoadAsync();
            Assert.Equal("en-US", svc2.Current.LanguageCode);

            // Out-of-range settings -> sanitized safely
            await File.WriteAllTextAsync(settingsFile, "{\"LanguageCode\":\"zz-ZZ\",\"TempFileMinAgeHours\":-99}");
            await svc2.LoadAsync();
            Assert.Equal("en-US", svc2.Current.LanguageCode);
            Assert.Equal(0, svc2.Current.TempFileMinAgeHours);

            await File.WriteAllTextAsync(settingsFile, """{"DefaultDeletionMode":77,"ThemeMode":999,"LanguageCode":"ru"}""");
            await svc2.LoadAsync();
            Assert.Equal(CleanupDeletionMode.RecycleBin, svc2.Current.DefaultDeletionMode);
            Assert.Equal(AppThemeMode.System, svc2.Current.ThemeMode);
            Assert.Equal("ru-RU", svc2.Current.LanguageCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", prevLocal);
            if (Directory.Exists(isolatedLocal))
                Directory.Delete(isolatedLocal, recursive: true);
        }
    }
}
