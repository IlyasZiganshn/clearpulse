using ClearPulse.Core.Interfaces;

namespace ClearPulse.Tests;

// Environment variables are process-wide. All tests in this collection run sequentially.
[CollectionDefinition("Windows profile", DisableParallelization = true)]
public sealed class WindowsProfileCollection;

public abstract class IsolatedProfile : IDisposable
{
    private readonly Dictionary<string, string?> _previous = [];
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ClearPulseTest-");

    protected IsolatedProfile()
    {
        foreach (var key in new[] { "LOCALAPPDATA", "APPDATA", "TEMP", "TMP" })
        {
            _previous[key] = Environment.GetEnvironmentVariable(key);
            var folder = _root.CreateSubdirectory(key is "TEMP" or "TMP" ? "Temp" : key);
            Environment.SetEnvironmentVariable(key, folder.FullName);
        }
    }

    public void Dispose()
    {
        foreach (var (key, value) in _previous)
            Environment.SetEnvironmentVariable(key, value);
        _root.Delete(recursive: true);
        GC.SuppressFinalize(this);
    }

    protected sealed class StubElevation(bool isElevated) : IElevationService
    {
        public bool IsElevated => isElevated;
        public bool RestartElevated() => false;
    }
}
