using System.Diagnostics;
using System.Runtime.InteropServices;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using ClearPulse.Core.Safety;
using Microsoft.Win32;

namespace ClearPulse.Infrastructure.Services;

public sealed class PerformanceService : IPerformanceService
{
    private readonly IProtectedPathGuard _guard;
    private readonly ISettingsService _settings;
    private readonly IOperationHistoryService _history;

    public PerformanceService(
        IProtectedPathGuard guard,
        ISettingsService settings,
        IOperationHistoryService history)
    {
        _guard = guard;
        _settings = settings;
        _history = history;
    }

    public Task<IReadOnlyList<ProcessResourceInfo>> GetTopProcessesAsync(int count = 20, CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<ProcessResourceInfo>>(() =>
        {
            var list = new List<ProcessResourceInfo>();
            var selfPid = Environment.ProcessId;

            foreach (var p in Process.GetProcesses())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (p.Id <= 4 || p.Id == selfPid)
                        continue;

                    string exe = string.Empty;
                    try { exe = p.MainModule?.FileName ?? string.Empty; } catch { }

                    list.Add(new ProcessResourceInfo
                    {
                        ProcessId = p.Id,
                        Name = p.ProcessName,
                        ExecutablePath = exe,
                        WorkingSetBytes = p.WorkingSet64,
                        IsProtectedSystemProcess = _guard.IsCriticalProcess(p.ProcessName)
                    });
                }
                catch { }
                finally
                {
                    p.Dispose();
                }
            }

            return list.OrderByDescending(x => x.WorkingSetBytes).Take(count).ToList();
        }, ct);
    }

    public async Task<(bool Success, string Message)> TryEndProcessAsync(ProcessResourceInfo process, CancellationToken ct = default)
    {
        if (process.IsProtectedSystemProcess || _guard.IsCriticalProcess(process.Name))
            return (false, $"'{process.Name}' is a protected Windows system process and cannot be terminated.");

        try
        {
            using var proc = Process.GetProcessById(process.ProcessId);
            proc.Kill();
            await proc.WaitForExitAsync(ct);

            await _history.RecordAsync(new OperationLogEntry(
                Guid.NewGuid().ToString("N")[..10],
                DateTime.UtcNow,
                "Performance",
                "End Process",
                $"{process.Name} (PID {process.ProcessId})",
                process.WorkingSetBytes,
                true), CancellationToken.None);

            return (true, $"Terminated {process.Name}.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public Task<IReadOnlyList<PerformanceTweakItem>> GetTweaksAsync(CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<PerformanceTweakItem>>(() =>
        {
            var bgDisabled = ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 0) == 1;
            var menuDelay = ReadString(Registry.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", "400");
            var minAnimate = ReadString(Registry.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "1") == "0";
            var gameMode = ReadDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode", 1) == 1;

            return
            [
                new PerformanceTweakItem
                {
                    Id = "bg_apps",
                    Category = "Background",
                    TitleKey = "Perf.Tweak.BgApps",
                    DescriptionKey = "Perf.Tweak.BgAppsDesc",
                    IsEnabled = bgDisabled,
                    OriginalValue = bgDisabled,
                    DefaultWindowsValue = false,
                    CurrentStateLabel = bgDisabled ? "Disabled (Optimized)" : "Windows Default"
                },
                new PerformanceTweakItem
                {
                    Id = "menu_delay",
                    Category = "Responsiveness",
                    TitleKey = "Perf.Tweak.MenuDelay",
                    DescriptionKey = "Perf.Tweak.MenuDelayDesc",
                    IsEnabled = int.TryParse(menuDelay, out var ms) && ms <= 150,
                    OriginalValue = int.TryParse(menuDelay, out var ms2) && ms2 <= 150,
                    DefaultWindowsValue = false,
                    CurrentStateLabel = $"{menuDelay} ms"
                },
                new PerformanceTweakItem
                {
                    Id = "visual_anim",
                    Category = "Visual",
                    TitleKey = "Perf.Tweak.VisualAnim",
                    DescriptionKey = "Perf.Tweak.VisualAnimDesc",
                    IsEnabled = minAnimate,
                    OriginalValue = minAnimate,
                    DefaultWindowsValue = false,
                    CurrentStateLabel = minAnimate ? "Animations Off" : "Windows Default"
                },
                new PerformanceTweakItem
                {
                    Id = "game_mode",
                    Category = "Power",
                    TitleKey = "Perf.Tweak.GameMode",
                    DescriptionKey = "Perf.Tweak.GameModeDesc",
                    IsEnabled = gameMode,
                    OriginalValue = gameMode,
                    DefaultWindowsValue = true,
                    CurrentStateLabel = gameMode ? "Enabled" : "Disabled"
                }
            ];
        }, ct);
    }

    public async Task<(bool Success, string Message)> ApplyTweakAsync(PerformanceTweakItem tweak, bool enable, CancellationToken ct = default)
    {
        try
        {
            switch (tweak.Id)
            {
                case "bg_apps":
                    SaveOriginalIfMissing("bg_apps", ReadDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 0).ToString());
                    WriteDword(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", enable ? 1 : 0);
                    tweak.CurrentStateLabel = enable ? "Disabled (Optimized)" : "Windows Default";
                    break;

                case "menu_delay":
                    SaveOriginalIfMissing("menu_delay", ReadString(Registry.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", "400"));
                    var delayVal = enable ? "100" : "400";
                    WriteString(Registry.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", delayVal);
                    SystemParametersInfoW(SPI_SETMENUSHOWDELAY, (uint)(enable ? 100 : 400), IntPtr.Zero, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
                    tweak.CurrentStateLabel = $"{delayVal} ms";
                    break;

                case "visual_anim":
                    SaveOriginalIfMissing("visual_anim", ReadString(Registry.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "1"));
                    var animVal = enable ? "0" : "1";
                    WriteString(Registry.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", animVal);
                    var animInfo = new ANIMATIONINFO { cbSize = (uint)Marshal.SizeOf<ANIMATIONINFO>(), iMinAnimate = enable ? 0 : 1 };
                    SystemParametersInfoAnim(SPI_SETANIMATION, animInfo.cbSize, ref animInfo, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
                    tweak.CurrentStateLabel = enable ? "Animations Off" : "Windows Default";
                    break;

                case "game_mode":
                    SaveOriginalIfMissing("game_mode", ReadDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode", 1).ToString());
                    WriteDword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AllowAutoGameMode", enable ? 1 : 0);
                    tweak.CurrentStateLabel = enable ? "Enabled" : "Disabled";
                    break;
            }

            tweak.IsEnabled = enable;
            await _settings.SaveAsync(ct);

            await _history.RecordAsync(new OperationLogEntry(
                Guid.NewGuid().ToString("N")[..10],
                DateTime.UtcNow,
                "Performance",
                "Apply Setting",
                $"{tweak.Id} -> {tweak.CurrentStateLabel}",
                0,
                true), CancellationToken.None);

            return (true, "Setting updated.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public async Task ResetAllToDefaultsAsync(CancellationToken ct = default)
    {
        var tweaks = await GetTweaksAsync(ct);
        foreach (var t in tweaks)
            await ApplyTweakAsync(t, t.DefaultWindowsValue, ct);
    }

    private void SaveOriginalIfMissing(string key, string value)
    {
        if (!_settings.Current.OriginalTweaksState.ContainsKey(key))
            _settings.Current.OriginalTweaksState[key] = value;
    }

    private static int ReadDword(RegistryKey root, string path, string name, int fallback)
    {
        try
        {
            using var k = root.OpenSubKey(path, false);
            return k?.GetValue(name) is int i ? i : fallback;
        }
        catch { return fallback; }
    }

    private static string ReadString(RegistryKey root, string path, string name, string fallback)
    {
        try
        {
            using var k = root.OpenSubKey(path, false);
            return k?.GetValue(name)?.ToString() ?? fallback;
        }
        catch { return fallback; }
    }

    private static void WriteDword(RegistryKey root, string path, string name, int value)
    {
        using var k = root.CreateSubKey(path, writable: true);
        k?.SetValue(name, value, RegistryValueKind.DWord);
    }

    private static void WriteString(RegistryKey root, string path, string name, string value)
    {
        using var k = root.CreateSubKey(path, writable: true);
        k?.SetValue(name, value, RegistryValueKind.String);
    }

    private const uint SPI_SETANIMATION = 0x0049;
    private const uint SPI_SETMENUSHOWDELAY = 0x006B;
    private const uint SPIF_UPDATEINIFILE = 0x0001;
    private const uint SPIF_SENDCHANGE = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct ANIMATIONINFO
    {
        public uint cbSize;
        public int iMinAnimate;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoAnim(uint uiAction, uint uiParam, ref ANIMATIONINFO pvParam, uint fWinIni);
}
