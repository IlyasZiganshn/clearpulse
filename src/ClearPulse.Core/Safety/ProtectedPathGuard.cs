namespace ClearPulse.Core.Safety;

public interface IProtectedPathGuard
{
    bool IsPathProtectedForCleanup(string fullPath, IReadOnlyCollection<string>? userExclusions = null);
    bool IsPathProtectedForDirectDelete(string fullPath);
    bool IsRegistryPathProtected(string fullKeyPath, IReadOnlyCollection<string>? userExclusions = null);
    bool IsCriticalProcess(string processName);
}

public sealed class ProtectedPathGuard : IProtectedPathGuard
{
    private static readonly string[] CriticalSystemPrefixes = BuildCriticalSystemPrefixes();
    private static readonly string[] PersonalFolderPrefixes = BuildPersonalFolderPrefixes();
    private static readonly string[] ProtectedRegistryPrefixes =
    [
        @"HKLM\SYSTEM",
        @"HKEY_LOCAL_MACHINE\SYSTEM",
        @"HKLM\SAM",
        @"HKEY_LOCAL_MACHINE\SAM",
        @"HKLM\SECURITY",
        @"HKEY_LOCAL_MACHINE\SECURITY",
        @"HKLM\BCD",
        @"HKEY_LOCAL_MACHINE\BCD",
        @"HKLM\HARDWARE",
        @"HKEY_LOCAL_MACHINE\HARDWARE",
        @"HKLM\SOFTWARE\Microsoft\Windows Defender",
        @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing",
        @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon",
        @"HKLM\SOFTWARE\Classes\CLSID",
        @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"
    ];

    private static readonly HashSet<string> CriticalProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "services",
        "lsass", "lsm", "svchost", "winlogon", "dwm", "fontdrvhost", "sihost",
        "explorer", "MsMpEng", "NisSrv", "SecurityHealthService", "audiodg",
        "conhost", "ctfmon", "taskhostw", "RuntimeBroker", "SearchHost", "ShellExperienceHost"
    };

    public bool IsPathProtectedForCleanup(string fullPath, IReadOnlyCollection<string>? userExclusions = null)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return true;

        var normalized = NormalizePath(fullPath);

        if (IsRootDrive(normalized))
            return true;

        foreach (var prefix in CriticalSystemPrefixes)
        {
            if (IsSameOrChild(normalized, prefix))
                return true;
        }

        foreach (var personal in PersonalFolderPrefixes)
        {
            if (IsSameOrChild(normalized, personal))
                return true;
        }

        if (userExclusions is not null)
        {
            foreach (var exclusion in userExclusions)
            {
                if (string.IsNullOrWhiteSpace(exclusion))
                    continue;

                if (MatchesWildcardOrPrefix(normalized, exclusion))
                    return true;
            }
        }

        return false;
    }

    public bool IsPathProtectedForDirectDelete(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return true;

        var normalized = NormalizePath(fullPath);
        if (IsRootDrive(normalized))
            return true;

        foreach (var prefix in CriticalSystemPrefixes)
        {
            if (IsSameOrChild(normalized, prefix))
                return true;
        }

        return false;
    }

    public bool IsRegistryPathProtected(string fullKeyPath, IReadOnlyCollection<string>? userExclusions = null)
    {
        if (string.IsNullOrWhiteSpace(fullKeyPath))
            return true;

        var trimmed = fullKeyPath.Trim().TrimEnd('\\');

        foreach (var prefix in ProtectedRegistryPrefixes)
        {
            if (trimmed.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (userExclusions is not null)
        {
            foreach (var exclusion in userExclusions)
            {
                if (string.IsNullOrWhiteSpace(exclusion))
                    continue;

                var ex = exclusion.Trim().TrimEnd('\\');
                if (trimmed.Equals(ex, StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith(ex + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public bool IsCriticalProcess(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return true;

        var clean = Path.GetFileNameWithoutExtension(processName.Trim());
        return CriticalProcessNames.Contains(clean);
    }

    private static string[] BuildCriticalSystemPrefixes()
    {
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        var list = new List<string>();
        if (!string.IsNullOrEmpty(winDir))
        {
            list.Add(NormalizePath(Path.Combine(winDir, "System32")));
            list.Add(NormalizePath(Path.Combine(winDir, "SysWOW64")));
            list.Add(NormalizePath(Path.Combine(winDir, "WinSxS")));
            list.Add(NormalizePath(Path.Combine(winDir, "Boot")));
            list.Add(NormalizePath(Path.Combine(winDir, "Fonts")));
            list.Add(NormalizePath(Path.Combine(winDir, "servicing")));
        }

        if (!string.IsNullOrEmpty(progFiles))
            list.Add(NormalizePath(progFiles));
        if (!string.IsNullOrEmpty(progFilesX86))
            list.Add(NormalizePath(progFilesX86));

        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static string[] BuildPersonalFolderPrefixes()
    {
        var folders = new[]
        {
            Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.MyMusic
        };

        var list = folders
            .Select(Environment.GetFolderPath)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(NormalizePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        if (!string.IsNullOrWhiteSpace(oneDrive))
            list.Add(NormalizePath(oneDrive));

        return [.. list];
    }

    private static string NormalizePath(string path)
    {
        var trimmed = path.Trim();
        if (trimmed.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            trimmed = @"\\" + trimmed[8..];
        else if (trimmed.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[4..];

        try
        {
            return Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    private static bool IsRootDrive(string normalizedPath) =>
        normalizedPath.Length <= 3 && normalizedPath.EndsWith(':');

    private static bool IsSameOrChild(string path, string baseFolder) =>
        path.Equals(baseFolder, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(baseFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesWildcardOrPrefix(string normalizedPath, string pattern)
    {
        var trimmed = pattern.Trim().Replace('/', '\\');
        if (trimmed.Contains('*') || trimmed.Contains('?'))
        {
            var regexPattern = "^" + System.Text.RegularExpressions.Regex.Escape(trimmed)
                .Replace(@"\*", ".*")
                .Replace(@"\?", ".") + "$";
            return System.Text.RegularExpressions.Regex.IsMatch(
                normalizedPath,
                regexPattern,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        return IsSameOrChild(normalizedPath, NormalizePath(trimmed));
    }
}
