using System.Text.Json;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;

namespace ClearPulse.Infrastructure.Services;

public sealed class SettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsPath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public AppSettings Current { get; private set; } = new();

    public SettingsService()
    {
        var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(localAppData))
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var appData = Path.Combine(localAppData, "ClearPulse");
        Directory.CreateDirectory(appData);
        _settingsPath = Path.Combine(appData, "settings.json");
    }

    public async Task LoadAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!File.Exists(_settingsPath))
            {
                Current = new AppSettings();
                await WriteSettingsAsync(ct);
                return;
            }

            await using var fs = File.OpenRead(_settingsPath);
            var loaded = await JsonSerializer.DeserializeAsync<AppSettings>(fs, JsonOptions, ct);
            Current = loaded ?? new AppSettings();
            Sanitize(Current);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Current = new AppSettings();
        }
        finally
        {
            _gate.Release();
        }
    }

    private static void Sanitize(AppSettings settings)
    {
        settings.LanguageCode = settings.LanguageCode?.StartsWith("ru", StringComparison.OrdinalIgnoreCase) == true
            ? "ru-RU" : "en-US";
        if (!Enum.IsDefined(settings.DefaultDeletionMode))
            settings.DefaultDeletionMode = CleanupDeletionMode.RecycleBin;
        if (!Enum.IsDefined(settings.ThemeMode))
            settings.ThemeMode = AppThemeMode.System;
        settings.TempFileMinAgeHours = Math.Clamp(settings.TempFileMinAgeHours, 0, 720);
        settings.ExcludedPaths ??= [];
        settings.ExcludedRegistryKeys ??= [];
        settings.OriginalTweaksState ??= [];
    }

    public async Task SaveAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var dir = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            await WriteSettingsAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task WriteSettingsAsync(CancellationToken ct)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(Current, JsonOptions);
        var temp = $"{_settingsPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, data, ct);
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(_settingsPath))
                        File.Replace(temp, _settingsPath, _settingsPath + ".bak");
                    else
                        File.Move(temp, _settingsPath);
                    break;
                }
                catch (IOException ex) when (attempt < 5 && (ex.HResult & 0xffff) is 32 or 33)
                {
                    // A reader opened the destination without FileShare.Delete.
                    await Task.Delay(25 << attempt, ct);
                }
            }
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
