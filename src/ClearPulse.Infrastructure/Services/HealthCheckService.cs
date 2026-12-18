using System.Diagnostics;
using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;

namespace ClearPulse.Infrastructure.Services;

public sealed class HealthCheckService : IHealthCheckService
{
    private readonly ICleanupService _cleanup;
    private readonly IStartupService _startup;
    private readonly ISettingsService _settings;
    private readonly ILocalizationService _loc;

    public HealthCheckService(
        ICleanupService cleanup,
        IStartupService startup,
        ISettingsService settings,
        ILocalizationService loc)
    {
        _cleanup = cleanup;
        _startup = startup;
        _settings = settings;
        _loc = loc;
    }

    public async Task<HealthCheckReport> RunScanAsync(
        IProgress<(int Step, int TotalSteps, string Status)>? progress = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        const int totalSteps = 4;

        // Step 1: Temporary files & dumps
        progress?.Report((1, totalSteps, _loc["Health.Step1"]));
        var tempResult = await _cleanup.AnalyzeAsync(["win_temp", "explorer_cache", "crash_dumps"], null, ct);

        // Step 2: Browser caches
        progress?.Report((2, totalSteps, _loc["Health.Step2"]));
        var browserResult = await _cleanup.AnalyzeAsync(["edge_cache", "chrome_cache", "firefox_cache"], null, ct);

        // Step 3: Startup items
        progress?.Report((3, totalSteps, _loc["Health.Step3"]));
        var startupEntries = await _startup.GetStartupEntriesAsync(ct);
        var enabledStartup = startupEntries.Where(s => s.IsEnabled).ToList();
        var highImpactCount = enabledStartup.Count(s => s.Impact == StartupImpact.High);

        // Step 4: Windows Update cache & system drive free space
        progress?.Report((4, totalSteps, _loc["Health.Step4"]));
        var wuDownloadDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SoftwareDistribution", "Download");
        long wuBytes = 0;
        if (Directory.Exists(wuDownloadDir))
        {
            wuBytes = await Task.Run(() =>
            {
                long sum = 0;
                try
                {
                    foreach (var f in Directory.EnumerateFiles(wuDownloadDir, "*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true }))
                    {
                        ct.ThrowIfCancellationRequested();
                        try { sum += new FileInfo(f).Length; } catch { }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                return sum;
            }, ct);
        }

        var lang = _loc.CurrentLanguageCode;

        var tempPillar = new HealthPillarResult
        {
            Id = "temp",
            TitleKey = "Health.Pillar.Temp",
            IssueCount = tempResult.TotalFiles,
            RecoverableBytes = tempResult.TotalBytes,
            Risk = RiskLevel.Safe,
            IsSelected = tempResult.TotalFiles > 0,
            SummaryText = _loc.Format("Health.Files", tempResult.TotalFiles, ByteSizeFormatter.Format(tempResult.TotalBytes, lang))
        };
        tempPillar.CleanableFiles.AddRange(tempResult.Categories.SelectMany(c => c.Files));
        foreach (var cat in tempResult.Categories.Where(c => c.FileCount > 0))
            tempPillar.DetailLines.Add(_loc.Format("Health.Category", _loc[cat.TitleKey], cat.FileCount, ByteSizeFormatter.Format(cat.TotalBytes, lang)));

        var browserPillar = new HealthPillarResult
        {
            Id = "browser",
            TitleKey = "Health.Pillar.Browser",
            IssueCount = browserResult.TotalFiles,
            RecoverableBytes = browserResult.TotalBytes,
            Risk = RiskLevel.Safe,
            IsSelected = browserResult.TotalFiles > 0,
            SummaryText = _loc.Format("Health.Files", browserResult.TotalFiles, ByteSizeFormatter.Format(browserResult.TotalBytes, lang))
        };
        browserPillar.CleanableFiles.AddRange(browserResult.Categories.SelectMany(c => c.Files));
        foreach (var cat in browserResult.Categories.Where(c => c.FileCount > 0))
            browserPillar.DetailLines.Add(_loc.Format("Health.Category", _loc[cat.TitleKey], cat.FileCount, ByteSizeFormatter.Format(cat.TotalBytes, lang)));

        var startupPillar = new HealthPillarResult
        {
            Id = "startup",
            TitleKey = "Health.Pillar.Startup",
            IssueCount = enabledStartup.Count,
            RecoverableBytes = 0,
            Risk = highImpactCount > 2 ? RiskLevel.Review : RiskLevel.Safe,
            IsSelected = false, // Startup changes are reviewed in Startup Manager, never auto-disabled
            SummaryText = _loc.Format("Health.StartupSummary", enabledStartup.Count, highImpactCount)
        };
        foreach (var item in enabledStartup.Take(15))
            startupPillar.DetailLines.Add($"{item.Name} [{item.Impact}] - {item.LocationLabel}");

        var maintPillar = new HealthPillarResult
        {
            Id = "maintenance",
            TitleKey = "Health.Pillar.Maintenance",
            IssueCount = wuBytes > 100 * 1024 * 1024 ? 1 : 0,
            RecoverableBytes = wuBytes,
            Risk = RiskLevel.Review,
            IsSelected = false,
            RequiresElevation = true,
            SummaryText = wuBytes > 0
                ? _loc.Format("Health.UpdateSize", ByteSizeFormatter.Format(wuBytes, lang))
                : _loc["Health.NoUpdates"]
        };
        if (wuBytes > 0)
            maintPillar.DetailLines.Add($"SoftwareDistribution\\Download: {ByteSizeFormatter.Format(wuBytes, lang)}");

        sw.Stop();
        _settings.Current.LastHealthCheckUtc = DateTime.UtcNow;
        await _settings.SaveAsync(CancellationToken.None);

        var pillars = new[] { tempPillar, browserPillar, startupPillar, maintPillar };
        return new HealthCheckReport(
            DateTime.UtcNow,
            pillars,
            tempPillar.RecoverableBytes + browserPillar.RecoverableBytes,
            tempPillar.IssueCount + browserPillar.IssueCount + startupPillar.IssueCount + maintPillar.IssueCount,
            enabledStartup.Count,
            sw.Elapsed);
    }
}
