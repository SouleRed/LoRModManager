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
    private static string ConfigPath => AppPaths.ConfigPath;
    private static string SettingsPath => AppPaths.SettingsPath;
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

    private const int ThumbnailWidth = 128;
    private const int LargeImageFallbackWidth = 1024;
    private const long MaxRawCoverBytes = 16L * 1024 * 1024;

    private readonly record struct CoverCandidate(int Tier, string Path);

    private string? LoadCoverUncached(string id, bool thumbnail)
    {
        if (!_covers.TryGetValue(id, out var paths)) return null;
        foreach (string path in paths)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                string? mime = DetectImage(file);
                if (thumbnail || mime is null)
                {
                    try { return MakePng(file, thumbnail ? ThumbnailWidth : 0); }
                    catch (Exception ex) when (ex is NotSupportedException or FormatException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException or IOException)
                    {
                        if (mime is null) continue;
                    }
                }

                if (file.Length > MaxRawCoverBytes)
                {
                    try { return MakePng(file, thumbnail ? ThumbnailWidth : LargeImageFallbackWidth); }
                    catch (Exception ex) when (ex is NotSupportedException or FormatException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException or IOException)
                    {
                        continue;
                    }
                }

                file.Position = 0;
                using var output = new MemoryStream();
                file.CopyTo(output);
                return $"data:{mime};base64,{Convert.ToBase64String(output.ToArray())}";
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }

    private static string MakePng(Stream file, int decodeWidth)
    {
        file.Position = 0;
        var bitmap = new System.Windows.Media.Imaging.BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        if (decodeWidth > 0) bitmap.DecodePixelWidth = decodeWidth;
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
    private static readonly string[] StandardCoverStems = ["preview", "cover", "thumbnail", "thumb", "banner", "icon"];

    private static CoverCandidate[] FindCovers(string folder, string modId, string? preview)
    {
        string fullFolder = Path.GetFullPath(folder);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<CoverCandidate>();

        void Add(int tier, string path)
        {
            if (seen.Add(path)) results.Add(new CoverCandidate(tier, path));
        }

        var rootImages = EnumerateCoverImages(fullFolder);

        // Tier 1: exact standard cover stems in the MOD root directory
        foreach (string standard in StandardCoverStems)
        {
            foreach (var image in rootImages)
            {
                if (image.Stem.Equals(standard, StringComparison.OrdinalIgnoreCase))
                    Add(1, image.Path);
            }
        }

        // Tier 2: common variant stems (preview*, *preview, cover*, *cover, thumb*, workshop*) and MOD ID / folder name
        string folderName = Path.GetFileName(fullFolder);
        foreach (var image in rootImages)
        {
            if (IsCoverVariantStem(image.Stem))
                Add(2, image.Path);
        }
        foreach (string alias in new[] { modId, folderName })
        {
            if (string.IsNullOrWhiteSpace(alias)) continue;
            string aliasStem = CoverStem(alias);
            foreach (var image in rootImages)
            {
                if (image.Stem.Equals(aliasStem, StringComparison.OrdinalIgnoreCase))
                    Add(2, image.Path);
            }
        }

        // Tier 3: StageModInfo.xml <PreviewImage> as weak fallback, strictly confined within the MOD folder
        if (!string.IsNullOrWhiteSpace(preview))
        {
            try
            {
                string declared = preview.Trim().Trim('"');
                if (!declared.Contains("://", StringComparison.Ordinal))
                {
                    string candidate = Path.GetFullPath(Path.Combine(fullFolder, declared));
                    if (IsPathInsideFolder(fullFolder, candidate))
                    {
                        if (File.Exists(candidate))
                            Add(3, candidate);

                        string? candidateDir = Path.GetDirectoryName(candidate);
                        string candidateStem = CoverStem(candidate);
                        if (!string.IsNullOrEmpty(candidateDir) &&
                            !candidateDir.Equals(fullFolder, StringComparison.OrdinalIgnoreCase) &&
                            Directory.Exists(candidateDir) &&
                            !string.IsNullOrEmpty(candidateStem))
                        {
                            foreach (var image in EnumerateCoverImages(candidateDir))
                            {
                                if (image.Stem.Equals(candidateStem, StringComparison.OrdinalIgnoreCase))
                                    Add(3, image.Path);
                            }
                        }
                    }

                    string declaredName = Path.GetFileName(declared);
                    if (!string.IsNullOrEmpty(declaredName))
                    {
                        string local = Path.GetFullPath(Path.Combine(fullFolder, declaredName));
                        if (IsPathInsideFolder(fullFolder, local) && File.Exists(local))
                            Add(3, local);

                        string declaredStem = CoverStem(declaredName);
                        if (!string.IsNullOrEmpty(declaredStem))
                        {
                            foreach (var image in rootImages)
                            {
                                if (image.Stem.Equals(declaredStem, StringComparison.OrdinalIgnoreCase))
                                    Add(3, image.Path);
                            }
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
            {
                // Ignore malformed <PreviewImage> values; never fail MOD scanning for a cover path.
            }
        }

        // Tier 4: any remaining image in the MOD root directory
        foreach (var image in rootImages)
            Add(4, image.Path);

        return results.ToArray();
    }

    private static (string Path, string Stem)[] EnumerateCoverImages(string directory)
    {
        try
        {
            return Directory.EnumerateFiles(directory)
                .Where(path => CoverExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                .OrderBy(path => Array.FindIndex(CoverExtensions, extension => extension.Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase)))
                .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
                .Select(path => (Path: Path.GetFullPath(path), Stem: CoverStem(path)))
                .ToArray();
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    private static bool IsCoverVariantStem(string stem) =>
        stem.StartsWith("preview", StringComparison.OrdinalIgnoreCase) ||
        stem.EndsWith("preview", StringComparison.OrdinalIgnoreCase) ||
        stem.StartsWith("cover", StringComparison.OrdinalIgnoreCase) ||
        stem.EndsWith("cover", StringComparison.OrdinalIgnoreCase) ||
        stem.StartsWith("thumb", StringComparison.OrdinalIgnoreCase) ||
        stem.StartsWith("workshop", StringComparison.OrdinalIgnoreCase);

    private static bool IsPathInsideFolder(string fullFolder, string fullCandidate)
    {
        string prefix = fullFolder.EndsWith(Path.DirectorySeparatorChar)
            ? fullFolder
            : fullFolder + Path.DirectorySeparatorChar;
        return fullCandidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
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
        var found = new Dictionary<string, List<(string Path, string Source, string Title, string Description, CoverCandidate[] Covers)>>(StringComparer.Ordinal);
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
                    var covers = FindCovers(folder, id, metadata.Element("PreviewImage")?.Value);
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

        var mergedCovers = found.ToDictionary(
            entry => entry.Key,
            entry => entry.Value
                .SelectMany((copy, copyIndex) => copy.Covers.Select((candidate, itemIndex) => (candidate.Tier, CopyIndex: copyIndex, ItemIndex: itemIndex, candidate.Path)))
                .OrderBy(item => item.Tier)
                .ThenBy(item => item.CopyIndex)
                .ThenBy(item => item.ItemIndex)
                .Select(item => item.Path)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            StringComparer.Ordinal);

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
                copies.Select(x => x.Source).ToArray(), mergedCovers[id].FirstOrDefault(), enabled.Contains(id), copies.Count);
        }).ToArray();
        _covers = mergedCovers;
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
        var psi = new ProcessStartInfo(Path.Combine(_game, "LibraryOfRuina.exe"))
        {
            WorkingDirectory = _game,
            UseShellExecute = false
        };
        psi.ArgumentList.Add("-mod");
        psi.Environment["SteamAppId"] = AppId;
        psi.Environment["SteamGameId"] = AppId;
        Process.Start(psi);
    }
}
