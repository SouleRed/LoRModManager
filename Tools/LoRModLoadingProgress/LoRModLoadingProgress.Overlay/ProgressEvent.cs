using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace LoRModLoadingProgress.Overlay
{
    internal sealed class ProgressEvent
    {
        internal int Seq;
        internal string Type = string.Empty;
        internal int Progress;
        internal int ReadShare = 3500;
        internal string Phase = "READ";
        internal int ModSlot = -1;
        internal int ModIndex;
        internal int ModCount;
        internal int InitIndex;
        internal int InitCount;
        internal string ModId = string.Empty;
        internal string ModName = string.Empty;
        internal string Stage = string.Empty;
        internal string Detail = string.Empty;
        internal long DurationMs;
        internal bool Failed;
        internal string Level = string.Empty;
        internal string Message = string.Empty;
        internal string SlotInitCounts = string.Empty;
        internal int ErrorCount;
        internal int WarnCount;

        internal static ProgressEvent Parse(string jsonLine)
        {
            if (string.IsNullOrWhiteSpace(jsonLine)) return null;
            try
            {
                Dictionary<string, string> dict = ParseFlatJsonObject(jsonLine);
                if (dict == null || dict.Count == 0) return null;

                return new ProgressEvent
                {
                    Seq = GetInt(dict, "seq", 0),
                    Type = GetString(dict, "type"),
                    Progress = GetInt(dict, "progress", 0),
                    ReadShare = GetInt(dict, "readShare", 3500),
                    Phase = GetString(dict, "phase", "READ"),
                    ModSlot = GetInt(dict, "modSlot", -1),
                    ModIndex = GetInt(dict, "modIndex", 0),
                    ModCount = GetInt(dict, "modCount", 0),
                    InitIndex = GetInt(dict, "initIndex", 0),
                    InitCount = GetInt(dict, "initCount", 0),
                    ModId = GetString(dict, "modId"),
                    ModName = GetString(dict, "modName"),
                    Stage = GetString(dict, "stage"),
                    Detail = GetString(dict, "detail"),
                    DurationMs = GetLong(dict, "durationMs", 0L),
                    Failed = GetBool(dict, "failed", false),
                    Level = GetString(dict, "level"),
                    Message = GetString(dict, "message"),
                    SlotInitCounts = GetString(dict, "slotInitCounts"),
                    ErrorCount = GetInt(dict, "errorCount", 0),
                    WarnCount = GetInt(dict, "warnCount", 0)
                };
            }
            catch
            {
                return null;
            }
        }

        private static Dictionary<string, string> ParseFlatJsonObject(string json)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
            int i = 0;
            int len = json.Length;
            SkipWs(json, ref i);
            if (i >= len || json[i] != '{') return null;
            i++;

            while (i < len)
            {
                SkipWs(json, ref i);
                if (i >= len || json[i] == '}') break;
                if (json[i] == ',') { i++; continue; }
                if (json[i] != '"') return null;

                string key = ReadString(json, ref i);
                SkipWs(json, ref i);
                if (i >= len || json[i] != ':') return null;
                i++;
                SkipWs(json, ref i);
                if (i >= len) return null;

                string val;
                if (json[i] == '"')
                {
                    val = ReadString(json, ref i);
                }
                else
                {
                    int start = i;
                    while (i < len && json[i] != ',' && json[i] != '}' && !char.IsWhiteSpace(json[i])) i++;
                    val = json.Substring(start, i - start);
                }
                map[key] = val;
            }

            return map;
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static string ReadString(string s, ref int i)
        {
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\' && i < s.Length)
                {
                    char esc = s[i++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 <= s.Length &&
                                int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                            {
                                sb.Append((char)code);
                                i += 4;
                            }
                            break;
                        default:
                            sb.Append(esc);
                            break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static string GetString(Dictionary<string, string> dict, string key, string fallback = "")
        {
            return dict.TryGetValue(key, out string val) && val != null ? val : fallback;
        }

        private static int GetInt(Dictionary<string, string> dict, string key, int fallback)
        {
            return dict.TryGetValue(key, out string val) && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)
                ? n : fallback;
        }

        private static long GetLong(Dictionary<string, string> dict, string key, long fallback)
        {
            return dict.TryGetValue(key, out string val) && long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n)
                ? n : fallback;
        }

        private static bool GetBool(Dictionary<string, string> dict, string key, bool fallback)
        {
            return dict.TryGetValue(key, out string val) && bool.TryParse(val, out bool b) ? b : fallback;
        }
    }

    internal sealed class ModTimingAggregate
    {
        internal string Key;
        internal string ModName;
        internal long ReadMs;
        internal bool HasRead;
        internal long InitMs;
        internal int InitCount;
        internal string SlowestInitName = string.Empty;
        internal long SlowestInitMs;
        internal bool Failed;

        internal long TotalMs => ReadMs + InitMs;
    }

    internal sealed class TimingItemView
    {
        public string ModName { get; set; }
        public string BreakdownText { get; set; }
        public string DurationText { get; set; }
        public double BarWidth { get; set; }
        public Brush BarBrush { get; set; }
    }

    internal sealed class LogItemView
    {
        public string GroupKey { get; set; }
        public string LevelTag { get; set; }
        public Brush LevelBrush { get; set; }
        public Brush LevelBgBrush { get; set; }
        public string Category { get; set; }
        public string Source { get; set; }
        public string Summary { get; set; }
        public string RawMessage { get; set; }
        public List<string> RawMessages { get; set; } = new List<string>();
        public List<string> Symbols { get; set; } = new List<string>();
        public int RepeatCount { get; set; }
        public string RepeatText => RepeatCount > 1 ? ("×" + RepeatCount) : string.Empty;
        public Visibility RepeatVisibility => RepeatCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        public bool IsWarning { get; set; }
        public bool IsConflictGroup { get; set; }
    }
}
