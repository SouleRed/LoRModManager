using Mod;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Threading;
using Debug = UnityEngine.Debug;

namespace LoRModLoadingProgress
{
    internal enum LoadingStageKind
    {
        Data,
        Artwork,
        Skin,
        Assembly
    }

    internal static class ProgressReporter
    {
        private const double MaxBeforeDone = 0.98d;

        private sealed class ModDirEntry
        {
            internal readonly string DirPrefix;
            internal readonly string ModId;
            internal readonly string ModName;
            internal readonly int Slot;

            internal ModDirEntry(string dirPrefix, string modId, string modName, int slot)
            {
                DirPrefix = dirPrefix;
                ModId = modId;
                ModName = modName;
                Slot = slot;
            }
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<Assembly, string> AssemblyModNames = new Dictionary<Assembly, string>();
        private static readonly Dictionary<Assembly, string> AssemblyModIds = new Dictionary<Assembly, string>();
        private static readonly Dictionary<string, string> ModIdToName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, int> ModIdToSlot = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<ModDirEntry> ModDirEntries = new List<ModDirEntry>();
        private static string _activeRegModId = string.Empty;
        private static string _activeRegModName = string.Empty;

        private static BlockingCollection<string> _messages;
        private static TimingStore _timingStore;
        private static Stopwatch _sessionWatch;
        private static Stopwatch _itemWatch;
        private static bool _active;
        private static int _seq;
        private static int _maxPublishedProgress;
        private static string _phase = "READ";
        private static double _readingShare = 0.35d;

        // Read phase tracking
        private static int _modCount;
        private static int _completedMods;
        private static int _currentModSlot = -1;
        private static double _totalReadWeight;
        private static double _completedReadWeight;
        private static double _currentModWeight;
        private static bool _hasCurrentMod;
        private static int _dataExpected;
        private static int _dataCompleted;
        private static int _assemblyExpected;
        private static int _assemblyCompleted;
        private static bool _artworkCompleted;
        private static bool _skinCompleted;
        private static bool _assemblyStageCompleted;

        // Init phase tracking
        private static int _initializerCount;
        private static int _initializerCompleted;
        private static double _totalInitWeight;
        private static double _completedInitWeight;
        private static string _currentInitKey = string.Empty;

        // Current status & diagnostics
        private static string _modId = string.Empty;
        private static string _modName = string.Empty;
        private static string _stage = string.Empty;
        private static string _detail = string.Empty;
        private static int _errorCount;
        private static int _warnCount;
        private static string _lastLogKey = string.Empty;
        private static long _lastLogTimeMs = -1000L;

        internal static void Start(IList<ModContentInfo> targets)
        {
            lock (Sync)
            {
                if (_active) return;
                BlockingCollection<string> messages = null;
                NamedPipeServerStream pipe = null;
                try
                {
                    _timingStore = new TimingStore();
                    _sessionWatch = Stopwatch.StartNew();
                    _itemWatch = new Stopwatch();
                    _seq = 0;
                    _maxPublishedProgress = 0;
                    _phase = "READ";
                    _errorCount = 0;
                    _warnCount = 0;
                    _lastLogKey = string.Empty;
                    _lastLogTimeMs = -1000L;

                    AssemblyModNames.Clear();
                    AssemblyModIds.Clear();
                    ModIdToName.Clear();
                    ModIdToSlot.Clear();
                    ModDirEntries.Clear();
                    _activeRegModId = string.Empty;
                    _activeRegModName = string.Empty;

                    List<string> uniqueIds = CollectUniqueMods(targets);
                    _modCount = uniqueIds.Count;
                    _completedMods = 0;
                    _currentModSlot = -1;
                    _completedReadWeight = 0d;
                    _totalReadWeight = 0d;
                    for (int i = 0; i < uniqueIds.Count; i++)
                    {
                        _totalReadWeight += _timingStore.GetModReadWeight(uniqueIds[i]);
                    }
                    if (_totalReadWeight <= 0d) _totalReadWeight = 1d;

                    _readingShare = _timingStore.EstimateReadingShare(uniqueIds);
                    _hasCurrentMod = false;
                    ResetCurrentMod();

                    _initializerCount = 0;
                    _initializerCompleted = 0;
                    _totalInitWeight = 1d;
                    _completedInitWeight = 0d;
                    _currentInitKey = string.Empty;

                    _modId = string.Empty;
                    _modName = "准备加载 MOD";
                    _stage = "正在扫描加载队列";
                    _detail = _modCount > 0 ? (_modCount + " 个已启用 MOD") : string.Empty;

                    string directory = Path.GetDirectoryName(typeof(ProgressReporter).Assembly.Location);
                    string overlayPath = Path.Combine(directory, "LoRModLoadingProgress.Overlay.exe");
                    if (!File.Exists(overlayPath))
                    {
                        Debug.LogError("[LoRModLoadingProgress] Overlay executable not found: " + overlayPath);
                        return;
                    }

                    int processId;
                    using (Process current = Process.GetCurrentProcess()) processId = current.Id;
                    string pipeName = "LoRModLoadingProgress_" + processId + "_" + Guid.NewGuid().ToString("N");
                    messages = new BlockingCollection<string>();
                    pipe = new NamedPipeServerStream(pipeName, PipeDirection.Out, 1, PipeTransmissionMode.Byte,
                        PipeOptions.None, 16384, 16384);
                    _messages = messages;
                    _active = true;

                    new Thread(() => WriteMessages(pipe, messages))
                    {
                        IsBackground = true,
                        Name = "LoR loading progress pipe"
                    }.Start();

                    using (Process overlay = Process.Start(new ProcessStartInfo
                    {
                        FileName = overlayPath,
                        Arguments = "--pipe \"" + pipeName + "\" --pid " + processId,
                        UseShellExecute = false,
                        WorkingDirectory = directory
                    }))
                    {
                        if (overlay == null) throw new InvalidOperationException("Overlay process was not created.");
                    }

                    PublishProgress("start");
                }
                catch (Exception ex)
                {
                    _active = false;
                    _messages = null;
                    try { messages?.CompleteAdding(); } catch { }
                    try { pipe?.Dispose(); } catch { }
                    Debug.LogError("[LoRModLoadingProgress] Failed to start progress session: " + ex);
                }
            }
        }

        internal static void BeginMod(ModContentInfo mod)
        {
            if (!_active || mod == null) return;
            ResetCurrentMod();
            _hasCurrentMod = true;
            _itemWatch.Restart();

            _modId = mod.invInfo?.workshopInfo?.uniqueId ?? string.Empty;
            _modName = GetTitle(mod);
            if (!string.IsNullOrEmpty(_modId)) ModIdToName[_modId] = _modName;
            _currentModSlot = ResolveSlot(_modId, _completedMods);

            _currentModWeight = _timingStore != null ? _timingStore.GetModReadWeight(_modId) : TimingStore.DefaultModReadMs;
            _dataExpected = ModContentStageProgressPatch.CountExpectedDataStages(mod);
            _assemblyExpected = CountAssemblies(mod);
            _stage = "读取 MOD 内容";
            _detail = _modId;
            PublishProgress("progress");
        }

        internal static void CompleteMod(Exception exception)
        {
            if (!_active) return;
            long durationMs = _itemWatch != null ? _itemWatch.ElapsedMilliseconds : 0L;
            string finishedId = _modId;
            string finishedName = _modName;
            int finishedSlot = _currentModSlot;

            if (exception == null)
            {
                _completedMods = Math.Min(_modCount, _completedMods + 1);
                _completedReadWeight += _currentModWeight;
                _timingStore?.RecordModRead(finishedId, durationMs);
                ResetCurrentMod();
                _hasCurrentMod = false;

                PublishItemDone("READ", finishedSlot, finishedId, finishedName, string.Empty, durationMs, false);
                PublishProgress("progress");
                return;
            }

            PublishItemDone("READ", finishedSlot, finishedId, finishedName, exception.Message, durationMs, true);
            EmitDeduplicatedLog(false, finishedSlot, finishedId, finishedName, "MOD 内容加载失败: " + exception.Message);
        }

        internal static void BeginStage(ModContentInfo mod, string displayName, string detail)
        {
            if (!_active) return;
            if (mod != null)
            {
                _modId = mod.invInfo?.workshopInfo?.uniqueId ?? _modId;
                _modName = GetTitle(mod);
                _currentModSlot = ResolveSlot(_modId, _currentModSlot);
            }
            _stage = displayName ?? string.Empty;
            _detail = detail ?? string.Empty;
            PublishProgress("progress");
        }

        internal static void CompleteStage(LoadingStageKind kind, Exception exception)
        {
            if (!_active) return;
            switch (kind)
            {
                case LoadingStageKind.Data:
                    _dataCompleted = Math.Min(_dataExpected, _dataCompleted + 1);
                    break;
                case LoadingStageKind.Artwork:
                    _artworkCompleted = true;
                    break;
                case LoadingStageKind.Skin:
                    _skinCompleted = true;
                    break;
                case LoadingStageKind.Assembly:
                    _assemblyStageCompleted = true;
                    break;
            }

            if (exception != null)
            {
                EmitDeduplicatedLog(false, _currentModSlot, _modId, _modName, _stage + " 失败: " + exception.Message);
            }
            PublishProgress("progress");
        }

        internal static void ReportAssemblyScan(string uid, string[] filenames)
        {
            if (!_active || _phase != "READ") return;
            _assemblyExpected = filenames?.Length ?? 0;
            _assemblyCompleted = 0;
            _stage = "程序集 · 加载 DLL";
            _detail = _assemblyExpected + " 个程序集";
            PublishProgress("progress");
        }

        internal static void BeginAssemblyRegistration(Assembly assembly)
        {
            if (!_active || _phase != "READ") return;
            _activeRegModId = string.Empty;
            _activeRegModName = string.Empty;
            if (assembly != null)
            {
                if (TryResolveOwnerByAssembly(assembly, out string ownerId, out string ownerName))
                {
                    AssemblyModIds[assembly] = ownerId;
                    AssemblyModNames[assembly] = ownerName;
                    _activeRegModId = ownerId;
                    _activeRegModName = ownerName;
                }
                else
                {
                    if (!string.IsNullOrEmpty(_modName)) AssemblyModNames[assembly] = _modName;
                    if (!string.IsNullOrEmpty(_modId)) AssemblyModIds[assembly] = _modId;
                }
            }
            _stage = "程序集 · 注册能力类型";
            _detail = assembly?.GetName().Name ?? string.Empty;
            PublishProgress("progress");
        }

        internal static void CompleteAssemblyRegistration()
        {
            if (!_active || _phase != "READ") return;
            _activeRegModId = string.Empty;
            _activeRegModName = string.Empty;
            _assemblyCompleted = Math.Min(Math.Max(1, _assemblyExpected), _assemblyCompleted + 1);
            PublishProgress("progress");
        }

        internal static void ConfigureInitializers(IList<Type> initTypes)
        {
            if (!_active) return;
            _phase = "INIT";
            _completedMods = _modCount;
            _completedReadWeight = _totalReadWeight;
            _currentModSlot = -1;
            _activeRegModId = string.Empty;
            _activeRegModName = string.Empty;
            ResetCurrentMod();
            _hasCurrentMod = false;

            _initializerCount = initTypes?.Count ?? 0;
            _initializerCompleted = 0;
            _completedInitWeight = 0d;
            _totalInitWeight = 0d;

            int[] slotInitCounts = new int[Math.Max(0, _modCount)];
            if (initTypes != null)
            {
                for (int i = 0; i < initTypes.Count; i++)
                {
                    Type type = initTypes[i];
                    string key = type?.FullName ?? string.Empty;
                    if (_timingStore != null) _totalInitWeight += _timingStore.GetInitWeight(key);

                    if (type != null && TryResolveAssemblyOwner(type.Assembly, out string modId, out string _))
                    {
                        int slot = ResolveSlot(modId, -1);
                        if (slot >= 0 && slot < slotInitCounts.Length) slotInitCounts[slot]++;
                    }
                }
            }
            if (_totalInitWeight <= 0d) _totalInitWeight = Math.Max(1, _initializerCount);

            _modId = string.Empty;
            _modName = "MOD 初始化";
            _stage = "准备执行初始化器";
            _detail = _initializerCount + " 个初始化器";

            PublishInitPlan(slotInitCounts);
            PublishProgress("progress");
        }

        private static void PublishInitPlan(int[] slotInitCounts)
        {
            int seq = Interlocked.Increment(ref _seq);
            StringBuilder counts = new StringBuilder(slotInitCounts.Length * 3);
            for (int i = 0; i < slotInitCounts.Length; i++)
            {
                if (i > 0) counts.Append(',');
                counts.Append(slotInitCounts[i]);
            }

            StringBuilder sb = new StringBuilder(160);
            sb.Append('{');
            AppendInt(sb, "seq", seq, true);
            AppendStr(sb, "type", "init_plan");
            AppendInt(sb, "modCount", _modCount);
            AppendInt(sb, "initCount", _initializerCount);
            AppendStr(sb, "slotInitCounts", counts.ToString());
            sb.Append('}');
            Enqueue(sb.ToString());
        }

        internal static void BeginInitializer(ModInitializer initializer, MethodBase method)
        {
            if (!_active) return;
            _itemWatch.Restart();
            Type type = initializer?.GetType() ?? method?.DeclaringType;
            _currentInitKey = type?.FullName ?? string.Empty;

            if (type != null && TryResolveAssemblyOwner(type.Assembly, out string ownerId, out string ownerName))
            {
                _modId = ownerId;
                _modName = ownerName;
            }
            else
            {
                _modId = string.Empty;
                _modName = type?.Assembly.GetName().Name ?? string.Empty;
            }

            _currentModSlot = ResolveSlot(_modId, -1);
            _stage = "执行 MOD 初始化";
            _detail = _currentInitKey;
            PublishProgress("progress");
        }

        internal static void CompleteInitializer(Exception exception)
        {
            if (!_active) return;
            long durationMs = _itemWatch != null ? _itemWatch.ElapsedMilliseconds : 0L;
            double weight = _timingStore != null ? _timingStore.GetInitWeight(_currentInitKey) : TimingStore.DefaultInitMs;

            _initializerCompleted = Math.Min(_initializerCount, _initializerCompleted + 1);
            _completedInitWeight += weight;

            if (exception == null)
            {
                _timingStore?.RecordInit(_currentInitKey, durationMs);
                PublishItemDone("INIT", _currentModSlot, _modId, _modName, _currentInitKey, durationMs, false);
                PublishProgress("progress");
            }
            else
            {
                PublishItemDone("INIT", _currentModSlot, _modId, _modName, _currentInitKey, durationMs, true);
                EmitDeduplicatedLog(false, _currentModSlot, _modId, _modName, "初始化器异常 (" + _currentInitKey + "): " + exception.Message);
                PublishProgress("progress");
            }
        }

        internal static void ReportGameLog(bool isWarning, string pid, string message)
        {
            if (!_active || string.IsNullOrWhiteSpace(message)) return;
            string trimmed = message.Trim();

            bool effectiveWarning = isWarning || IsNonFatalVanillaNotice(trimmed);

            string resolvedId = !string.IsNullOrEmpty(_activeRegModId)
                ? _activeRegModId
                : (!string.IsNullOrEmpty(pid) ? pid : _modId);
            string resolvedName = !string.IsNullOrEmpty(_activeRegModName) ? _activeRegModName : _modName;
            if (!string.IsNullOrEmpty(resolvedId) && ModIdToName.TryGetValue(resolvedId, out string mapped))
                resolvedName = mapped;
            int resolvedSlot = ResolveSlot(resolvedId, _currentModSlot);

            EmitDeduplicatedLog(effectiveWarning, resolvedSlot, resolvedId, resolvedName, trimmed);
        }

        internal static void Finish(Exception exception)
        {
            TimingStore storeToSave = null;
            lock (Sync)
            {
                if (!_active) return;
                long totalMs = _sessionWatch != null ? _sessionWatch.ElapsedMilliseconds : 0L;
                if (exception == null)
                {
                    _phase = "DONE";
                    _stage = "MOD 加载完成";
                    _detail = string.Empty;
                    _maxPublishedProgress = 10000;
                    PublishEnd("complete", totalMs, string.Empty);
                }
                else
                {
                    _errorCount++;
                    _stage = "MOD 加载流程异常";
                    _detail = exception.Message;
                    PublishEnd("fatal", totalMs, exception.Message);
                }
                _active = false;
                storeToSave = _timingStore;
                BlockingCollection<string> messages = _messages;
                _messages = null;
                try { messages?.CompleteAdding(); } catch { }
            }

            if (storeToSave != null)
            {
                ThreadPool.QueueUserWorkItem(_ => storeToSave.Save());
            }
        }

        private static bool IsNonFatalVanillaNotice(string msg)
        {
            return msg.StartsWith("Aleady Exists", StringComparison.OrdinalIgnoreCase)
                || msg.StartsWith("Already Exists", StringComparison.OrdinalIgnoreCase)
                || msg.IndexOf("The same Mod ID already exists", StringComparison.OrdinalIgnoreCase) >= 0
                || msg.IndexOf("The same assembly name already exists", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool TryResolveAssemblyOwner(Assembly assembly, out string modId, out string modName)
        {
            if (assembly != null && TryResolveOwnerByAssembly(assembly, out modId, out modName))
            {
                AssemblyModIds[assembly] = modId;
                AssemblyModNames[assembly] = modName;
                return true;
            }
            if (assembly != null && AssemblyModIds.TryGetValue(assembly, out modId))
            {
                AssemblyModNames.TryGetValue(assembly, out modName);
                if (string.IsNullOrEmpty(modName)) modName = modId;
                return true;
            }
            modId = string.Empty;
            modName = string.Empty;
            return false;
        }

        private static bool TryResolveOwnerByAssembly(Assembly assembly, out string modId, out string modName)
        {
            modId = string.Empty;
            modName = string.Empty;
            if (assembly == null || assembly.IsDynamic || ModDirEntries.Count == 0) return false;
            try
            {
                string location = assembly.Location;
                if (string.IsNullOrEmpty(location)) return false;
                string normalized = Path.GetFullPath(location);
                for (int i = 0; i < ModDirEntries.Count; i++)
                {
                    if (normalized.StartsWith(ModDirEntries[i].DirPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        modId = ModDirEntries[i].ModId;
                        modName = ModDirEntries[i].ModName;
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        private static void EmitDeduplicatedLog(bool isWarning, int modSlot, string modId, string modName, string message)
        {
            long nowMs = _sessionWatch != null ? _sessionWatch.ElapsedMilliseconds : 0L;
            string key = (isWarning ? "W|" : "E|") + (modId ?? string.Empty) + "|" + message;
            if (key == _lastLogKey && nowMs - _lastLogTimeMs <= 300L) return;
            _lastLogKey = key;
            _lastLogTimeMs = nowMs;

            if (isWarning) _warnCount++;
            else _errorCount++;

            PublishLog(isWarning ? "warn" : "error", modSlot, modId, modName, message);
        }

        private static List<string> CollectUniqueMods(IList<ModContentInfo> targets)
        {
            List<string> result = new List<string>();
            if (targets == null) return result;
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < targets.Count; i++)
            {
                ModContentInfo mod = targets[i];
                if (mod == null) continue;
                string id = mod.invInfo?.workshopInfo?.uniqueId ?? string.Empty;
                if (seen.Add(id))
                {
                    int slot = result.Count;
                    result.Add(id);
                    if (!string.IsNullOrEmpty(id))
                    {
                        string title = GetTitle(mod);
                        ModIdToSlot[id] = slot;
                        ModIdToName[id] = title;
                        try
                        {
                            string dir = mod.dirInfo?.FullName;
                            if (!string.IsNullOrEmpty(dir))
                            {
                                string prefix = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                                    + Path.DirectorySeparatorChar;
                                ModDirEntries.Add(new ModDirEntry(prefix, id, title, slot));
                            }
                        }
                        catch { }
                    }
                }
            }
            ModDirEntries.Sort((a, b) => b.DirPrefix.Length.CompareTo(a.DirPrefix.Length));
            return result;
        }

        private static int ResolveSlot(string modId, int fallback)
        {
            if (!string.IsNullOrEmpty(modId) && ModIdToSlot.TryGetValue(modId, out int slot))
                return slot;
            return fallback;
        }

        private static int CountAssemblies(ModContentInfo mod)
        {
            try
            {
                string root = mod?.dirInfo?.FullName;
                if (string.IsNullOrEmpty(root)) return 0;
                string directory = Path.Combine(root, "Assemblies");
                return Directory.Exists(directory) ? Directory.GetFiles(directory, "*.dll").Length : 0;
            }
            catch
            {
                return 0;
            }
        }

        private static void ResetCurrentMod()
        {
            _currentModWeight = 0d;
            _dataExpected = 0;
            _dataCompleted = 0;
            _assemblyExpected = 0;
            _assemblyCompleted = 0;
            _artworkCompleted = false;
            _skinCompleted = false;
            _assemblyStageCompleted = false;
        }

        private static double CalculateCurrentModRatio()
        {
            if (!_hasCurrentMod) return 0d;

            double dataWeight = _dataExpected > 0 ? 0.15d : 0d;
            double artWeight = 0.10d;
            double skinWeight = 0.15d;
            double asmWeight = _assemblyExpected > 0 ? 0.60d : 0d;
            double total = dataWeight + artWeight + skinWeight + asmWeight;
            if (total <= 0d) return 1d;

            double dataProgress = _dataExpected <= 0 ? 1d : Math.Min(1d, _dataCompleted / (double)_dataExpected);
            double asmProgress = _assemblyStageCompleted
                ? 1d
                : (_assemblyExpected <= 0 ? 0d : Math.Min(1d, _assemblyCompleted / (double)_assemblyExpected));

            double done = dataProgress * dataWeight
                + (_artworkCompleted ? artWeight : 0d)
                + (_skinCompleted ? skinWeight : 0d)
                + asmProgress * asmWeight;
            return Math.Max(0d, Math.Min(1d, done / total));
        }

        private static int CalculateProgressScaled()
        {
            if (_phase == "DONE") return 10000;

            double raw;
            if (_phase == "INIT")
            {
                double initRatio = _initializerCount <= 0
                    ? 1d
                    : Math.Min(1d, _completedInitWeight / Math.Max(1d, _totalInitWeight));
                raw = _readingShare + (MaxBeforeDone - _readingShare) * initRatio;
            }
            else
            {
                double readRatio = _modCount <= 0
                    ? 1d
                    : Math.Min(1d, (_completedReadWeight + _currentModWeight * CalculateCurrentModRatio()) / Math.Max(1d, _totalReadWeight));
                raw = _readingShare * readRatio;
            }

            int scaled = (int)Math.Round(Math.Max(0d, Math.Min(MaxBeforeDone, raw)) * 10000d);
            if (scaled > _maxPublishedProgress) _maxPublishedProgress = scaled;
            return _maxPublishedProgress;
        }

        private static void PublishProgress(string type)
        {
            int seq = Interlocked.Increment(ref _seq);
            int progress = CalculateProgressScaled();
            int readShareScaled = (int)Math.Round(_readingShare * 10000d);
            int currentModIndex = _hasCurrentMod ? Math.Min(_modCount, _completedMods + 1) : _completedMods;
            int currentInitIndex = _phase == "INIT" ? Math.Min(_initializerCount, _initializerCompleted + (_initializerCompleted < _initializerCount ? 1 : 0)) : _initializerCompleted;

            StringBuilder sb = new StringBuilder(288);
            sb.Append('{');
            AppendInt(sb, "seq", seq, true);
            AppendStr(sb, "type", type);
            AppendInt(sb, "progress", progress);
            AppendInt(sb, "readShare", readShareScaled);
            AppendStr(sb, "phase", _phase);
            AppendInt(sb, "modSlot", _currentModSlot);
            AppendInt(sb, "modIndex", currentModIndex);
            AppendInt(sb, "modCount", _modCount);
            AppendInt(sb, "initIndex", currentInitIndex);
            AppendInt(sb, "initCount", _initializerCount);
            AppendStr(sb, "modId", _modId);
            AppendStr(sb, "modName", _modName);
            AppendStr(sb, "stage", _stage);
            AppendStr(sb, "detail", _detail);
            AppendInt(sb, "errorCount", _errorCount);
            AppendInt(sb, "warnCount", _warnCount);
            sb.Append('}');
            Enqueue(sb.ToString());
        }

        private static void PublishItemDone(string phase, int modSlot, string modId, string modName, string detail, long durationMs, bool failed)
        {
            int seq = Interlocked.Increment(ref _seq);
            StringBuilder sb = new StringBuilder(256);
            sb.Append('{');
            AppendInt(sb, "seq", seq, true);
            AppendStr(sb, "type", "item_done");
            AppendStr(sb, "phase", phase);
            AppendInt(sb, "modSlot", modSlot);
            AppendStr(sb, "modId", modId);
            AppendStr(sb, "modName", modName);
            AppendStr(sb, "detail", detail);
            AppendLong(sb, "durationMs", durationMs);
            AppendBool(sb, "failed", failed);
            sb.Append('}');
            Enqueue(sb.ToString());
        }

        private static void PublishLog(string level, int modSlot, string modId, string modName, string message)
        {
            int seq = Interlocked.Increment(ref _seq);
            StringBuilder sb = new StringBuilder(256);
            sb.Append('{');
            AppendInt(sb, "seq", seq, true);
            AppendStr(sb, "type", "log");
            AppendStr(sb, "phase", _phase);
            AppendStr(sb, "level", level);
            AppendInt(sb, "modSlot", modSlot);
            AppendStr(sb, "modId", modId);
            AppendStr(sb, "modName", modName);
            AppendStr(sb, "message", message);
            AppendInt(sb, "errorCount", _errorCount);
            AppendInt(sb, "warnCount", _warnCount);
            sb.Append('}');
            Enqueue(sb.ToString());
        }

        private static void PublishEnd(string type, long totalMs, string message)
        {
            int seq = Interlocked.Increment(ref _seq);
            StringBuilder sb = new StringBuilder(256);
            sb.Append('{');
            AppendInt(sb, "seq", seq, true);
            AppendStr(sb, "type", type);
            AppendInt(sb, "progress", type == "complete" ? 10000 : _maxPublishedProgress);
            AppendStr(sb, "phase", _phase);
            AppendStr(sb, "modName", _modName);
            AppendStr(sb, "stage", _stage);
            AppendStr(sb, "detail", _detail);
            AppendStr(sb, "message", message);
            AppendLong(sb, "durationMs", totalMs);
            AppendInt(sb, "errorCount", _errorCount);
            AppendInt(sb, "warnCount", _warnCount);
            sb.Append('}');
            Enqueue(sb.ToString());
        }

        private static void Enqueue(string jsonLine)
        {
            BlockingCollection<string> messages = _messages;
            if (messages == null || messages.IsAddingCompleted) return;
            try { messages.TryAdd(jsonLine); }
            catch (InvalidOperationException) { }
        }

        private static void WriteMessages(NamedPipeServerStream pipe, BlockingCollection<string> messages)
        {
            Timer connectionTimeout = null;
            try
            {
                connectionTimeout = new Timer(_ =>
                {
                    try { if (!pipe.IsConnected) pipe.Dispose(); } catch { }
                }, null, 15000, Timeout.Infinite);

                pipe.WaitForConnection();
                connectionTimeout.Change(Timeout.Infinite, Timeout.Infinite);

                using (StreamWriter writer = new StreamWriter(pipe, new UTF8Encoding(false), 16384, true))
                {
                    writer.AutoFlush = true;
                    foreach (string message in messages.GetConsumingEnumerable())
                    {
                        writer.WriteLine(message);
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                Debug.LogError("[LoRModLoadingProgress] Overlay pipe failed: " + ex);
            }
            finally
            {
                connectionTimeout?.Dispose();
                try { messages.CompleteAdding(); } catch { }
                try { pipe.Dispose(); } catch { }
            }
        }

        private static string GetTitle(ModContentInfo mod)
        {
            string title = mod?.invInfo?.workshopInfo?.title;
            return string.IsNullOrEmpty(title) ? mod?.invInfo?.workshopInfo?.uniqueId ?? string.Empty : title;
        }

        private static void AppendInt(StringBuilder sb, string key, int value, bool first = false)
        {
            if (!first) sb.Append(',');
            sb.Append('"').Append(key).Append("\":").Append(value);
        }

        private static void AppendLong(StringBuilder sb, string key, long value)
        {
            sb.Append(",\"").Append(key).Append("\":").Append(value);
        }

        private static void AppendBool(StringBuilder sb, string key, bool value)
        {
            sb.Append(",\"").Append(key).Append("\":").Append(value ? "true" : "false");
        }

        private static void AppendStr(StringBuilder sb, string key, string value)
        {
            sb.Append(",\"").Append(key).Append("\":\"");
            if (!string.IsNullOrEmpty(value))
            {
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 0x20)
                                sb.Append("\\u").Append(((int)c).ToString("x4"));
                            else
                                sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
        }
    }
}
