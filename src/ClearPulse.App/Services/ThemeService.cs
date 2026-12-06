using System.Windows;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using Microsoft.Win32;

namespace ClearPulse.App.Services;

public sealed class ThemeService : IThemeService
{
    public AppThemeMode CurrentThemeMode { get; private set; } = AppThemeMode.System;
    public bool IsDarkEffective { get; private set; }

    public event EventHandler? ThemeChanged;

    public void ApplyTheme(AppThemeMode mode)
    {
        CurrentThemeMode = mode;
        var dark = mode switch
        {
            AppThemeMode.Dark => true,
            AppThemeMode.Light => false,
            _ => IsWindowsDarkMode()
        };

        IsDarkEffective = dark;
        var uri = new Uri(dark ? "Themes/DarkTheme.xaml" : "Themes/LightTheme.xaml", UriKind.Relative);

        if (Application.Current is not null)
        {
            var dictionaries = Application.Current.Resources.MergedDictionaries;
            var existing = dictionaries.FirstOrDefault(d =>
                d.Source is not null &&
                (d.Source.OriginalString.Contains("LightTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                 d.Source.OriginalString.Contains("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase)));

            var next = new ResourceDictionary { Source = uri };
            if (existing is not null)
            {
                var idx = dictionaries.IndexOf(existing);
                dictionaries[idx] = next;
            }
            else
            {
                dictionaries.Insert(0, next);
            }
        }

        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool IsWindowsDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false);
            var val = key?.GetValue("AppsUseLightTheme");
            return val is int i && i == 0;
        }
        catch
        {
            return false;
        }
    }
}
