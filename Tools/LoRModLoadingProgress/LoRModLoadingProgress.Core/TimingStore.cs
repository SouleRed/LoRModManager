using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace LoRModLoadingProgress
{
    internal sealed class TimingStore
    {
        internal const double DefaultModReadMs = 500d;
        internal const double DefaultInitMs = 350d;
        private const double MinWeightMs = 20d;

        private readonly Dictionary<string, double> _modReadMs = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, double> _initMs = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly string _filePath;
        private bool _dirty;

        internal TimingStore()
        {
            _filePath = ResolveStorePath();
            Load();
        }

        internal double GetModReadWeight(string modId)
        {
            if (!string.IsNullOrEmpty(modId) && _modReadMs.TryGetValue(modId, out double ms) && ms > 0d)
                return Math.Max(MinWeightMs, ms);
            return DefaultModReadMs;
        }

        internal double GetInitWeight(string initKey)
        {
            if (!string.IsNullOrEmpty(initKey) && _initMs.TryGetValue(initKey, out double ms) && ms > 0d)
                return Math.Max(MinWeightMs, ms);
            return DefaultInitMs;
        }

        internal double EstimateReadingShare(IList<string> modIds)
        {
            if (modIds == null || modIds.Count == 0) return 0.35d;

            double knownRead = 0d;
            int knownReadCount = 0;
            for (int i = 0; i < modIds.Count; i++)
            {
                string id = modIds[i];
                if (!string.IsNullOrEmpty(id) && _modReadMs.TryGetValue(id, out double ms) && ms > 0d)
                {
                    knownRead += ms;
                    knownReadCount++;
                }
            }

            double knownInit = 0d;
            foreach (double ms in _initMs.Values)
            {
                if (ms > 0d) knownInit += ms;
            }

            if (knownReadCount == 0 || knownInit <= 0d) return 0.35d;

            double totalRead = knownRead + (modIds.Count - knownReadCount) * DefaultModReadMs;
            double total = totalRead + knownInit;
            if (total <= 0d) return 0.35d;

            double share = totalRead / total;
            return Math.Max(0.05d, Math.Min(0.80d, share));
        }

        internal void RecordModRead(string modId, double elapsedMs)
        {
            if (string.IsNullOrEmpty(modId) || elapsedMs < 0d || double.IsNaN(elapsedMs) || double.IsInfinity(elapsedMs))
                return;
            double clamped = Math.Max(MinWeightMs, elapsedMs);
            if (_modReadMs.TryGetValue(modId, out double previous))
                _modReadMs[modId] = previous * 0.4d + clamped * 0.6d;
            else
                _modReadMs[modId] = clamped;
            _dirty = true;
        }

        internal void RecordInit(string initKey, double elapsedMs)
        {
            if (string.IsNullOrEmpty(initKey) || elapsedMs < 0d || double.IsNaN(elapsedMs) || double.IsInfinity(elapsedMs))
                return;
            double clamped = Math.Max(MinWeightMs, elapsedMs);
            if (_initMs.TryGetValue(initKey, out double previous))
                _initMs[initKey] = previous * 0.4d + clamped * 0.6d;
            else
                _initMs[initKey] = clamped;
            _dirty = true;
        }

        internal void Save()
        {
            if (!_dirty || string.IsNullOrEmpty(_filePath)) return;
            try
            {
                string dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                StringBuilder sb = new StringBuilder(2048);
                sb.AppendLine("# LoRModLoadingProgress timing cache v1");
                foreach (KeyValuePair<string, double> pair in _modReadMs)
                {
                    sb.Append("R\t")
                      .Append(SanitizeKey(pair.Key))
                      .Append('\t')
                      .Append(Math.Round(pair.Value, 1).ToString(CultureInfo.InvariantCulture))
                      .AppendLine();
                }
                foreach (KeyValuePair<string, double> pair in _initMs)
                {
                    sb.Append("I\t")
                      .Append(SanitizeKey(pair.Key))
                      .Append('\t')
                      .Append(Math.Round(pair.Value, 1).ToString(CultureInfo.InvariantCulture))
                      .AppendLine();
                }

                string tempPath = _filePath + ".tmp";
                File.WriteAllText(tempPath, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(_filePath)) File.Delete(_filePath);
                File.Move(tempPath, _filePath);
                _dirty = false;
            }
            catch
            {
            }
        }

        private void Load()
        {
            if (string.IsNullOrEmpty(_filePath) || !File.Exists(_filePath)) return;
            try
            {
                foreach (string line in File.ReadLines(_filePath, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line) || line[0] == '#') continue;
                    string[] parts = line.Split('\t');
                    if (parts.Length < 3) continue;
                    if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double ms))
                        continue;
                    if (ms <= 0d || double.IsNaN(ms) || double.IsInfinity(ms)) continue;

                    if (parts[0] == "R") _modReadMs[parts[1]] = ms;
                    else if (parts[0] == "I") _initMs[parts[1]] = ms;
                }
            }
            catch
            {
            }
        }

        private static string SanitizeKey(string key)
        {
            return (key ?? string.Empty).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        internal static string ResolveDataDirectory()
        {
            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(userProfile))
                {
                    return Path.Combine(userProfile, "AppData", "LocalLow", "Project Moon", "LibraryOfRuina", "LoRModLoadingProgress");
                }
            }
            catch
            {
            }
            return null;
        }

        private static string ResolveStorePath()
        {
            string dir = ResolveDataDirectory();
            return string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "timing.tsv");
        }
    }
}
