using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using Microsoft.Win32;

namespace ClearPulse.Infrastructure.Services;

public sealed class SystemInfoService : ISystemInfoService
{
    public async Task<SystemInfoSnapshot> GetSnapshotAsync(CancellationToken ct = default)
    {
        var cpuUsageTask = SampleCpuUsagePercentAsync(ct);
        var detailsTask = Task.Run(() => CollectDetails(ct), ct);

        await Task.WhenAll(cpuUsageTask, detailsTask);
        var d = detailsTask.Result;
        return d with { CpuUsagePercent = cpuUsageTask.Result };
    }

    public async Task<double> SampleCpuUsagePercentAsync(CancellationToken ct = default)
    {
        if (!GetSystemTimes(out var idle1, out var kernel1, out var user1))
            return 0;

        await Task.Delay(350, ct);

        if (!GetSystemTimes(out var idle2, out var kernel2, out var user2))
            return 0;

        var idleDiff = ToUInt64(idle2) - ToUInt64(idle1);
        var kernelDiff = ToUInt64(kernel2) - ToUInt64(kernel1);
        var userDiff = ToUInt64(user2) - ToUInt64(user1);
        var totalSys = kernelDiff + userDiff;
        if (totalSys == 0)
            return 0;

        var busy = totalSys - idleDiff;
        return Math.Clamp((double)busy / totalSys * 100.0, 0, 100);
    }

    private static SystemInfoSnapshot CollectDetails(CancellationToken ct)
    {
        var (edition, displayVer, build) = ReadWindowsVersion();
        var (totalRam, availRam) = ReadMemoryStatus();

        var cpuName = "Unknown Processor";
        var physCores = Environment.ProcessorCount;
        var logicalProcs = Environment.ProcessorCount;
        uint maxClock = 0;

        try
        {
            using var cpuSearcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor");
            foreach (ManagementObject obj in cpuSearcher.Get())
            {
                ct.ThrowIfCancellationRequested();
                cpuName = obj["Name"]?.ToString()?.Trim() ?? cpuName;
                physCores = Convert.ToInt32(obj["NumberOfCores"] ?? physCores);
                logicalProcs = Convert.ToInt32(obj["NumberOfLogicalProcessors"] ?? logicalProcs);
                maxClock = Convert.ToUInt32(obj["MaxClockSpeed"] ?? 0);
                break;
            }
        }
        catch { }

        var ramDetails = ReadRamModulesInfo();
        var (mbManuf, mbProd) = ReadBaseBoard();
        var (biosVendor, biosVer) = ReadBios();
        var gpus = ReadGpus(ct);
        var physDisks = ReadPhysicalDisks(ct);
        var drives = ReadDrives();
        var nics = ReadNetworkAdapters();

        return new SystemInfoSnapshot(
            Environment.MachineName,
            edition,
            displayVer,
            build,
            RuntimeInformation.OSArchitecture.ToString(),
            TimeSpan.FromMilliseconds(Environment.TickCount64),
            cpuName,
            physCores,
            logicalProcs,
            maxClock,
            0,
            totalRam,
            availRam,
            ramDetails,
            mbManuf,
            mbProd,
            biosVendor,
            biosVer,
            drives,
            gpus,
            physDisks,
            nics);
    }

    private static (string Edition, string DisplayVersion, string Build) ReadWindowsVersion()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", false);
            var product = key?.GetValue("ProductName")?.ToString() ?? "Windows";
            var currentBuild = key?.GetValue("CurrentBuildNumber")?.ToString()
                               ?? Environment.OSVersion.Version.Build.ToString();
            var ubr = key?.GetValue("UBR")?.ToString();
            var displayVersion = key?.GetValue("DisplayVersion")?.ToString()
                                 ?? key?.GetValue("ReleaseId")?.ToString()
                                 ?? string.Empty;

            if (int.TryParse(currentBuild, out var buildNum) && buildNum >= 22000 && product.Contains("Windows 10", StringComparison.OrdinalIgnoreCase))
                product = product.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);

            var fullBuild = string.IsNullOrEmpty(ubr) ? currentBuild : $"{currentBuild}.{ubr}";
            return (product, displayVersion, fullBuild);
        }
        catch
        {
            return ("Windows", string.Empty, Environment.OSVersion.Version.Build.ToString());
        }
    }

    private static (long Total, long Available) ReadMemoryStatus()
    {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref mem))
            return ((long)mem.ullTotalPhys, (long)mem.ullAvailPhys);

        return (0, 0);
    }

    private static string ReadRamModulesInfo()
    {
        try
        {
            var speeds = new List<string>();
            var count = 0;
            using var searcher = new ManagementObjectSearcher("SELECT Speed, ConfiguredClockSpeed, SMBIOSMemoryType FROM Win32_PhysicalMemory");
            foreach (ManagementObject obj in searcher.Get())
            {
                count++;
                var speed = obj["ConfiguredClockSpeed"] ?? obj["Speed"];
                if (speed is not null)
                    speeds.Add($"{speed} MT/s");
            }
            return count > 0
                ? $"{count} DIMM(s)" + (speeds.Count > 0 ? $" · {speeds[0]}" : string.Empty)
                : "Unavailable";
        }
        catch
        {
            return "Unavailable";
        }
    }

    private static (string Manufacturer, string Product) ReadBaseBoard()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Manufacturer, Product FROM Win32_BaseBoard");
            foreach (ManagementObject obj in searcher.Get())
                return (obj["Manufacturer"]?.ToString()?.Trim() ?? "Unknown", obj["Product"]?.ToString()?.Trim() ?? "Unknown");
        }
        catch { }
        return ("Unknown", "Unknown");
    }

    private static (string Vendor, string Version) ReadBios()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Manufacturer, SMBIOSBIOSVersion FROM Win32_BIOS");
            foreach (ManagementObject obj in searcher.Get())
                return (obj["Manufacturer"]?.ToString()?.Trim() ?? "Unknown", obj["SMBIOSBIOSVersion"]?.ToString()?.Trim() ?? "Unknown");
        }
        catch { }
        return ("Unknown", "Unknown");
    }

    private static List<GpuInfo> ReadGpus(CancellationToken ct)
    {
        var list = new List<GpuInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, DriverVersion, AdapterRAM FROM Win32_VideoController");
            foreach (ManagementObject obj in searcher.Get())
            {
                ct.ThrowIfCancellationRequested();
                var name = obj["Name"]?.ToString()?.Trim() ?? "Display Adapter";
                var drv = obj["DriverVersion"]?.ToString()?.Trim() ?? "Unknown";
                long ram = 0;
                if (obj["AdapterRAM"] is not null)
                    long.TryParse(obj["AdapterRAM"].ToString(), out ram);
                list.Add(new GpuInfo(name, drv, ram));
            }
        }
        catch { }
        return list;
    }

    private static List<PhysicalDiskInfo> ReadPhysicalDisks(CancellationToken ct)
    {
        var list = new List<PhysicalDiskInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Model, InterfaceType, MediaType, Size, Status FROM Win32_DiskDrive");
            foreach (ManagementObject obj in searcher.Get())
            {
                ct.ThrowIfCancellationRequested();
                long size = 0;
                if (obj["Size"] is not null)
                    long.TryParse(obj["Size"].ToString(), out size);
                list.Add(new PhysicalDiskInfo(
                    obj["Model"]?.ToString()?.Trim() ?? "Disk Drive",
                    obj["InterfaceType"]?.ToString()?.Trim() ?? "Unknown",
                    obj["MediaType"]?.ToString()?.Trim() ?? "Fixed",
                    size,
                    obj["Status"]?.ToString()?.Trim() ?? "OK"));
            }
        }
        catch { }
        return list;
    }

    private static List<DriveSummary> ReadDrives()
    {
        var sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        var list = new List<DriveSummary>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || d.DriveType is not (DriveType.Fixed or DriveType.Removable))
                    continue;
                list.Add(new DriveSummary(
                    d.Name,
                    d.VolumeLabel,
                    d.DriveFormat,
                    d.TotalSize,
                    d.AvailableFreeSpace,
                    d.Name.Equals(sysRoot, StringComparison.OrdinalIgnoreCase)));
            }
            catch { }
        }
        return list;
    }

    private static List<NetworkAdapterInfo> ReadNetworkAdapters()
    {
        var list = new List<NetworkAdapterInfo>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;

                var mac = string.Join("-", nic.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2")));
                list.Add(new NetworkAdapterInfo(
                    nic.Name,
                    nic.Description,
                    nic.OperationalStatus.ToString(),
                    string.IsNullOrEmpty(mac) ? "-" : mac,
                    nic.Speed > 0 ? nic.Speed / 1_000_000 : 0));
            }
        }
        catch { }
        return list;
    }

    private static ulong ToUInt64(FILETIME ft) => ((ulong)ft.dwHighDateTime << 32) | (uint)ft.dwLowDateTime;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}
