using System.IO;
using System.Runtime.InteropServices;

namespace LoRModManager;

internal static class AppPaths
{
    private static readonly Guid LocalAppDataLowId = new("A520A1A4-1780-4FF6-BD18-167343C5AF16");

    internal static string GameDataDirectory { get; } = Path.Combine(
        GetLocalLowDirectory(),
        "Project Moon",
        "LibraryOfRuina");

    internal static string DataDirectory { get; } = Path.Combine(GameDataDirectory, "LoRModManager");
    internal static string SettingsPath => Path.Combine(GameDataDirectory, "ModSetting.save");
    internal static string ConfigPath => Path.Combine(DataDirectory, "config.json");
    internal static string HistoryDirectory => Path.Combine(DataDirectory, "History");
    internal static string WebViewDirectory => Path.Combine(DataDirectory, "WebView");

    private static string GetLocalLowDirectory()
    {
        if (SHGetKnownFolderPath(LocalAppDataLowId, 0, IntPtr.Zero, out IntPtr pathPtr) == 0 && pathPtr != IntPtr.Zero)
        {
            try
            {
                string? path = Marshal.PtrToStringUni(pathPtr);
                if (!string.IsNullOrWhiteSpace(path))
                    return path;
            }
            finally
            {
                Marshal.FreeCoTaskMem(pathPtr);
            }
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow");
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);
}
