using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace LoRModManager;

internal static class Program
{
    private const int WmGetMinMaxInfo = 0x0024;
    private const int WmNcLButtonDown = 0x00A1;
    private const int HtCaption = 0x0002;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private static bool _hasUnsavedChanges;

    [STAThread]
    private static void Main()
    {
        RegisterSteamNativeResolver();
        var app = new Application();
        var view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(19, 19, 18) };
        var frame = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(46, 44, 39)),
            Padding = new Thickness(1),
            Child = view
        };
        var window = new Window
        {
            Title = "Library of Ruina · MOD 管理器",
            Icon = LoadEmbeddedIcon(),
            Width = 1280,
            Height = 840,
            MinWidth = 760,
            MinHeight = 560,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.CanResize,
            Background = new SolidColorBrush(Color.FromRgb(19, 19, 18)),
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = frame
        };

        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false
        });

        window.SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(window) is HwndSource source)
                source.AddHook(WndProc);
        };

        window.StateChanged += (_, _) =>
        {
            frame.Padding = window.WindowState == WindowState.Maximized ? new Thickness(0) : new Thickness(1);
            if (view.CoreWebView2 is { } core)
                core.PostWebMessageAsJson(JsonSerializer.Serialize(new { @event = "windowState", maximized = window.WindowState == WindowState.Maximized }));
        };

        window.Closing += (_, e) =>
        {
            if (!_hasUnsavedChanges) return;
            var answer = MessageBox.Show(
                window,
                "当前有尚未应用的 MOD 排序修改，直接退出将丢失这些改动。\n\n确定要退出吗？",
                "未应用的修改",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
                e.Cancel = true;
        };

        window.Loaded += async (_, _) =>
        {
            try { await Connect(window, view); }
            catch (Exception ex) { MessageBox.Show(window, ex.Message, "无法打开管理器"); window.Close(); }
        };
        window.Closed += (_, _) => view.Dispose();
        app.Run(window);
    }

    private static async Task Connect(Window window, WebView2 view)
    {
        const string origin = "https://lor-manager.local/";
        var library = new Library();
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        string webRoot = ExtractEmbeddedWebAssets();
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: AppPaths.WebViewDirectory);
        await view.EnsureCoreWebView2Async(environment);
        var core = view.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.SetVirtualHostNameToFolderMapping("lor-manager.local", webRoot, CoreWebView2HostResourceAccessKind.Deny);
        core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(origin, StringComparison.Ordinal);
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += async (_, e) =>
        {
            if (!e.Source.StartsWith(origin, StringComparison.Ordinal)) return;
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            var root = message.RootElement;
            int request = root.GetProperty("request").GetInt32();
            try
            {
                Scan? scan;
                string[]? results = null;
                switch (root.GetProperty("action").GetString())
                {
                    case "window":
                        string? op = root.GetProperty("op").GetString();
                        switch (op)
                        {
                            case "drag":
                                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                                if (hwnd != IntPtr.Zero)
                                {
                                    ReleaseCapture();
                                    SendMessage(hwnd, WmNcLButtonDown, new IntPtr(HtCaption), IntPtr.Zero);
                                }
                                break;
                            case "minimize":
                                window.WindowState = WindowState.Minimized;
                                break;
                            case "maximize":
                                window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                                break;
                            case "close":
                                window.Close();
                                break;
                        }
                        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { request, maximized = window.WindowState == WindowState.Maximized }, options));
                        return;
                    case "setDirty":
                        _hasUnsavedChanges = root.TryGetProperty("dirty", out var dirtyProp) && dirtyProp.GetBoolean();
                        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { request }, options));
                        return;
                    case "openPath":
                        string folder = root.GetProperty("path").GetString() ?? "";
                        if (!library.IsKnownModPath(folder) || !Directory.Exists(folder))
                            throw new DirectoryNotFoundException("目标 MOD 目录不存在或不在当前扫描列表中。");
                        var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                        psi.ArgumentList.Add(Path.GetFullPath(folder));
                        Process.Start(psi);
                        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { request }, options));
                        return;
                    case "openWorkshop":
                        string rawId = root.GetProperty("id").GetString() ?? "";
                        if (!ulong.TryParse(rawId, out ulong workshopId) || workshopId == 0)
                            throw new InvalidOperationException("无效的创意工坊 ID。");
                        try
                        {
                            Process.Start(new ProcessStartInfo($"steam://url/CommunityFilePage/{workshopId}") { UseShellExecute = true });
                        }
                        catch
                        {
                            Process.Start(new ProcessStartInfo($"https://steamcommunity.com/sharedfiles/filedetails/?id={workshopId}") { UseShellExecute = true });
                        }
                        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { request }, options));
                        return;
                    case "launch":
                        library.LaunchGame();
                        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { request }, options));
                        return;
                    case "scan":
                        scan = await Task.Run(library.Load);
                        break;
                    case "choose":
                        var dialog = new OpenFolderDialog { Title = "选择废墟图书馆安装目录" };
                        scan = null;
                        if (dialog.ShowDialog(window) == true)
                        {
                            library.SetGame(dialog.FolderName);
                            scan = await Task.Run(library.Load);
                        }
                        break;
                    case "cover":
                        string id = root.GetProperty("id").GetString()!;
                        bool thumbnail = root.TryGetProperty("thumbnail", out var size) && size.GetBoolean();
                        var cover = await Task.Run(() => library.Cover(id, thumbnail));
                        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { request, cover }, options));
                        return;
                    case "subscriptions":
                        var subscriptions = await Task.Run(() => library.Subscriptions(root.GetProperty("id").GetString()!));
                        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { request, subscriptions }, options));
                        return;
                    case "remove":
                        var targets = root.GetProperty("targets").Deserialize<RemovalTarget[]>(options)!;
                        results = await Task.Run(() => library.Remove(root.GetProperty("id").GetString()!, targets,
                            root.GetProperty("clearRecord").GetBoolean()));
                        scan = await Task.Run(library.Load);
                        break;
                    case "forget":
                        var forgetPaths = root.TryGetProperty("paths", out var pathsProp)
                            ? pathsProp.Deserialize<string[]>() ?? []
                            : [root.GetProperty("path").GetString()!];
                        await Task.Run(() => library.ForgetHistory(forgetPaths));
                        scan = await Task.Run(library.Load);
                        break;
                    case "apply":
                        var order = root.GetProperty("order").Deserialize<string[]>()!;
                        var enabled = root.GetProperty("enabled").Deserialize<string[]>()!;
                        await Task.Run(() => library.Save(order, enabled));
                        scan = await Task.Run(library.Load);
                        break;
                    default:
                        throw new InvalidOperationException("不支持的操作。");
                }
                core.PostWebMessageAsJson(JsonSerializer.Serialize(new { request, results, scan = scan is null ? null : scan with { Mods = scan.Mods.Select(mod => mod with { Cover = mod.Cover is null ? null : "" }).ToArray() } }, options));
            }
            catch (Exception ex)
            {
                core.PostWebMessageAsJson(JsonSerializer.Serialize(new { request, error = ex.Message }, options));
            }
        };
        core.Navigate(origin + "index.html");
    }

    private static System.Windows.Media.Imaging.BitmapFrame? LoadEmbeddedIcon()
    {
        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Assets/AppIcon.ico");
            if (stream is null) return null;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            ms.Position = 0;
            return System.Windows.Media.Imaging.BitmapFrame.Create(ms, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        }
        catch
        {
            return null;
        }
    }

    private static string ExtractEmbeddedWebAssets()
    {
        string targetRoot = Path.Combine(AppPaths.DataDirectory, "WebAssets");
        Directory.CreateDirectory(targetRoot);
        var assembly = Assembly.GetExecutingAssembly();
        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string resName in assembly.GetManifestResourceNames())
        {
            if (!resName.StartsWith("Web/", StringComparison.Ordinal)) continue;
            string relative = resName["Web/".Length..].Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrEmpty(relative)) continue;

            string destPath = Path.Combine(targetRoot, relative.Replace('/', Path.DirectorySeparatorChar));
            expected.Add(Path.GetFullPath(destPath));
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);

            using Stream src = assembly.GetManifestResourceStream(resName)!;
            if (File.Exists(destPath) && new FileInfo(destPath).Length == src.Length)
            {
                using var existing = File.OpenRead(destPath);
                if (StreamsEqual(src, existing)) continue;
                src.Position = 0;
            }
            using var dst = File.Create(destPath);
            src.CopyTo(dst);
        }

        // Remove stale hashed bundles left over from older versions.
        foreach (string file in Directory.EnumerateFiles(targetRoot, "*", SearchOption.AllDirectories))
        {
            if (!expected.Contains(Path.GetFullPath(file)))
            {
                try { File.Delete(file); } catch { }
            }
        }
        return targetRoot;
    }

    private static void RegisterSteamNativeResolver()
    {
        string nativeDir = Path.Combine(AppPaths.DataDirectory, "Native");
        string dllPath = Path.Combine(nativeDir, "steam_api64.dll");
        Directory.CreateDirectory(nativeDir);

        var assembly = Assembly.GetExecutingAssembly();
        using (Stream? src = assembly.GetManifestResourceStream("Native/steam_api64.dll"))
        {
            if (src is not null)
            {
                bool needsWrite = !File.Exists(dllPath) || new FileInfo(dllPath).Length != src.Length;
                if (needsWrite)
                {
                    using var dst = File.Create(dllPath);
                    src.CopyTo(dst);
                }
            }
        }

        NativeLibrary.SetDllImportResolver(typeof(Steamworks.SteamClient).Assembly, (name, _, _) =>
            name.Contains("steam_api", StringComparison.OrdinalIgnoreCase) && File.Exists(dllPath)
                ? NativeLibrary.Load(dllPath)
                : IntPtr.Zero);
    }

    private static bool StreamsEqual(Stream a, Stream b)
    {
        byte[] bufA = new byte[4096], bufB = new byte[4096];
        while (true)
        {
            int ra = a.Read(bufA), rb = b.Read(bufB);
            if (ra != rb) return false;
            if (ra == 0) return true;
            if (!bufA.AsSpan(0, ra).SequenceEqual(bufB.AsSpan(0, rb))) return false;
        }
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmGetMinMaxInfo)
        {
            IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            if (monitor != IntPtr.Zero)
            {
                var monitorInfo = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfo(monitor, ref monitorInfo))
                {
                    var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
                    var work = monitorInfo.rcWork;
                    var area = monitorInfo.rcMonitor;
                    mmi.ptMaxPosition.x = work.left - area.left;
                    mmi.ptMaxPosition.y = work.top - area.top;
                    mmi.ptMaxSize.x = work.right - work.left;
                    mmi.ptMaxSize.y = work.bottom - work.top;
                    Marshal.StructureToPtr(mmi, lParam, true);
                }
            }
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int x; public int y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int left; public int top; public int right; public int bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint ptReserved;
        public NativePoint ptMaxSize;
        public NativePoint ptMaxPosition;
        public NativePoint ptMinTrackSize;
        public NativePoint ptMaxTrackSize;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public int dwFlags;
    }
}
