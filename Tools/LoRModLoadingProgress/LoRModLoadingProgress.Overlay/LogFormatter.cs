using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace LoRModLoadingProgress.Overlay
{
    internal static class LogFormatter
    {
        private static readonly Brush WarnFg = Freeze(new SolidColorBrush(Color.FromRgb(234, 180, 96)));
        private static readonly Brush WarnBg = Freeze(new SolidColorBrush(Color.FromRgb(45, 36, 22)));
        private static readonly Brush ErrFg = Freeze(new SolidColorBrush(Color.FromRgb(243, 122, 130)));
        private static readonly Brush ErrBg = Freeze(new SolidColorBrush(Color.FromRgb(46, 26, 31)));

        internal static LogItemView CreateItem(ProgressEvent evt)
        {
            string raw = (evt.Message ?? string.Empty).Trim();
            bool isWarn = string.Equals(evt.Level, "warn", StringComparison.OrdinalIgnoreCase);
            string source = !string.IsNullOrWhiteSpace(evt.ModName)
                ? evt.ModName
                : (!string.IsNullOrWhiteSpace(evt.ModId) ? evt.ModId : "通用加载");

            ParseReadable(raw, isWarn, evt.Phase, out string category, out string summary,
                out bool effectiveWarn, out bool isConflict, out string symbol);

            string groupKey = isConflict
                ? ("W|" + source + "|" + category)
                : ((effectiveWarn ? "W|" : "E|") + source + "|" + category + "|" + summary);

            LogItemView item = new LogItemView
            {
                GroupKey = groupKey,
                LevelTag = effectiveWarn ? "警告" : "错误",
                LevelBrush = effectiveWarn ? WarnFg : ErrFg,
                LevelBgBrush = effectiveWarn ? WarnBg : ErrBg,
                Category = category,
                Source = source,
                Summary = summary,
                RawMessage = raw,
                RepeatCount = 1,
                IsWarning = effectiveWarn,
                IsConflictGroup = isConflict
            };
            item.RawMessages.Add(raw);
            if (!string.IsNullOrEmpty(symbol)) item.Symbols.Add(symbol);
            return item;
        }

        internal static void MergeInto(LogItemView existing, LogItemView incoming)
        {
            existing.RepeatCount++;
            if (!string.IsNullOrEmpty(incoming.RawMessage))
            {
                existing.RawMessages.Add(incoming.RawMessage);
            }

            if (existing.IsConflictGroup)
            {
                for (int i = 0; i < incoming.Symbols.Count; i++)
                {
                    string sym = incoming.Symbols[i];
                    if (!string.IsNullOrEmpty(sym) && !existing.Symbols.Contains(sym))
                        existing.Symbols.Add(sym);
                }

                existing.Summary = BuildConflictSummary(existing.Category, existing.Symbols, existing.RepeatCount);
                existing.RawMessage = string.Join(Environment.NewLine, existing.RawMessages);
            }
        }

        private static string BuildConflictSummary(string category, List<string> symbols, int totalCount)
        {
            bool isAsm = string.Equals(category, "重复程序集已跳过", StringComparison.Ordinal);
            string noun = isAsm ? "同名依赖 DLL " : "同名脚本 ";

            if (symbols == null || symbols.Count == 0)
                return "检测到 " + totalCount + " 项重复项，已自动跳过";

            if (symbols.Count == 1)
                return noun + symbols[0] + " 已加载，后续重复项已跳过";

            int previewCount = Math.Min(2, symbols.Count);
            string preview = string.Join("、", symbols.GetRange(0, previewCount));
            return totalCount > previewCount
                ? (noun + preview + " 等 " + totalCount + " 项已存在，后续重复项已跳过")
                : (noun + preview + " 已存在，后续重复项已跳过");
        }

        private static void ParseReadable(string raw, bool isWarn, string phase,
            out string category, out string summary, out bool effectiveWarn, out bool isConflict, out string symbol)
        {
            effectiveWarn = isWarn;
            isConflict = false;
            symbol = null;

            if (raw.StartsWith("Aleady Exists", StringComparison.OrdinalIgnoreCase) ||
                raw.StartsWith("Already Exists", StringComparison.OrdinalIgnoreCase))
            {
                effectiveWarn = true;
                isConflict = true;
                category = "脚本类名冲突";
                symbol = ExtractAfterColon(raw);
                summary = string.IsNullOrEmpty(symbol)
                    ? "检测到重复的能力脚本类名（通常不影响正常游玩）"
                    : ("同名脚本 " + symbol + " 已存在，后续重复定义已跳过");
                return;
            }

            if (raw.IndexOf("The same assembly name already exists", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                effectiveWarn = true;
                isConflict = true;
                category = "重复程序集已跳过";
                symbol = ExtractAfterColon(raw);
                summary = string.IsNullOrEmpty(symbol)
                    ? "检测到多个 MOD 附带同名依赖 DLL，已自动跳过重复加载"
                    : ("同名依赖 DLL " + symbol + " 已加载，后续重复项已跳过");
                return;
            }

            if (raw.IndexOf("The same Mod ID already exists", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                effectiveWarn = true;
                category = "重复 MOD 已跳过";
                summary = "存在相同包 ID 的多个副本，已自动忽略重复项";
                return;
            }

            if (raw.StartsWith("初始化器异常", StringComparison.Ordinal))
            {
                category = "MOD 初始化失败";
                summary = SimplifyExceptionDetail(raw.Substring("初始化器异常".Length).TrimStart(' ', ':', '：'));
                return;
            }

            if (raw.StartsWith("MOD 内容加载失败", StringComparison.Ordinal))
            {
                category = "MOD 读取失败";
                summary = SimplifyExceptionDetail(ExtractAfterColon(raw));
                return;
            }

            if (TryMatchXmlError(raw, out string xmlPart, out string xmlReason))
            {
                category = "配置读取失败 · " + xmlPart;
                summary = SimplifyExceptionDetail(xmlReason);
                return;
            }

            if (raw.IndexOf("Duplicate", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                effectiveWarn = true;
                category = "重复资源已忽略";
                summary = raw;
                return;
            }

            category = effectiveWarn
                ? "加载提示"
                : (string.Equals(phase, "INIT", StringComparison.OrdinalIgnoreCase) ? "初始化错误" : "加载错误");
            summary = SimplifyExceptionDetail(raw);
        }

        private static bool TryMatchXmlError(string raw, out string partName, out string reason)
        {
            Tuple<string, string>[] patterns =
            {
                Tuple.Create("stage load", "舞台"),
                Tuple.Create("enemy unit load", "敌方单位"),
                Tuple.Create("core page load", "核心书页"),
                Tuple.Create("book load", "掉落书籍"),
                Tuple.Create("card info", "战斗书页"),
                Tuple.Create("deck load", "敌方卡组"),
                Tuple.Create("dialog load", "战斗台词"),
                Tuple.Create("book story", "书籍故事"),
                Tuple.Create("passive load", "被动能力")
            };

            for (int i = 0; i < patterns.Length; i++)
            {
                if (raw.StartsWith(patterns[i].Item1, StringComparison.OrdinalIgnoreCase))
                {
                    partName = patterns[i].Item2;
                    reason = ExtractAfterColon(raw);
                    if (string.IsNullOrEmpty(reason)) reason = raw;
                    return true;
                }
            }

            partName = null;
            reason = null;
            return false;
        }

        private static string ExtractAfterColon(string text)
        {
            int idx = text.IndexOf(':');
            if (idx < 0) idx = text.IndexOf('：');
            return idx >= 0 && idx + 1 < text.Length ? text.Substring(idx + 1).Trim() : string.Empty;
        }

        private static string SimplifyExceptionDetail(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "发生未知异常";
            if (text.IndexOf("Object reference not set to an instance", StringComparison.OrdinalIgnoreCase) >= 0)
                return "空引用异常（缺少依赖数据或前置 MOD）";
            if (text.IndexOf("Could not load file or assembly", StringComparison.OrdinalIgnoreCase) >= 0)
                return "缺少依赖程序集（可能未安装对应前置 MOD）";
            return text;
        }

        private static Brush Freeze(SolidColorBrush brush)
        {
            brush.Freeze();
            return brush;
        }
    }
}
