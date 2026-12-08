using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using Microsoft.Win32;

namespace ClearPulse.Infrastructure.Services;

public sealed class PrivacyService : IPrivacyService
{
    private readonly IOperationHistoryService _history;

    public PrivacyService(IOperationHistoryService history)
    {
        _history = history;
    }

    public Task<IReadOnlyList<PrivacySettingItem>> GetWindowsPrivacySettingsAsync(CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<PrivacySettingItem>>(() =>
        {
            var items = new List<PrivacySettingItem>
            {
                new()
                {
                    Id = "ad_id",
                    TitleKey = "Privacy.Set.AdId",
                    DescriptionKey = "Privacy.Set.AdIdDesc",
                    RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo",
                    ValueName = "Enabled",
                    ProtectedValue = 0,
                    DefaultValue = 1
                },
                new()
                {
                    Id = "tailored",
                    TitleKey = "Privacy.Set.Tailored",
                    DescriptionKey = "Privacy.Set.TailoredDesc",
                    RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Privacy",
                    ValueName = "TailoredExperiencesWithDiagnosticDataEnabled",
                    ProtectedValue = 0,
                    DefaultValue = 1
                },
                new()
                {
                    Id = "app_launch",
                    TitleKey = "Privacy.Set.AppLaunch",
                    DescriptionKey = "Privacy.Set.AppLaunchDesc",
                    RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    ValueName = "Start_TrackProgs",
                    ProtectedValue = 0,
                    DefaultValue = 1
                }
            };

            foreach (var item in items)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var k = Registry.CurrentUser.OpenSubKey(item.RegistryPath, false);
                    var current = k?.GetValue(item.ValueName) is int v ? v : item.DefaultValue;
                    item.IsPrivacyProtected = current == item.ProtectedValue;
                }
                catch { }
            }

            return items;
        }, ct);
    }

    public async Task<(bool Success, string Message)> SetPrivacySettingAsync(PrivacySettingItem setting, bool protect, CancellationToken ct = default)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(setting.RegistryPath, writable: true);
            k?.SetValue(setting.ValueName, protect ? setting.ProtectedValue : setting.DefaultValue, RegistryValueKind.DWord);
            setting.IsPrivacyProtected = protect;

            await _history.RecordAsync(new OperationLogEntry(
                Guid.NewGuid().ToString("N")[..10],
                DateTime.UtcNow,
                "Privacy",
                protect ? "Enable Protection" : "Restore Default",
                setting.Id,
                0,
                true), CancellationToken.None);

            return (true, "Privacy setting updated.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public Task<IReadOnlyList<BrowserPrivacySummary>> GetBrowserPrivacySummariesAsync(CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<BrowserPrivacySummary>>(() =>
        {
            var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (string.IsNullOrWhiteSpace(localAppData))
                localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var list = new List<BrowserPrivacySummary>();

            InspectChromium("Microsoft Edge", Path.Combine(localAppData, "Microsoft", "Edge", "User Data", "Default"), list, ct);
            InspectChromium("Google Chrome", Path.Combine(localAppData, "Google", "Chrome", "User Data", "Default"), list, ct);

            var ffRoot = Path.Combine(localAppData, "Mozilla", "Firefox", "Profiles");
            if (Directory.Exists(ffRoot))
            {
                foreach (var prof in Directory.EnumerateDirectories(ffRoot).Take(1))
                {
                    ct.ThrowIfCancellationRequested();
                    var cacheBytes = DirSize(Path.Combine(prof, "cache2"), ct);
                    var roamingProf = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "Mozilla", "Firefox", "Profiles", Path.GetFileName(prof));
                    var cookiesBytes = FileSize(Path.Combine(roamingProf, "cookies.sqlite"));
                    var histBytes = FileSize(Path.Combine(roamingProf, "places.sqlite"));
                    list.Add(new BrowserPrivacySummary("Mozilla Firefox", prof, cacheBytes, cookiesBytes, histBytes, cookiesBytes > 0));
                }
            }

            return list;
        }, ct);
    }

    private static void InspectChromium(string name, string profileDir, List<BrowserPrivacySummary> list, CancellationToken ct)
    {
        if (!Directory.Exists(profileDir)) return;
        var cacheBytes = DirSize(Path.Combine(profileDir, "Cache"), ct) + DirSize(Path.Combine(profileDir, "Code Cache"), ct);
        var cookiesBytes = FileSize(Path.Combine(profileDir, "Network", "Cookies")) + FileSize(Path.Combine(profileDir, "Cookies"));
        var histBytes = FileSize(Path.Combine(profileDir, "History"));
        list.Add(new BrowserPrivacySummary(name, profileDir, cacheBytes, cookiesBytes, histBytes, cookiesBytes > 0));
    }

    private static long DirSize(string dir, CancellationToken ct)
    {
        if (!Directory.Exists(dir)) return 0;
        long total = 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true }))
            {
                ct.ThrowIfCancellationRequested();
                try { total += new FileInfo(f).Length; } catch { }
            }
        }
        catch { }
        return total;
    }

    private static long FileSize(string path)
    {
        try { return File.Exists(path) ? new FileInfo(path).Length : 0; } catch { return 0; }
    }
}
