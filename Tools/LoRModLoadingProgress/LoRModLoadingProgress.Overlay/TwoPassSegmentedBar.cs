using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LoRModLoadingProgress.Overlay
{
    internal enum SlotStage
    {
        Empty,
        Reading,
        ReadDone,
        Initializing,
        InitDone,
        InitAutoSkipped
    }

    internal sealed class ModSlotState
    {
        internal SlotStage Stage = SlotStage.Empty;
        internal string ModName = string.Empty;
        internal long ReadMs;
        internal bool HasRead;
        internal long InitMs;
        internal bool HasInit;
        internal int ExpectedInitCount;
        internal int CompletedInitCount;
        internal bool HasWarning;
        internal bool HasError;
    }

    public sealed class TwoPassSegmentedBar : FrameworkElement
    {
        private static readonly Brush EmptyBrush = Freeze(Color.FromRgb(37, 42, 56));
        private static readonly Brush Pass1Brush = Freeze(Color.FromRgb(86, 79, 64));
        private static readonly Brush Pass2Brush = Freeze(Color.FromRgb(224, 74, 88));

        private readonly List<ModSlotState> _slots = new List<ModSlotState>();
        private readonly ToolTip _slotToolTip = new ToolTip
        {
            Background = Freeze(Color.FromRgb(20, 23, 31)),
            Foreground = Freeze(Color.FromRgb(238, 241, 248)),
            BorderBrush = Freeze(Color.FromRgb(62, 69, 86)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 4, 8, 4),
            FontSize = 11.5
        };

        private bool _allComplete;
        private int _hoveredIndex = -1;

        public TwoPassSegmentedBar()
        {
            SnapsToDevicePixels = true;
            ToolTip = _slotToolTip;
            ToolTipService.SetInitialShowDelay(this, 120);
            MouseMove += OnMouseMove;
            MouseLeave += OnMouseLeave;
        }

        internal int SlotCount => _slots.Count;

        internal void EnsureSlotCount(int count)
        {
            if (count <= 0) return;
            while (_slots.Count < count) _slots.Add(new ModSlotState());
            InvalidateVisual();
        }

        internal void MarkReading(int index, string modName)
        {
            if (index < 0) return;
            EnsureSlotCount(index + 1);
            for (int i = 0; i < index; i++)
            {
                if (_slots[i].Stage == SlotStage.Empty || _slots[i].Stage == SlotStage.Reading)
                    _slots[i].Stage = SlotStage.ReadDone;
            }
            _slots[index].Stage = SlotStage.Reading;
            if (!string.IsNullOrEmpty(modName)) _slots[index].ModName = modName;
            InvalidateVisual();
        }

        internal void MarkReadDone(int index, string modName, long durationMs, bool failed)
        {
            if (index < 0) return;
            EnsureSlotCount(index + 1);
            ModSlotState slot = _slots[index];
            if (slot.Stage == SlotStage.Empty || slot.Stage == SlotStage.Reading)
                slot.Stage = SlotStage.ReadDone;
            if (!string.IsNullOrEmpty(modName)) slot.ModName = modName;
            slot.ReadMs = durationMs;
            slot.HasRead = true;
            if (failed) slot.HasError = true;
            InvalidateVisual();
        }

        internal void MarkAllReadDone()
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].Stage == SlotStage.Empty || _slots[i].Stage == SlotStage.Reading)
                    _slots[i].Stage = SlotStage.ReadDone;
            }
            InvalidateVisual();
        }

        internal void ConfigureInitPlan(int[] expectedInitCounts)
        {
            MarkAllReadDone();
            if (expectedInitCounts == null || expectedInitCounts.Length == 0) return;
            EnsureSlotCount(expectedInitCounts.Length);

            for (int i = 0; i < expectedInitCounts.Length; i++)
            {
                ModSlotState slot = _slots[i];
                slot.ExpectedInitCount = Math.Max(0, expectedInitCounts[i]);
                slot.CompletedInitCount = 0;
                if (slot.ExpectedInitCount == 0 && slot.Stage == SlotStage.ReadDone)
                {
                    slot.Stage = SlotStage.InitAutoSkipped;
                }
            }
            InvalidateVisual();
        }

        internal void MarkInitializing(int index, string modName)
        {
            MarkAllReadDone();
            if (index < 0) return;
            EnsureSlotCount(index + 1);

            _slots[index].Stage = SlotStage.Initializing;
            if (!string.IsNullOrEmpty(modName)) _slots[index].ModName = modName;
            InvalidateVisual();
        }

        internal void MarkInitDone(int index, string modName, long durationMs, bool failed)
        {
            if (index < 0) return;
            EnsureSlotCount(index + 1);
            ModSlotState slot = _slots[index];
            slot.CompletedInitCount++;
            slot.InitMs += durationMs;
            slot.HasInit = true;
            if (!string.IsNullOrEmpty(modName)) slot.ModName = modName;
            if (failed) slot.HasError = true;

            if (slot.ExpectedInitCount <= 1 || slot.CompletedInitCount >= slot.ExpectedInitCount)
                slot.Stage = SlotStage.InitDone;
            else
                slot.Stage = SlotStage.Initializing;

            InvalidateVisual();
        }

        internal void MarkSlotIssue(int index, bool isWarning)
        {
            if (index < 0 || index >= _slots.Count) return;
            if (isWarning) _slots[index].HasWarning = true;
            else _slots[index].HasError = true;
            InvalidateVisual();
        }

        internal void MarkAllComplete()
        {
            _allComplete = true;
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].Stage != SlotStage.InitDone)
                    _slots[i].Stage = SlotStage.InitAutoSkipped;
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double width = ActualWidth;
            double height = ActualHeight;
            if (width <= 1d || height <= 1d) return;

            int count = _slots.Count;
            if (count <= 0)
            {
                dc.DrawRoundedRectangle(EmptyBrush, null, new Rect(0, 0, width, height), height / 2d, height / 2d);
                return;
            }

            double gap = count <= 30 ? 3.0d : (count <= 70 ? 1.5d : (count <= 130 ? 0.75d : 0d));
            double totalGap = gap * Math.Max(0, count - 1);
            double cellWidth = Math.Max(1.0d, (width - totalGap) / count);
            double radius = Math.Min(2.5d, Math.Min(height / 2d, cellWidth / 2d));

            for (int i = 0; i < count; i++)
            {
                ModSlotState slot = _slots[i];
                double x = i * (cellWidth + gap);
                double w = (i == count - 1) ? Math.Max(1.0d, width - x) : cellWidth;
                Rect rect = new Rect(x, 0, w, height);

                Brush fill = ResolveSlotBrush(slot);
                dc.DrawRoundedRectangle(fill, null, rect, radius, radius);

                // Subtle outline for hovered cell
                if (i == _hoveredIndex)
                {
                    Pen hoverPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 245, 247, 252)), 1.0);
                    dc.DrawRoundedRectangle(null, hoverPen, new Rect(x + 0.5, 0.5, Math.Max(0.5, w - 1), Math.Max(0.5, height - 1)), radius, radius);
                }
            }
        }

        private Brush ResolveSlotBrush(ModSlotState slot)
        {
            if (_allComplete) return Pass2Brush;

            switch (slot.Stage)
            {
                case SlotStage.Reading:
                case SlotStage.ReadDone:
                    return Pass1Brush;
                case SlotStage.Initializing:
                case SlotStage.InitDone:
                case SlotStage.InitAutoSkipped:
                    return Pass2Brush;
                default:
                    return EmptyBrush;
            }
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (_slots.Count == 0 || ActualWidth <= 1d) return;
            Point pt = e.GetPosition(this);
            int idx = (int)Math.Floor(pt.X / ActualWidth * _slots.Count);
            idx = Math.Max(0, Math.Min(_slots.Count - 1, idx));
            if (idx == _hoveredIndex) return;

            _hoveredIndex = idx;
            ModSlotState slot = _slots[idx];
            string name = string.IsNullOrEmpty(slot.ModName) ? ("MOD #" + (idx + 1)) : slot.ModName;
            string status;
            if (slot.Stage == SlotStage.Empty) status = "等待读取";
            else if (slot.Stage == SlotStage.Reading) status = "正在读取...";
            else if (slot.Stage == SlotStage.Initializing) status = "正在初始化...";
            else if (slot.HasRead && slot.HasInit) status = "读 " + FormatMs(slot.ReadMs) + " · 初 " + FormatMs(slot.InitMs);
            else if (slot.HasRead) status = "读 " + FormatMs(slot.ReadMs) + (slot.Stage == SlotStage.InitAutoSkipped ? " · 无需初始化" : "");
            else status = "已就绪";

            if (slot.HasError) status += " · 有错误";
            else if (slot.HasWarning) status += " · 有警告";

            _slotToolTip.Content = name + "  (" + status + ")";
            InvalidateVisual();
        }

        private void OnMouseLeave(object sender, MouseEventArgs e)
        {
            if (_hoveredIndex != -1)
            {
                _hoveredIndex = -1;
                InvalidateVisual();
            }
        }

        private static string FormatMs(long ms)
        {
            return ms < 1000L ? (ms + "ms") : ((ms / 1000.0d).ToString("0.00") + "s");
        }

        private static Brush Freeze(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
    }
}
