using System.Globalization;

namespace ClearPulse.Core.Helpers;

public static class ByteSizeFormatter
{
    private static readonly string[] EnUnits = ["B", "KB", "MB", "GB", "TB"];
    private static readonly string[] RuUnits = ["Б", "КБ", "МБ", "ГБ", "ТБ"];

    public static string Format(long bytes, string? languageCode = null)
    {
        if (bytes < 0) bytes = 0;

        var isRussian = (languageCode ?? CultureInfo.CurrentUICulture.Name)
            .StartsWith("ru", StringComparison.OrdinalIgnoreCase);

        var units = isRussian ? RuUnits : EnUnits;
        var culture = isRussian ? CultureInfo.GetCultureInfo("ru-RU") : CultureInfo.GetCultureInfo("en-US");

        double value = bytes;
        var unitIndex = 0;
        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        var format = unitIndex == 0 ? "0" : (value >= 100 ? "0.#" : "0.##");
        return $"{value.ToString(format, culture)} {units[unitIndex]}";
    }
}
