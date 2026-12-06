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
                await using var initFs = File.Create(_settingsPath);
                await JsonSerializer.SerializeAsync(initFs, Current, JsonOptions, ct);
                return;
            }

            await using var fs = File.OpenRead(_settingsPath);
            var loaded = await JsonSerializer.DeserializeAsync<AppSettings>(fs, JsonOptions, ct);
            Current = loaded ?? new AppSettings();
            Sanitize(Current);
        }
        catch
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
        if (string.IsNullOrWhiteSpace(settings.LanguageCode) ||
            (!settings.LanguageCode.StartsWith("en", StringComparison.OrdinalIgnoreCase) &&
             !settings.LanguageCode.StartsWith("ru", StringComparison.OrdinalIgnoreCase)))
        {
            settings.LanguageCode = "en-US";
        }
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

            await using var fs = File.Create(_settingsPath);
            await JsonSerializer.SerializeAsync(fs, Current, JsonOptions, ct);
        }
        finally
        {
            _gate.Release();
        }
    }
}
