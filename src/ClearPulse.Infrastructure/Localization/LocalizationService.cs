using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using ClearPulse.Core.Interfaces;

namespace ClearPulse.Infrastructure.Localization;

public sealed class LocalizationService : ILocalizationService
{
    private readonly Dictionary<string, Dictionary<string, string>> _catalogs = new(StringComparer.OrdinalIgnoreCase);
    private string _currentLanguageCode = "en-US";

    public event PropertyChangedEventHandler? PropertyChanged;

    public LocalizationService()
    {
        LoadEmbedded("en-US", "ClearPulse.Infrastructure.Localization.Strings.en-US.json");
        LoadEmbedded("ru-RU", "ClearPulse.Infrastructure.Localization.Strings.ru-RU.json");
    }

    public string CurrentLanguageCode => _currentLanguageCode;

    public string this[string key]
    {
        get
        {
            if (_catalogs.TryGetValue(_currentLanguageCode, out var active) && active.TryGetValue(key, out var value))
                return value;

            if (_catalogs.TryGetValue("en-US", out var fallback) && fallback.TryGetValue(key, out var fallbackVal))
                return fallbackVal;

            return key;
        }
    }

    public string Format(string key, params object[] args)
    {
        var template = this[key];
        try
        {
            return string.Format(CultureInfo.GetCultureInfo(_currentLanguageCode), template, args);
        }
        catch
        {
            return template;
        }
    }

    public void SetLanguage(string languageCode)
    {
        var normalized = languageCode.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "ru-RU" : "en-US";
        if (string.Equals(_currentLanguageCode, normalized, StringComparison.OrdinalIgnoreCase))
            return;

        _currentLanguageCode = normalized;
        var culture = CultureInfo.GetCultureInfo(normalized);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguageCode)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public IReadOnlyDictionary<string, string> GetAllStrings(string languageCode)
    {
        var normalized = languageCode.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "ru-RU" : "en-US";
        return _catalogs.TryGetValue(normalized, out var dict)
            ? dict
            : new Dictionary<string, string>();
    }

    private void LoadEmbedded(string code, string resourceName)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(resourceName);
        if (stream is null)
            return;

        var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
        if (parsed is not null)
            _catalogs[code] = new Dictionary<string, string>(parsed, StringComparer.Ordinal);
    }
}
