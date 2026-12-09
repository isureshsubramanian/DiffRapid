using System;
using System.IO;
using System.Runtime.InteropServices;

namespace DiffRapid.Core.IO;

/// <summary>Creates a folder only its owner can enter, for temporary copies of files someone else may not read.</summary>
internal static class PrivateDirectory
{
    [DllImport("libc", SetLastError = true)]
    private static extern int chmod(string path, int mode);

    /// <summary>
    /// Creates the folder. On Windows a folder under the user's temporary folder is already private to that user; on
    /// Linux and macOS the shared temporary folder is not, so the folder is limited to its owner (mode 0700).
    /// </summary>
    internal static void Create(string path)
    {
        Directory.CreateDirectory(path);
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return;
        }

        try
        {
            chmod(path, Convert.ToInt32("700", 8));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // No libc to call: the folder keeps its default mode.
        }
    }
}
