namespace CleanXWIN.Windows;

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CleanXWIN.Domain.Abstractions;

/// <summary>Recycle bin access through the documented shell API.</summary>
[SupportedOSPlatform("windows")]
public sealed class RecycleBinService : IRecycleBinService
{
    private const uint SherbNoConfirmation = 0x00000001;
    private const uint SherbNoProgressUi = 0x00000002;
    private const uint SherbNoSound = 0x00000004;

    /// <inheritdoc />
    public Task<RecycleBinInfo> QueryAsync(CancellationToken cancellationToken = default)
    {
        long totalBytes = 0;
        var totalItems = 0;
        var queried = false;

        foreach (var drive in EnumerateFixedDrives())
        {
            var info = new ShQueryRbInfo { cbSize = Marshal.SizeOf<ShQueryRbInfo>() };
            try
            {
                if (SHQueryRecycleBin(drive, ref info) == 0)
                {
                    totalBytes += info.i64Size;
                    totalItems += (int)Math.Min(int.MaxValue, info.i64NumItems);
                    queried = true;
                }
            }
            catch (DllNotFoundException)
            {
                return Task.FromResult(new RecycleBinInfo { Available = false });
            }
        }

        return Task.FromResult(new RecycleBinInfo { Available = queried, Bytes = totalBytes, ItemCount = totalItems });
    }

    /// <inheritdoc />
    public Task<bool> EmptyAsync(bool userConfirmed, CancellationToken cancellationToken = default)
    {
        if (!userConfirmed)
        {
            throw new InvalidOperationException("Emptying the Recycle Bin requires explicit confirmation.");
        }

        var anySucceeded = false;
        foreach (var drive in EnumerateFixedDrives())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var result = SHEmptyRecycleBin(IntPtr.Zero, drive, SherbNoConfirmation | SherbNoProgressUi | SherbNoSound);
                // S_FALSE (1) means the bin was already empty; both 0 and 1 are acceptable.
                if (result is 0 or 1)
                {
                    anySucceeded = true;
                }
            }
            catch (DllNotFoundException)
            {
                return Task.FromResult(false);
            }
        }

        return Task.FromResult(anySucceeded);
    }

    private static IEnumerable<string> EnumerateFixedDrives()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            string name;
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                {
                    continue;
                }

                name = drive.Name;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            yield return name;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShQueryRbInfo
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref ShQueryRbInfo pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);
}

/// <summary>Clipboard clearing through the documented Win32 clipboard API.</summary>
[SupportedOSPlatform("windows")]
public sealed class ClipboardService : IClipboardService
{
    /// <inheritdoc />
    public bool Clear()
    {
        try
        {
            if (!OpenClipboard(IntPtr.Zero))
            {
                return false;
            }

            try
            {
                return EmptyClipboard();
            }
            finally
            {
                CloseClipboard();
            }
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();
}
