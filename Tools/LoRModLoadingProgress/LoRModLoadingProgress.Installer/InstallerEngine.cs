using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LoRModLoadingProgress.Installer
{
    internal enum InstallerMode
    {
        Auto,
        BepInEx,
        Standalone
    }

    internal enum GameEnvironmentKind
    {
        None,
        BepInEx,
        Standalone,
        Unsupported
    }

    internal sealed class GameEnvironmentInfo
    {
        internal string GameDirectory;
        internal string DoorstopTarget;
        internal GameEnvironmentKind Kind;
        internal bool BepInExInstalled;
        internal bool HasBepInExPlugin;
        internal bool HasStandalonePlugin;
        internal string BepInExPluginVersion;
        internal string StandalonePluginVersion;

        internal bool HasAnyInstallation => HasBepInExPlugin || HasStandalonePlugin || Kind == GameEnvironmentKind.Standalone;

        internal string ActiveInstalledVersion
        {
            get
            {
                if (Kind == GameEnvironmentKind.BepInEx && !string.IsNullOrEmpty(BepInExPluginVersion))
                    return BepInExPluginVersion;
                if (Kind == GameEnvironmentKind.Standalone && !string.IsNullOrEmpty(StandalonePluginVersion))
                    return StandalonePluginVersion;
                return !string.IsNullOrEmpty(BepInExPluginVersion) ? BepInExPluginVersion : StandalonePluginVersion;
            }
        }
    }

    internal sealed class InstallResult
    {
        internal InstallerMode Mode;
        internal string GameDirectory;
        internal bool CleanedOtherMode;
        internal bool GeneratedBepInExConfig;
    }

    internal sealed class UninstallResult
    {
        internal bool RemovedBepInExPlugin;
        internal bool RemovedStandalonePlugin;
        internal bool RestoredBepInEx;
        internal bool ClearedUserCache;
    }

    internal static class InstallerEngine
    {
        private const string DefaultBepInExDoorstopConfig =
            "[General]\r\n" +
            "enabled = true\r\n" +
            "target_assembly=BepInEx\\core\\BepInEx.Preloader.dll\r\n" +
            "redirect_output_log = false\r\n" +
            "boot_config_override =\r\n" +
            "ignore_disable_switch = false\r\n\r\n" +
            "[UnityMono]\r\n" +
            "dll_search_path_override =\r\n" +
            "debug_enabled = false\r\n" +
            "debug_address = 127.0.0.1:10000\r\n" +
            "debug_suspend = false\r\n";

        private static readonly string[] BepInExFiles =
        {
            "LoRModLoadingProgress.Core.dll",
            "LoRModLoadingProgress.BepInEx.dll",
            "LoRModLoadingProgress.Overlay.exe",
            "LoRModLoadingProgress.Overlay.exe.config"
        };

        private static readonly string[] StandaloneFiles =
        {
            "LoRModLoadingProgress.Core.dll",
            "LoRModLoadingProgress.Doorstop.dll",
            "LoRModLoadingProgress.Overlay.exe",
            "LoRModLoadingProgress.Overlay.exe.config",
            "0Harmony.dll",
            "MonoMod.RuntimeDetour.dll",
            "MonoMod.Utils.dll",
            "Mono.Cecil.dll",
            "Mono.Cecil.Mdb.dll",
            "Mono.Cecil.Pdb.dll",
            "Mono.Cecil.Rocks.dll"
        };

        internal static bool IsGameDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                string fullPath = Path.GetFullPath(path.Trim().Trim('"'));
                return File.Exists(Path.Combine(fullPath, "LibraryOfRuina.exe")) &&
                    File.Exists(Path.Combine(fullPath, "LibraryOfRuina_Data", "Managed", "Assembly-CSharp.dll"));
            }
            catch { return false; }
        }

        internal static List<string> FindGameDirectories()
        {
            HashSet<string> steamRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddRegistryPath(steamRoots, Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath");
            AddRegistryPath(steamRoots, Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
            AddRegistryPath(steamRoots, Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath");
            AddSteamDefaultDirectory(steamRoots, Environment.SpecialFolder.ProgramFilesX86);
            AddSteamDefaultDirectory(steamRoots, Environment.SpecialFolder.ProgramFiles);

            HashSet<string> libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string steamRoot in steamRoots)
            {
                AddDirectory(libraries, steamRoot);
                string vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(vdf)) continue;
                foreach (string line in File.ReadLines(vdf))
                {
                    Match match = Regex.Match(line, "\"path\"\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);
                    if (match.Success) AddDirectory(libraries, match.Groups[1].Value.Replace(@"\\", @"\"));
                }
            }

            HashSet<string> games = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string library in libraries)
            {
                string game = Path.Combine(library, "steamapps", "common", "Library Of Ruina");
                if (IsGameDirectory(game)) games.Add(Path.GetFullPath(game));
            }
            return games.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        internal static GameEnvironmentInfo Inspect(string gameDirectory)
        {
            string game = Path.GetFullPath(gameDirectory.Trim().Trim('"'));
            if (!IsGameDirectory(game)) throw new DirectoryNotFoundException("所选目录不是《废墟图书馆》的游戏根目录。");

            string target = GetDoorstopTarget(Path.Combine(game, "doorstop_config.ini"));
            GameEnvironmentKind kind = string.IsNullOrEmpty(target) ? GameEnvironmentKind.None :
                IsBepInExTarget(target) ? GameEnvironmentKind.BepInEx :
                IsStandaloneTarget(target) ? GameEnvironmentKind.Standalone : GameEnvironmentKind.Unsupported;

            string bepInExDir = Path.Combine(game, "BepInEx", "plugins", "LoRModLoadingProgress");
            string standaloneDir = Path.Combine(game, "LoRModLoadingProgress");

            return new GameEnvironmentInfo
            {
                GameDirectory = game,
                DoorstopTarget = target,
                Kind = kind,
                BepInExInstalled = File.Exists(Path.Combine(game, "BepInEx", "core", "BepInEx.dll")),
                HasBepInExPlugin = Directory.Exists(bepInExDir) && File.Exists(Path.Combine(bepInExDir, "LoRModLoadingProgress.Core.dll")),
                HasStandalonePlugin = Directory.Exists(standaloneDir) && File.Exists(Path.Combine(standaloneDir, "LoRModLoadingProgress.Core.dll")),
                BepInExPluginVersion = ReadPluginVersion(Path.Combine(bepInExDir, "LoRModLoadingProgress.Core.dll")),
                StandalonePluginVersion = ReadPluginVersion(Path.Combine(standaloneDir, "LoRModLoadingProgress.Core.dll"))
            };
        }

        internal static InstallResult Install(string payloadRoot, string gameDirectory, InstallerMode requestedMode,
            Action<int, string> report)
        {
            EnsureComponentsClosed();
            GameEnvironmentInfo environment = Inspect(gameDirectory);
            if (environment.Kind == GameEnvironmentKind.Unsupported)
                throw new InvalidOperationException("检测到不受支持的 Doorstop 入口：" + environment.DoorstopTarget);

            InstallerMode mode = requestedMode;
            if (mode == InstallerMode.Auto)
            {
                mode = (environment.Kind == GameEnvironmentKind.BepInEx ||
                        (environment.Kind == GameEnvironmentKind.None && environment.BepInExInstalled))
                    ? InstallerMode.BepInEx
                    : InstallerMode.Standalone;
            }

            report?.Invoke(10, "正在校验安装载荷");
            bool cleanedOther = false;
            bool generatedBepInExConfig = false;

            if (mode == InstallerMode.BepInEx)
            {
                generatedBepInExConfig = InstallBepInEx(payloadRoot, environment, report);
                if (environment.HasStandalonePlugin)
                {
                    report?.Invoke(92, "正在清理旧版 Standalone 目录");
                    cleanedOther = DeletePluginDirectory(Path.Combine(environment.GameDirectory, "LoRModLoadingProgress"));
                }
            }
            else
            {
                InstallStandalone(payloadRoot, environment, report);
                if (environment.HasBepInExPlugin)
                {
                    report?.Invoke(92, "正在清理旧版 BepInEx 插件目录");
                    cleanedOther = DeletePluginDirectory(Path.Combine(environment.GameDirectory, "BepInEx", "plugins", "LoRModLoadingProgress"));
                }
            }

            report?.Invoke(100, "安装完成");
            return new InstallResult
            {
                Mode = mode,
                GameDirectory = environment.GameDirectory,
                CleanedOtherMode = cleanedOther,
                GeneratedBepInExConfig = generatedBepInExConfig
            };
        }

        internal static UninstallResult Uninstall(string gameDirectory, bool clearUserCache, Action<int, string> report)
        {
            EnsureComponentsClosed();
            GameEnvironmentInfo environment = Inspect(gameDirectory);
            string game = environment.GameDirectory;
            string config = Path.Combine(game, "doorstop_config.ini");
            bool restoredBepInEx = false;

            report?.Invoke(15, "正在停用加载入口");
            if (environment.Kind == GameEnvironmentKind.Standalone)
            {
                restoredBepInEx = environment.BepInExInstalled && TryRestoreBepInExConfig(config, game);
                if (!restoredBepInEx && File.Exists(config) && IsStandaloneTarget(GetDoorstopTarget(config)))
                    File.Delete(config);
            }

            report?.Invoke(45, "正在移除 BepInEx 插件");
            bool removedBepInEx = DeletePluginDirectory(
                Path.Combine(game, "BepInEx", "plugins", "LoRModLoadingProgress"));

            report?.Invoke(70, "正在移除 Standalone 组件");
            bool removedStandalone = DeletePluginDirectory(Path.Combine(game, "LoRModLoadingProgress"));

            bool clearedCache = false;
            if (clearUserCache)
            {
                report?.Invoke(88, "正在清理用户耗时与位置缓存");
                clearedCache = ClearUserCacheDirectory();
            }

            report?.Invoke(100, "卸载完成");
            return new UninstallResult
            {
                RemovedBepInExPlugin = removedBepInEx,
                RemovedStandalonePlugin = removedStandalone,
                RestoredBepInEx = restoredBepInEx,
                ClearedUserCache = clearedCache
            };
        }

        internal static string ResolveUserCacheDirectory()
        {
            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile))
                {
                    return Path.Combine(profile, "AppData", "LocalLow", "Project Moon", "LibraryOfRuina", "LoRModLoadingProgress");
                }
            }
            catch { }
            return null;
        }

        private static bool ClearUserCacheDirectory()
        {
            string dir = ResolveUserCacheDirectory();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            Directory.Delete(dir, true);
            return true;
        }

        private static bool InstallBepInEx(string payloadRoot, GameEnvironmentInfo environment, Action<int, string> report)
        {
            if (!environment.BepInExInstalled) throw new FileNotFoundException("所选游戏目录中没有安装 BepInEx。");
            string config = Path.Combine(environment.GameDirectory, "doorstop_config.ini");
            bool generatedConfig = false;

            if (environment.Kind != GameEnvironmentKind.BepInEx)
            {
                if (environment.Kind != GameEnvironmentKind.Standalone && environment.Kind != GameEnvironmentKind.None)
                    throw new InvalidOperationException("当前 Doorstop 环境无法切换到 BepInEx。");
                report?.Invoke(24, "正在恢复 BepInEx 入口");
                if (!TryRestoreBepInExConfig(config, environment.GameDirectory))
                {
                    File.WriteAllText(config, DefaultBepInExDoorstopConfig, new UTF8Encoding(false));
                    generatedConfig = true;
                }
            }

            report?.Invoke(50, "正在复制并校验 BepInEx 插件");
            CopyVerifiedFiles(Path.Combine(payloadRoot, "BepInEx"),
                Path.Combine(environment.GameDirectory, "BepInEx", "plugins", "LoRModLoadingProgress"), BepInExFiles);
            report?.Invoke(86, "BepInEx 插件校验通过");
            return generatedConfig;
        }

        private static void InstallStandalone(string payloadRoot, GameEnvironmentInfo environment, Action<int, string> report)
        {
            string game = environment.GameDirectory;
            string config = Path.Combine(game, "doorstop_config.ini");
            if (environment.Kind == GameEnvironmentKind.BepInEx)
            {
                report?.Invoke(20, "正在备份 BepInEx 入口配置");
                BackupBepInExConfig(config, game);
            }

            string standaloneRoot = Path.Combine(payloadRoot, "Standalone");
            report?.Invoke(40, "正在复制并校验 Standalone 组件");
            CopyVerifiedFiles(Path.Combine(standaloneRoot, "LoRModLoadingProgress"),
                Path.Combine(game, "LoRModLoadingProgress"), StandaloneFiles);

            string proxy = Path.Combine(game, "winhttp.dll");
            if (!File.Exists(proxy))
            {
                string bundledProxy = Path.Combine(standaloneRoot, "winhttp.dll");
                if (!File.Exists(bundledProxy)) throw new FileNotFoundException("安装载荷中没有 Unity Doorstop winhttp.dll。", bundledProxy);
                File.Copy(bundledProxy, proxy, false);
            }

            report?.Invoke(76, "正在启用 Standalone 入口");
            string template = Path.Combine(standaloneRoot, "doorstop_config.ini.example");
            if (!File.Exists(template)) throw new FileNotFoundException("Standalone Doorstop 配置缺失。", template);
            File.Copy(template, config, true);
            VerifyFile(template, config);

            string marker = Path.Combine(standaloneRoot, ".doorstop_version");
            if (File.Exists(marker)) File.Copy(marker, Path.Combine(game, ".doorstop_version"), true);
            report?.Invoke(88, "Standalone 组件校验通过");
        }

        private static string ReadPluginVersion(string dllPath)
        {
            try
            {
                if (!File.Exists(dllPath)) return null;
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(dllPath);
                if (!string.IsNullOrWhiteSpace(info.FileVersion))
                {
                    if (Version.TryParse(info.FileVersion, out Version v)) return v.ToString(3);
                    return info.FileVersion.Trim();
                }
            }
            catch { }
            return null;
        }

        private static void CopyVerifiedFiles(string source, string destination, IEnumerable<string> files)
        {
            Directory.CreateDirectory(destination);
            foreach (string file in files)
            {
                string sourcePath = Path.Combine(source, file);
                string destinationPath = Path.Combine(destination, file);
                if (!File.Exists(sourcePath)) throw new FileNotFoundException("安装器载荷不完整。", sourcePath);
                File.Copy(sourcePath, destinationPath, true);
                VerifyFile(sourcePath, destinationPath);
            }
        }

        private static void VerifyFile(string source, string destination)
        {
            if (!File.Exists(destination) || !HashFile(source).SequenceEqual(HashFile(destination)))
                throw new IOException("安装文件校验失败：" + destination);
        }

        private static byte[] HashFile(string path)
        {
            using (SHA256 sha256 = SHA256.Create())
            using (FileStream stream = File.OpenRead(path)) return sha256.ComputeHash(stream);
        }

        private static void BackupBepInExConfig(string config, string game)
        {
            if (!File.Exists(config)) return;
            string backup = Path.Combine(game, "doorstop_config.BepInEx.backup.ini");
            if (File.Exists(backup))
            {
                if (HashFile(config).SequenceEqual(HashFile(backup))) return;
                backup = Path.Combine(game, "doorstop_config.BepInEx.backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".ini");
            }
            File.Copy(config, backup, false);
        }

        private static bool TryRestoreBepInExConfig(string config, string game)
        {
            string[] backups = Directory.GetFiles(game, "doorstop_config.BepInEx.backup*.ini", SearchOption.TopDirectoryOnly);
            foreach (string backup in backups.OrderByDescending(File.GetLastWriteTimeUtc))
            {
                if (!IsBepInExTarget(GetDoorstopTarget(backup))) continue;
                File.Copy(backup, config, true);
                VerifyFile(backup, config);
                return true;
            }
            return false;
        }

        private static bool DeletePluginDirectory(string path)
        {
            if (!Directory.Exists(path)) return false;
            Directory.Delete(path, true);
            if (Directory.Exists(path)) throw new IOException("无法删除插件目录：" + path);
            return true;
        }

        private static string GetDoorstopTarget(string config)
        {
            if (!File.Exists(config)) return null;
            Match match = Regex.Match(File.ReadAllText(config), @"(?m)^\s*target_assembly\s*=\s*([^\r\n#]+)");
            return match.Success ? match.Groups[1].Value.Trim().Trim('"') : null;
        }

        private static bool IsBepInExTarget(string target)
        {
            return !string.IsNullOrEmpty(target) && Regex.IsMatch(target,
                @"BepInEx[\\/]core[\\/]BepInEx\.Preloader\.dll$", RegexOptions.IgnoreCase);
        }

        private static bool IsStandaloneTarget(string target)
        {
            return !string.IsNullOrEmpty(target) && Regex.IsMatch(target,
                @"^LoRModLoadingProgress[\\/]LoRModLoadingProgress\.Doorstop\.dll$", RegexOptions.IgnoreCase);
        }

        private static void EnsureComponentsClosed()
        {
            Process[] gameProcesses = Process.GetProcessesByName("LibraryOfRuina");
            Process[] overlayProcesses = Process.GetProcessesByName("LoRModLoadingProgress.Overlay");
            try
            {
                if (gameProcesses.Length > 0 || overlayProcesses.Length > 0)
                    throw new InvalidOperationException("游戏或加载进度窗口正在运行，请关闭后重试。");
            }
            finally
            {
                foreach (Process process in gameProcesses) process.Dispose();
                foreach (Process process in overlayProcesses) process.Dispose();
            }
        }

        private static void AddRegistryPath(HashSet<string> roots, RegistryKey root, string keyPath, string valueName)
        {
            try
            {
                using (RegistryKey key = root.OpenSubKey(keyPath))
                    AddDirectory(roots, key?.GetValue(valueName) as string);
            }
            catch { }
        }

        private static void AddDirectory(HashSet<string> paths, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                string fullPath = Path.GetFullPath(path);
                if (Directory.Exists(fullPath)) paths.Add(fullPath);
            }
            catch { }
        }

        private static void AddSteamDefaultDirectory(HashSet<string> paths, Environment.SpecialFolder folder)
        {
            string baseDirectory = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(baseDirectory)) AddDirectory(paths, Path.Combine(baseDirectory, "Steam"));
        }
    }
}
