using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using Steamworks;
using Steamworks.Ugc;

namespace LoRModManager;

internal sealed record HistoryEntry(string Id, string Title, string Path, string Source, string? WorkshopId,
    DateTimeOffset? MissingSince, string? Outcome);
internal sealed record RemovalTarget(string Path, bool DeleteFiles, bool Unsubscribe);

internal sealed partial class Library
{
    private string HistoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LoRModManager", "History", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(_game!).ToUpperInvariant()))) + ".json");

    private List<HistoryEntry> ReadHistory() => File.Exists(HistoryPath)
        ? JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(HistoryPath)) ?? []
        : [];

    private void WriteHistory(List<HistoryEntry> history)
    {
        var path = HistoryPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(history));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    private static string? ParseWorkshopFolderId(string path)
    {
        string name = Path.GetFileName(path);
        return name.All(char.IsAsciiDigit) && ulong.TryParse(name, out ulong id) && id != 0 ? id.ToString() : null;
    }

    private static string? WorkshopId(string path, string source) =>
        source == "工坊" ? ParseWorkshopFolderId(path) : null;

    private void ReconcileHistory(List<HistoryEntry> history, HistoryEntry[] installed)
    {
        var entries = installed.ToDictionary(entry => entry.Path, StringComparer.OrdinalIgnoreCase);
        var updated = history.Select(old => entries.Remove(old.Path, out var current)
            ? current
            : old.MissingSince is null && !Directory.Exists(old.Path) && Directory.Exists(Path.GetDirectoryName(old.Path))
                ? old with { MissingSince = DateTimeOffset.Now, Outcome = "扫描时发现目录缺失" }
                : old).Concat(entries.Values).ToList();

        if (!history.SequenceEqual(updated)) WriteHistory(updated);
        history.Clear();
        history.AddRange(updated);
    }

    internal void ForgetHistory(string[] paths)
    {
        if (_game is null || paths.Length == 0) return;
        var targets = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        var history = ReadHistory();
        if (history.RemoveAll(item => item.MissingSince.HasValue && targets.Contains(item.Path)) > 0)
            WriteHistory(history);
    }

    private static void RequireClosedGame()
    {
        if (Process.GetProcessesByName("LibraryOfRuina").Length > 0)
            throw new InvalidOperationException("请关闭游戏后再移除 MOD 或清除游戏记录。");
    }

    private static readonly object SteamGate = new();

    private static T WithSteam<T>(Func<T> action)
    {
        lock (SteamGate)
        {
            SteamClient.Init(uint.Parse(AppId), true);
            try
            {
                if (!SteamClient.IsLoggedOn) throw new InvalidOperationException("请先打开并登录 Steam。");
                return action();
            }
            finally { SteamClient.Shutdown(); }
        }
    }

    internal Dictionary<string, bool> Subscriptions(string id)
    {
        var mod = Load().Mods.FirstOrDefault(mod => mod.Id == id) ?? throw new InvalidOperationException("找不到所选 MOD。");
        var workshop = mod.Paths.Zip(mod.Sources, (path, source) => (Path: path, Id: WorkshopId(path, source)))
            .Where(copy => copy.Id is not null).ToArray();
        return workshop.Length == 0 ? [] : WithSteam(() => workshop.ToDictionary(copy => copy.Path,
            copy => new Item(ulong.Parse(copy.Id!)).IsSubscribed, StringComparer.OrdinalIgnoreCase));
    }

    internal string[] Remove(string id, RemovalTarget[] targets, bool clearRecord)
    {
        RequireClosedGame();
        var mod = Load().Mods.FirstOrDefault(mod => mod.Id == id) ?? throw new InvalidOperationException("找不到所选 MOD。");
        var copies = mod.Paths.Zip(mod.Sources).ToDictionary(copy => copy.First, copy => copy.Second, StringComparer.OrdinalIgnoreCase);
        if (targets.Any(target => !copies.ContainsKey(target.Path)))
            throw new InvalidOperationException("所选目录已变化，请刷新后重试。");

        var result = new List<string>();
        var history = ReadHistory();
        foreach (var target in targets)
        {
            string path = mod.Paths.First(candidate => candidate.Equals(target.Path, StringComparison.OrdinalIgnoreCase));
            string? workshop = WorkshopId(path, copies[path]);
            if (target.Unsubscribe)
            {
                try
                {
                    if (workshop is null) throw new InvalidOperationException("此目录没有可确认的工坊 ID。");
                    bool success = WithSteam(() =>
                    {
                        var item = new Item(ulong.Parse(workshop));
                        return !item.IsSubscribed || item.Unsubscribe().WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
                    });
                    if (!success) throw new InvalidOperationException("Steam 未确认取消订阅。");
                    result.Add($"工坊 {workshop}：已取消订阅。");
                }
                catch (Exception ex)
                {
                    result.Add($"工坊 {workshop}：取消订阅未确认。{ex.Message}");
                    continue;
                }
            }
            if (target.DeleteFiles || target.Unsubscribe && !Directory.Exists(path))
            {
                try
                {
                    if (Directory.Exists(path))
                    {
                        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                            throw new IOException("请选择真实安装目录，此目录是链接。");
                        FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    }
                    if (Directory.Exists(path)) throw new IOException("安装目录仍然存在。");
                    int historyIndex = history.FindIndex(entry => entry.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
                    if (historyIndex >= 0)
                    {
                        history[historyIndex] = history[historyIndex] with { MissingSince = DateTimeOffset.Now, Outcome = "通过管理器移除" };
                    }
                    else
                    {
                        history.Add(new HistoryEntry(id, mod.Title, path, copies[path], workshop, DateTimeOffset.Now, "通过管理器移除"));
                    }
                    result.Add($"{path}：安装目录已移除。");
                }
                catch (Exception ex) { result.Add($"{path}：未移除。{ex.Message}"); }
            }
            else if (target.Unsubscribe)
                result.Add($"{path}：等待 Steam 清理本地文件。");
        }
        WriteHistory(history);
        if (clearRecord)
        {
            var current = ModSettings.Read(SettingsPath);
            WriteSettings(new Selection(current.Orders.Where(item => item != id).ToArray(),
                current.Enabled.Where(item => item != id).ToArray()));
            result.Add("游戏的排序和启停记录已清除。");
        }
        return result.ToArray();
    }
}
