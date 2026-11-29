using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;

namespace LoRModManager;

internal sealed record Mod(string Id, string Title, string Description, string[] Paths, string[] Sources, string? Cover, bool Enabled, int Copies);
internal sealed record Scan(string Game, string Settings, Mod[] Mods, string[] Errors);

internal sealed class Library
{
    private const string AppId = "1256670";
    private static readonly string SettingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "AppData", "LocalLow", "Project Moon", "LibraryOfRuina", "ModSetting.save");
    private string? _game = FindGame();

    private static string? FindGame()
    {
        const string uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + AppId;
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var key = hive.OpenSubKey(uninstall);
            if (key?.GetValue("InstallLocation") is string path && IsGame(path)) return path;
        }
        using var steamKey = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        if (steamKey?.GetValue("SteamPath") is not string steam) return null;
        string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        var roots = new List<string> { steam };
        if (File.Exists(vdf))
            roots.AddRange(Regex.Matches(File.ReadAllText(vdf), """(?m)^\s*"path"\s*"([^"]+)[\x22]""")
                .Select(match => match.Groups[1].Value.Replace(@"\\", @"\")));
        foreach (string root in roots)
        {
            string apps = Path.Combine(root, "steamapps");
            string manifest = Path.Combine(apps, $"appmanifest_{AppId}.acf");
            if (!File.Exists(manifest)) continue;
            var dir = Regex.Match(File.ReadAllText(manifest), """(?m)^\s*"installdir"\s*"([^"]+)[\x22]""");
            if (dir.Success && Path.Combine(apps, "common", dir.Groups[1].Value) is string path && IsGame(path)) return path;
        }
        return null;
    }

    private static bool IsGame(string path) => File.Exists(Path.Combine(path, "LibraryOfRuina.exe"));

    internal void SetGame(string path)
    {
        if (!IsGame(path)) throw new ArgumentException("请选择包含 LibraryOfRuina.exe 的目录。");
        _game = Path.GetFullPath(path);
    }

    private Dictionary<string, string?> _covers = new(StringComparer.Ordinal);

    internal string? Cover(string id)
    {
        if (!_covers.TryGetValue(id, out string? path) || path is null) return null;
        string? mime = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp", _ => null
        };
        return mime is null ? null : $"data:{mime};base64,{Convert.ToBase64String(File.ReadAllBytes(path))}";
    }

    internal Scan Load()
    {
        var selection = ModSettings.Read(SettingsPath);
        if (_game is null) return new("", SettingsPath, [], []);
        string workshop = Path.GetFullPath(Path.Combine(_game, "..", "..", "workshop", "content", AppId));
        var found = new Dictionary<string, List<(string Path, string Source, string Title, string Description, string? Cover)>>(StringComparer.Ordinal);
        var errors = new List<string>();
        foreach (var (root, source) in new[] { (Path.Combine(_game, "LibraryOfRuina_Data", "Mods"), "本地"), (workshop, "工坊") })
        {
            if (!Directory.Exists(root)) continue;
            foreach (string folder in Directory.EnumerateDirectories(root))
            {
                string manifest = Path.Combine(folder, "StageModInfo.xml");
                if (!File.Exists(manifest)) continue;
                try
                {
                    var metadata = XDocument.Load(manifest).Root?.Element("Workshop") ?? throw new InvalidDataException("缺少 Workshop 节点");
                    string id = metadata.Element("ID")?.Value ?? "";
                    if (id is "" or "-1") id = Path.GetFileName(folder);
                    string title = metadata.Element("Title")?.Value ?? id;
                    string description = metadata.Element("Description")?.Value ?? "";
                    string cover = Path.GetFullPath(Path.Combine(folder, metadata.Element("PreviewImage")?.Value ?? "preview.jpg"));
                    if (!File.Exists(cover)) cover = Path.Combine(folder, "preview.jpg");
                    if (!found.TryGetValue(id, out var copies)) found[id] = copies = [];
                    copies.Add((folder, source, title, description, File.Exists(cover) ? cover : null));
                }
                catch (Exception ex) when (ex is System.Xml.XmlException or IOException or InvalidDataException or ArgumentException)
                {
                    errors.Add($"{folder} · {ex.Message}");
                }
            }
        }

        var enabled = selection.Enabled.ToHashSet(StringComparer.Ordinal);
        var order = selection.Orders.Concat(selection.Enabled).Concat(found.Keys).Distinct(StringComparer.Ordinal);
        var mods = order.Select(id =>
        {
            if (!found.TryGetValue(id, out var copies))
                return new Mod(id, id, "", [], [], null, enabled.Contains(id), Math.Max(1, selection.Orders.Count(x => x == id)));
            var first = copies[0];
            return new Mod(id, first.Title, first.Description, copies.Select(x => x.Path).ToArray(),
                copies.Select(x => x.Source).ToArray(), first.Cover, enabled.Contains(id), copies.Count);
        }).ToArray();
        _covers = mods.ToDictionary(mod => mod.Id, mod => mod.Cover, StringComparer.Ordinal);
        return new(_game, SettingsPath, mods, errors.ToArray());
    }

    internal void Save(string[] order, string[] enabled)
    {
        if (_game is null) throw new InvalidOperationException("请先选择游戏目录。");
        if (Process.GetProcessesByName("LibraryOfRuina").Length > 0)
            throw new InvalidOperationException("请关闭游戏后再应用排序，游戏退出时可能覆盖设置。");
        var current = Load();
        if (order.Distinct(StringComparer.Ordinal).Count() != order.Length ||
            !order.ToHashSet(StringComparer.Ordinal).SetEquals(current.Mods.Select(m => m.Id)) ||
            !enabled.All(order.Contains))
            throw new InvalidOperationException("已安装列表发生变化，请刷新后再应用。");
        var counts = current.Mods.ToDictionary(m => m.Id, m => m.Copies);
        var selection = new Selection(order.SelectMany(id => Enumerable.Repeat(id, counts[id])).ToArray(), enabled);
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        string pending = SettingsPath + ".tmp";
        File.WriteAllBytes(pending, ModSettings.Encode(selection));
        File.Move(pending, SettingsPath, overwrite: true);
    }
}
