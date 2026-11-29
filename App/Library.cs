using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;

namespace LoRModManager;

internal sealed record Mod(string Id, string Title, string Description, string[] Paths, string[] Sources, string? Cover, bool Enabled, int Copies);
internal sealed record Scan(string Game, string Settings, Mod[] Mods, string[] Errors, HistoryEntry[] History);

internal sealed partial class Library
{
    private const string AppId = "1256670";
    private static readonly string ConfigPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LoRModManager", "config.json");
    private static readonly string SettingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "AppData", "LocalLow", "Project Moon", "LibraryOfRuina", "ModSetting.save");
    private string? _game = LoadSavedGame() ?? FindGame();

    private static string? LoadSavedGame()
    {
        try
        {
            if (!File.Exists(ConfigPath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(ConfigPath));
            if (doc.RootElement.TryGetProperty("game", out var prop) && prop.GetString() is string saved && IsGame(saved))
                return Path.GetFullPath(saved);
        }
        catch { }
        return null;
    }

    private static void SaveGame(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
            string tmp = ConfigPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new { game = path }));
            File.Move(tmp, ConfigPath, overwrite: true);
        }
        catch { }
    }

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
        SaveGame(_game);
    }

    private volatile IReadOnlyDictionary<string, string[]> _covers = new Dictionary<string, string[]>(StringComparer.Ordinal);
    private volatile HashSet<string> _knownModPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(string Id, bool Thumbnail), string?> _coverCache = new();

    internal bool IsKnownModPath(string path) => _knownModPaths.Contains(Path.GetFullPath(path));

    internal string? Cover(string id, bool thumbnail)
    {
        return _coverCache.GetOrAdd((id, thumbnail), key => LoadCoverUncached(key.Id, key.Thumbnail));
    }

    private string? LoadCoverUncached(string id, bool thumbnail)
    {
        if (!_covers.TryGetValue(id, out var paths)) return null;
        foreach (string path in paths)
        {
            try
            {
                using var file = File.OpenRead(path);
                string? mime = DetectImage(file);
                if (thumbnail || mime is null)
                {
                    try { return MakePng(file, thumbnail); }
                    catch (Exception ex) when (ex is NotSupportedException or FormatException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException or IOException)
                    {
                        if (mime is null) continue;
                    }
                }

                file.Position = 0;
                using var output = new MemoryStream();
                file.CopyTo(output);
                return $"data:{mime};base64,{Convert.ToBase64String(output.ToArray())}";
            }
            catch (IOException) { }
        }
        return null;
    }

    private static string MakePng(Stream file, bool thumbnail)
    {
        file.Position = 0;
        var bitmap = new System.Windows.Media.Imaging.BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        if (thumbnail) bitmap.DecodePixelWidth = 72;
        bitmap.StreamSource = file;
        bitmap.EndInit();
        bitmap.Freeze();
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        return $"data:image/png;base64,{Convert.ToBase64String(output.ToArray())}";
    }

    private static string? DetectImage(Stream file)
    {
        Span<byte> prefix = stackalloc byte[16];
        var header = prefix[..file.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false)];
        if (header.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return "image/png";
        if (header.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF })) return "image/jpeg";
        if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8)) return "image/gif";
        if (header.StartsWith("BM"u8)) return "image/bmp";
        if (header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8)) return "image/webp";
        if (header.Length >= 12 && header[4..8].SequenceEqual("ftyp"u8) &&
            (header[8..12].SequenceEqual("avif"u8) || header[8..12].SequenceEqual("avis"u8))) return "image/avif";
        return null;
    }

    private static readonly string[] CoverExtensions = [".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".avif", ".ico", ".tif", ".tiff"];

    private static string[] FindCovers(string folder, string? preview)
    {
        var results = new List<string>();
        string? declaredName = null;
        if (!string.IsNullOrWhiteSpace(preview))
        {
            string declared = preview.Trim().Trim('"');
            string path = Path.GetFullPath(Path.Combine(folder, declared));
            declaredName = Path.GetFileName(path);
            if (File.Exists(path)) results.Add(path);
            string local = Path.Combine(folder, declaredName);
            if (File.Exists(local)) results.Add(local);
        }

        string[] names = ["preview", "cover", "thumbnail"];
        if (!string.IsNullOrEmpty(declaredName))
            names = [Path.GetFileNameWithoutExtension(declaredName), .. names];

        var images = Directory.EnumerateFiles(folder)
            .Where(path => CoverExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .OrderBy(path => Array.FindIndex(CoverExtensions, extension => extension.Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase)))
            .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (string name in names)
            results.AddRange(images.Where(path => CoverStem(path).Equals(CoverStem(name), StringComparison.OrdinalIgnoreCase)));
        return results.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string CoverStem(string path)
    {
        string name = Path.GetFileName(path);
        while (CoverExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase))
            name = Path.GetFileNameWithoutExtension(name);
        return name;
    }

    internal Scan Load()
    {
        var selection = ModSettings.Read(SettingsPath);
        if (_game is null) return new("", SettingsPath, [], [], []);
        string workshop = Path.GetFullPath(Path.Combine(_game, "..", "..", "workshop", "content", AppId));
        var found = new Dictionary<string, List<(string Path, string Source, string Title, string Description, string[] Covers)>>(StringComparer.Ordinal);
        var errors = new List<string>();
        foreach (var (root, isWorkshopRoot) in new[]
        {
            (Path.Combine(_game, "LibraryOfRuina_Data", "Mods"), false),
            (workshop, true)
        })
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
                    var covers = FindCovers(folder, metadata.Element("PreviewImage")?.Value);
                    string source = isWorkshopRoot && ParseWorkshopFolderId(folder) is not null ? "工坊" : "本地";
                    if (!found.TryGetValue(id, out var copies)) found[id] = copies = [];
                    copies.Add((folder, source, title, description, covers));
                }
                catch (Exception ex) when (ex is System.Xml.XmlException or IOException or InvalidDataException or ArgumentException)
                {
                    errors.Add($"{folder} · {ex.Message}");
                }
            }
        }

        var history = ReadHistory();
        var installed = found.SelectMany(group => group.Value.Select(copy =>
            new HistoryEntry(group.Key, copy.Title, copy.Path, copy.Source, WorkshopId(copy.Path, copy.Source), null, null)))
            .ToArray();
        ReconcileHistory(history, installed);
        var enabled = selection.Enabled.ToHashSet(StringComparer.Ordinal);
        var order = selection.Orders.Concat(selection.Enabled).Concat(found.Keys).Distinct(StringComparer.Ordinal);
        var mods = order.Select(id =>
        {
            if (!found.TryGetValue(id, out var copies))
                return new Mod(id, history.LastOrDefault(entry => entry.Id == id)?.Title ?? id, "", [], [], null, enabled.Contains(id), Math.Max(1, selection.Orders.Count(x => x == id)));
            var first = copies[0];
            return new Mod(id, first.Title, first.Description, copies.Select(x => x.Path).ToArray(),
                copies.Select(x => x.Source).ToArray(), first.Covers.FirstOrDefault(), enabled.Contains(id), copies.Count);
        }).ToArray();
        _covers = found.ToDictionary(entry => entry.Key, entry => entry.Value[0].Covers, StringComparer.Ordinal);
        _knownModPaths = found.Values.SelectMany(list => list.Select(copy => Path.GetFullPath(copy.Path))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _coverCache.Clear();
        return new(_game, SettingsPath, mods, errors.ToArray(), history.Where(entry => entry.MissingSince.HasValue).OrderByDescending(entry => entry.MissingSince).ToArray());
    }

    internal void Save(string[] order, string[] enabled)
    {
        if (_game is null) throw new InvalidOperationException("请先选择游戏目录。");
        if (Process.GetProcessesByName("LibraryOfRuina").Length > 0)
            throw new InvalidOperationException("请关闭游戏后再应用排序，游戏退出时可能覆盖设置。");
        var current = Load();
        if (order.Distinct(StringComparer.Ordinal).Count() != order.Length ||
            !order.ToHashSet(StringComparer.Ordinal).IsSubsetOf(current.Mods.Select(m => m.Id)) ||
            current.Mods.Any(m => m.Paths.Length > 0 && !order.Contains(m.Id, StringComparer.Ordinal)) ||
            !enabled.All(order.Contains))
            throw new InvalidOperationException("已安装列表发生变化，请刷新后再应用。");
        var counts = current.Mods.ToDictionary(m => m.Id, m => m.Copies);
        var selection = new Selection(order.SelectMany(id => Enumerable.Repeat(id, counts[id])).ToArray(), enabled);
        WriteSettings(selection);
    }

    private static void WriteSettings(Selection selection)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        if (File.Exists(SettingsPath))
        {
            try { File.Copy(SettingsPath, SettingsPath + ".bak", overwrite: true); }
            catch (IOException) { }
        }
        string pending = SettingsPath + ".tmp";
        File.WriteAllBytes(pending, ModSettings.Encode(selection));
        File.Move(pending, SettingsPath, overwrite: true);
    }

    internal void LaunchGame()
    {
        if (_game is null || !IsGame(_game))
            throw new InvalidOperationException("请先选择有效的《废墟图书馆》安装目录。");
        if (Process.GetProcessesByName("LibraryOfRuina").Length > 0)
            throw new InvalidOperationException("《废墟图书馆》已在运行中。");
        try
        {
            Process.Start(new ProcessStartInfo($"steam://run/{AppId}//-mod/") { UseShellExecute = true });
        }
        catch
        {
            var psi = new ProcessStartInfo(Path.Combine(_game, "LibraryOfRuina.exe"))
            {
                WorkingDirectory = _game,
                UseShellExecute = false
            };
            psi.ArgumentList.Add("-mod");
            Process.Start(psi);
        }
    }
}
