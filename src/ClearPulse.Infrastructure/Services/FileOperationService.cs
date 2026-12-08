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

        try
        {
            return ShellIFileOperation.MoveToRecycleBin(path, out error);
        }
        catch (Exception ex)
        {
            error = FormatError(ex);
            return false;
        }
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

        public static bool MoveToRecycleBin(string path, out string? error)
        {
            error = null;
            var hrCreate = SHCreateItemFromParsingName(path, IntPtr.Zero, IidShellItem, out var shellItem);
            if (hrCreate != 0 || shellItem is null)
            {
                error = $"SHCreateItemFromParsingName failed (0x{hrCreate:X8}).";
                return false;
            }

            IFileOperation? fileOp = null;
            try
            {
                var type = Type.GetTypeFromCLSID(ClsidFileOperation)
                           ?? throw new InvalidOperationException("IFileOperation CLSID unavailable.");
                fileOp = (IFileOperation)Activator.CreateInstance(type)!;
                fileOp.SetOperationFlags(FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI | FOFX_RECYCLEONDELETE);
                fileOp.DeleteItem(shellItem, IntPtr.Zero);
                fileOp.PerformOperations();
                var aborted = fileOp.GetAnyOperationsAborted();
                if (aborted)
                {
                    error = "Recycle Bin operation aborted.";
                    return false;
                }
                return true;
            }
            catch (COMException comEx)
            {
                error = FormatError(comEx);
                return false;
            }
            finally
            {
                if (fileOp is not null && Marshal.IsComObject(fileOp))
                    Marshal.FinalReleaseComObject(fileOp);
                if (Marshal.IsComObject(shellItem))
                    Marshal.FinalReleaseComObject(shellItem);
            }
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
