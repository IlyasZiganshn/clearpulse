using System.Runtime.InteropServices;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Safety;

namespace ClearPulse.Infrastructure.Services;

/// <summary>
/// Performs safe file deletions using the supported Vista+ IFileOperation COM interface
/// for Recycle Bin moves (never using deprecated SHFileOperation).
/// </summary>
public sealed class FileOperationService : IFileOperationService
{
    private readonly IProtectedPathGuard _guard;

    public FileOperationService(IProtectedPathGuard guard)
    {
        _guard = guard;
    }

    public bool MoveToRecycleBin(string path, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            error = "Empty path.";
            return false;
        }

        if (_guard.IsPathProtectedForDirectDelete(path))
        {
            error = $"Blocked protected system path: {path}";
            return false;
        }

        if (!File.Exists(path) && !Directory.Exists(path))
            return true;

        error = ShellIFileOperation.Recycle([path], new string?[1])[0];
        return error is null;
    }

    public IReadOnlyList<string?> MoveFilesToRecycleBin(IReadOnlyList<string> paths)
    {
        var errors = new string?[paths.Count];
        for (int i = 0; i < paths.Count; i++)
        {
            var path = paths[i];
            if (_guard.IsPathProtectedForDirectDelete(path))
                errors[i] = $"Blocked protected system path: {path}";
            else if (!File.Exists(path))
                errors[i] = "File is missing or inaccessible.";
        }
        return ShellIFileOperation.Recycle(paths, errors);
    }

    public bool DeletePermanent(string path, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            error = "Empty path.";
            return false;
        }

        if (_guard.IsPathProtectedForDirectDelete(path))
        {
            error = $"Blocked protected system path: {path}";
            return false;
        }

        try
        {
            if (File.Exists(path))
            {
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
                File.Delete(path);
                return true;
            }

            if (Directory.Exists(path))
            {
                ClearReadOnlyAttributes(path);
                Directory.Delete(path, recursive: true);
                return true;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = FormatError(ex);
            return false;
        }
    }

    private static string FormatError(Exception ex) =>
        ex.HResult != 0 ? $"{ex.Message} (0x{ex.HResult:X8})" : ex.Message;

    private static void ClearReadOnlyAttributes(string directoryPath)
    {
        try
        {
            var dirInfo = new DirectoryInfo(directoryPath);
            if ((dirInfo.Attributes & FileAttributes.ReadOnly) != 0)
                dirInfo.Attributes &= ~FileAttributes.ReadOnly;

            foreach (var entry in dirInfo.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
            {
                if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
                    entry.Attributes &= ~FileAttributes.ReadOnly;
            }
        }
        catch
        {
            // Let Directory.Delete report any remaining access error.
        }
    }

    private static class ShellIFileOperation
    {
        private static readonly Guid ClsidFileOperation = new("3ad05575-8857-4850-9277-11b85bdb8e09");
        private static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");

        private const uint FOF_SILENT = 0x0004;
        private const uint FOF_NOCONFIRMATION = 0x0010;
        private const uint FOF_ALLOWUNDO = 0x0040;
        private const uint FOF_NOERRORUI = 0x0400;
        private const uint FOFX_RECYCLEONDELETE = 0x00080000;

        public static string?[] Recycle(IReadOnlyList<string> paths, string?[] errors)
        {
            IFileOperation? fileOp = null;
            var queued = new List<int>(paths.Count);
            string? failure = null;
            try
            {
                var type = Type.GetTypeFromCLSID(ClsidFileOperation)
                           ?? throw new InvalidOperationException("IFileOperation CLSID unavailable.");
                fileOp = (IFileOperation)Activator.CreateInstance(type)!;
                fileOp.SetOperationFlags(FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI | FOFX_RECYCLEONDELETE);

                for (int i = 0; i < paths.Count; i++)
                {
                    if (errors[i] is not null) continue;
                    IShellItem? item = null;
                    try
                    {
                        var hr = SHCreateItemFromParsingName(paths[i], IntPtr.Zero, IidShellItem, out item);
                        if (hr != 0 || item is null)
                        {
                            errors[i] = $"SHCreateItemFromParsingName failed (0x{hr:X8}).";
                            continue;
                        }
                        fileOp.DeleteItem(item, IntPtr.Zero);
                        queued.Add(i);
                    }
                    catch (COMException ex)
                    {
                        errors[i] = FormatError(ex);
                    }
                    finally
                    {
                        if (item is not null) Marshal.ReleaseComObject(item);
                    }
                }
                if (queued.Count == 0) return errors;
                fileOp.PerformOperations();
                if (fileOp.GetAnyOperationsAborted())
                    failure = "Recycle Bin operation aborted.";
            }
            catch (Exception ex)
            {
                failure = FormatError(ex);
                for (int i = queued.Count == 0 ? 0 : queued[^1] + 1; i < paths.Count; i++)
                    errors[i] ??= failure;
            }
            finally
            {
                if (fileOp is not null) Marshal.FinalReleaseComObject(fileOp);
            }

            // Shell operations can partially succeed. Only count paths confirmed gone.
            foreach (var i in queued)
            {
                try
                {
                    // FileInfo returns -1 for a missing path, avoiding an exception per success.
                    if (new FileInfo(paths[i]).Attributes != (FileAttributes)(-1))
                        errors[i] = failure ?? "File was not moved to the Recycle Bin.";
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    errors[i] = FormatError(ex);
                }
            }
            return errors;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItem? ppv);

        [ComImport]
        [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid bhid, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }

        [ComImport]
        [Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOperation
        {
            uint Advise(IntPtr pfops);
            void Unadvise(uint dwCookie);
            void SetOperationFlags(uint dwOperationFlags);
            void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string pszMessage);
            void SetProgressDialog(IntPtr popd);
            void SetProperties(IntPtr pproparray);
            void SetOwnerWindow(IntPtr hwndOwner);
            void ApplyPropertiesToItem(IShellItem psiItem);
            void ApplyPropertiesToItems([MarshalAs(UnmanagedType.IUnknown)] object punkItems);
            void RenameItem(IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IntPtr pfopsItem);
            void RenameItems([MarshalAs(UnmanagedType.IUnknown)] object pUnkItems, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
            void MoveItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IntPtr pfopsItem);
            void MoveItems([MarshalAs(UnmanagedType.IUnknown)] object punkItems, IShellItem psiDestinationFolder);
            void CopyItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszCopyName, IntPtr pfopsItem);
            void CopyItems([MarshalAs(UnmanagedType.IUnknown)] object punkItems, IShellItem psiDestinationFolder);
            void DeleteItem(IShellItem psiItem, IntPtr pfopsItem);
            void DeleteItems([MarshalAs(UnmanagedType.IUnknown)] object punkItems);
            void NewItem(IShellItem psiDestinationFolder, uint dwFileAttributes, [MarshalAs(UnmanagedType.LPWStr)] string pszName, [MarshalAs(UnmanagedType.LPWStr)] string pszTemplateName, IntPtr pfopsItem);
            void PerformOperations();
            [return: MarshalAs(UnmanagedType.Bool)]
            bool GetAnyOperationsAborted();
        }
    }
}
