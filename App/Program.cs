using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace LoRModManager;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var app = new Application();
        var view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(19, 18, 16) };
        var window = new Window
        {
            Title = "Library of Ruina · MOD 管理器",
            Width = 1220, Height = 800, MinWidth = 700, MinHeight = 500,
            Background = new SolidColorBrush(Color.FromRgb(19, 18, 16)),
            WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = view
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
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder:
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LoRModManager", "WebView"));
        await view.EnsureCoreWebView2Async(environment);
        var core = view.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.SetVirtualHostNameToFolderMapping("lor-manager.local", Path.Combine(AppContext.BaseDirectory, "Web"), CoreWebView2HostResourceAccessKind.Deny);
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
                switch (root.GetProperty("action").GetString())
                {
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
                        var cover = await Task.Run(() => library.Cover(id));
                        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { request, cover }, options));
                        return;
                    case "apply":
                        var order = root.GetProperty("order").Deserialize<string[]>()!;
                        var enabled = root.GetProperty("enabled").Deserialize<string[]>()!;
                        await Task.Run(() => library.Save(order, enabled));
                        scan = await Task.Run(library.Load);
                        break;
                    default:
                        throw new InvalidOperationException("不支持的操作。");
                }
                core.PostWebMessageAsJson(JsonSerializer.Serialize(new { request, scan = scan is null ? null : scan with { Mods = scan.Mods.Select(mod => mod with { Cover = mod.Cover is null ? null : "" }).ToArray() } }, options));
            }
            catch (Exception ex)
            {
                core.PostWebMessageAsJson(JsonSerializer.Serialize(new { request, error = ex.Message }, options));
            }
        };
        core.Navigate(origin + "index.html");
    }
}
