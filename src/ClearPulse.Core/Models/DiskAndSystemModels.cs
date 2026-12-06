namespace ClearPulse.Core.Models;

public sealed class DiskNode
{
    public string Name { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public bool IsDirectory { get; init; }
    public long SizeBytes { get; set; }
    public int FileCount { get; set; }
    public int FolderCount { get; set; }
    public DateTime LastModifiedUtc { get; init; }
    public double PercentageOfParent { get; set; }
    public string Category { get; init; } = "Other";
    public List<DiskNode> Children { get; } = [];
}

public sealed record FileTypeDistributionItem(
    string CategoryKey,
    long SizeBytes,
    int FileCount,
    double Percentage,
    string ColorHex);

public sealed record DiskAnalysisResult(
    string RootPath,
    DiskNode RootNode,
    IReadOnlyList<DiskNode> LargestFiles,
    IReadOnlyList<FileTypeDistributionItem> Distribution,
    int TotalFiles,
    int SkippedFolders,
    TimeSpan Duration);

public sealed class DuplicateFileItem
{
    public string FullPath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string DirectoryPath { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DateTime LastModifiedUtc { get; init; }
    public bool IsReadOnly { get; init; }
    public bool IsSelected { get; set; } // Always false initially by policy!
}

public sealed class DuplicateGroup
{
    public string Sha256 { get; init; } = string.Empty;
    public long FileSizeBytes { get; init; }
    public List<DuplicateFileItem> Files { get; } = [];
    public long WastedBytes => Math.Max(0, Files.Count - 1) * FileSizeBytes;
}

public sealed record DuplicateScanResult(
    IReadOnlyList<DuplicateGroup> Groups,
    int TotalDuplicateFiles,
    long TotalWastedBytes,
    int ScannedFiles,
    TimeSpan Duration);

public sealed record DriveSummary(
    string Name,
    string VolumeLabel,
    string FileSystem,
    long TotalBytes,
    long FreeBytes,
    bool IsSystemDrive)
{
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double UsedPercentage => TotalBytes > 0 ? (double)UsedBytes / TotalBytes * 100.0 : 0;
}

public sealed record GpuInfo(string Name, string DriverVersion, long AdapterRamBytes);
public sealed record PhysicalDiskInfo(string Model, string InterfaceType, string MediaType, long SizeBytes, string Status);
public sealed record NetworkAdapterInfo(string Name, string Description, string Status, string MacAddress, long SpeedMbps);

public sealed record SystemInfoSnapshot(
    string HostName,
    string WindowsEdition,
    string WindowsDisplayVersion,
    string WindowsBuild,
    string Architecture,
    TimeSpan Uptime,
    string CpuName,
    int PhysicalCores,
    int LogicalProcessors,
    uint MaxClockMhz,
    double CpuUsagePercent,
    long TotalRamBytes,
    long AvailableRamBytes,
    string RamDetails,
    string MotherboardManufacturer,
    string MotherboardProduct,
    string BiosVendor,
    string BiosVersion,
    IReadOnlyList<DriveSummary> LogicalDrives,
    IReadOnlyList<GpuInfo> Gpus,
    IReadOnlyList<PhysicalDiskInfo> PhysicalDisks,
    IReadOnlyList<NetworkAdapterInfo> NetworkAdapters);
