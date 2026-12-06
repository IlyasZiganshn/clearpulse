using System.Text.Json;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;

namespace ClearPulse.Infrastructure.Services;

public sealed class OperationHistoryService : IOperationHistoryService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _historyPath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string LogsDirectory { get; }

    public OperationHistoryService()
    {
        var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(localAppData))
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var baseDir = Path.Combine(localAppData, "ClearPulse");
        LogsDirectory = Path.Combine(baseDir, "Logs");
        Directory.CreateDirectory(baseDir);
        Directory.CreateDirectory(LogsDirectory);
        _historyPath = Path.Combine(baseDir, "history.json");
    }

    public async Task<IReadOnlyList<OperationLogEntry>> GetRecentAsync(int maxCount = 100, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var list = await ReadInternalAsync(ct);
            return list.OrderByDescending(x => x.TimestampUtc).Take(maxCount).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RecordAsync(OperationLogEntry entry, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var list = await ReadInternalAsync(ct);
            list.Insert(0, entry);
            if (list.Count > 500)
                list = list.Take(500).ToList();

            await using (var fs = File.Create(_historyPath))
            {
                await JsonSerializer.SerializeAsync(fs, list, JsonOptions, ct);
            }

            var logFile = Path.Combine(LogsDirectory, $"clearpulse-{DateTime.UtcNow:yyyy-MM-dd}.log");
            var line = $"[{entry.TimestampUtc:O}] [{(entry.Success ? "OK" : "ERR")}] [{entry.Module}] {entry.Action}: {entry.Summary} ({entry.BytesAffected} B){(string.IsNullOrWhiteSpace(entry.Details) ? "" : " | " + entry.Details)}{Environment.NewLine}";
            await File.AppendAllTextAsync(logFile, line, ct);
        }
        catch
        {
            // Logging failures must never crash user operations.
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ClearHistoryAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (File.Exists(_historyPath))
                File.Delete(_historyPath);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<OperationLogEntry>> ReadInternalAsync(CancellationToken ct)
    {
        if (!File.Exists(_historyPath))
            return [];

        try
        {
            await using var fs = File.OpenRead(_historyPath);
            return await JsonSerializer.DeserializeAsync<List<OperationLogEntry>>(fs, JsonOptions, ct) ?? [];
        }
        catch
        {
            return [];
        }
    }
}
