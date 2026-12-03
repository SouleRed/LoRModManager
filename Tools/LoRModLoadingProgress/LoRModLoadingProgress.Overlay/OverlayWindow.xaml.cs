using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace LoRModLoadingProgress.Overlay
{
    public partial class OverlayWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const uint MONITOR_DEFAULTTONEAREST = 2;

        private static readonly Color GoldColor = Color.FromRgb(214, 174, 104);
        private static readonly Color CrimsonColor = Color.FromRgb(224, 74, 88);
        private static readonly Color CrimsonSoftColor = Color.FromRgb(235, 120, 130);
        private static readonly Color AmberColor = Color.FromRgb(232, 178, 94);
        private static readonly Color ErrorColor = Color.FromRgb(240, 100, 108);
        private static readonly Color SuccessColor = Color.FromRgb(69, 186, 150);

        private static readonly Brush TimingNormalBarBrush = Freeze(new SolidColorBrush(Color.FromRgb(214, 174, 104)));
        private static readonly Brush TimingInitHeavyBarBrush = Freeze(new SolidColorBrush(Color.FromRgb(224, 74, 88)));
        private static readonly Brush TimingErrorBarBrush = Freeze(new SolidColorBrush(Color.FromRgb(240, 100, 108)));

        private readonly OverlaySettings _settings = new OverlaySettings();
        private readonly Process _gameProcess;
        private readonly bool _demoMode;
        private readonly bool _demoExpanded;
        private readonly bool _demoPass1;
        private readonly bool _demoLogs;
        private readonly ConcurrentQueue<ProgressEvent> _eventQueue = new ConcurrentQueue<ProgressEvent>();
        private readonly Dictionary<string, ModTimingAggregate> _modTimings = new Dictionary<string, ModTimingAggregate>(StringComparer.OrdinalIgnoreCase);
        private readonly ObservableCollection<TimingItemView> _topTimings = new ObservableCollection<TimingItemView>();
        private readonly ObservableCollection<LogItemView> _logs = new ObservableCollection<LogItemView>();

        private readonly Stopwatch _totalWatch = Stopwatch.StartNew();
        private readonly Stopwatch _eventWatch = Stopwatch.StartNew();
        private readonly DispatcherTimer _uiTimer;

        private ProgressEvent _latestProgress;
        private string _pipeError;
        private volatile bool _gameExited;
        private int _lastProgressSeq;
        private string _lastEventScopeKey;
        private double _targetProgress;
        private bool _sessionFinished;
        private bool _sessionFatal;
        private bool _drawerOpen;
        private bool _showingLogsTab;
        private int _errorCount;
        private int _warnCount;
        private DateTime? _autoCloseAt;
        private double _pulsePhase;

        public OverlayWindow(string pipeName, int gamePid, bool demoMode, bool demoExpanded, bool demoPass1, bool demoLogs)
        {
            InitializeComponent();
            _demoMode = demoMode;
            _demoExpanded = demoExpanded;
            _demoPass1 = demoPass1;
            _demoLogs = demoLogs;

            TimingsList.ItemsSource = _topTimings;
            LogsList.ItemsSource = _logs;
            UpdateTabVisuals();

            if (!_demoMode)
            {
                _gameProcess = OpenGameProcess(gamePid);
                if (_gameProcess == null)
                {
                    _gameExited = true;
                }
                else
                {
                    try
                    {
                        _gameProcess.EnableRaisingEvents = true;
                        _gameProcess.Exited += GameProcessExited;
                        _gameExited = _gameProcess.HasExited;
                    }
                    catch
                    {
                        _gameExited = true;
                    }
                }

                Thread pipeThread = new Thread(() => ReadPipe(pipeName))
                {
                    IsBackground = true,
                    Name = "LoR loading overlay pipe"
                };
                pipeThread.Start();
            }

            _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            _uiTimer.Tick += UiTimer_Tick;
            _uiTimer.Start();

            SourceInitialized += OverlayWindow_SourceInitialized;
            Loaded += OverlayWindow_Loaded;
            Closed += OverlayWindow_Closed;
        }

        private void OverlayWindow_SourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        }

        private void OverlayWindow_Loaded(object sender, RoutedEventArgs e)
        {
            PositionWindow();
            if (_demoMode) StartDemoSimulation();
        }

        private void OverlayWindow_Closed(object sender, EventArgs e)
        {
            _uiTimer.Stop();
            if (_gameProcess != null)
            {
                try { _gameProcess.Exited -= GameProcessExited; } catch { }
                _gameProcess.Dispose();
            }
        }

        private void PositionWindow()
        {
            Rect workArea = GetTargetMonitorWorkArea();
            if (_settings.HasPosition && IsVisibleOnAnyScreen(_settings.Left, _settings.Top, ActualWidth, ActualHeight))
            {
                Left = _settings.Left;
                Top = _settings.Top;
                return;
            }

            Left = Math.Round(workArea.Right - ActualWidth - 6);
            Top = Math.Round(workArea.Bottom - ActualHeight - 6);
        }

        private void ClampInsideWorkArea()
        {
            Rect workArea = GetTargetMonitorWorkArea();
            if (Top + ActualHeight > workArea.Bottom)
                Top = Math.Max(workArea.Top, Math.Round(workArea.Bottom - ActualHeight - 4));
            if (Left + ActualWidth > workArea.Right)
                Left = Math.Max(workArea.Left, Math.Round(workArea.Right - ActualWidth - 4));
        }

        private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                _settings.ClearPosition();
                PositionWindow();
                return;
            }

            if (e.LeftButton == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                    _settings.SavePosition(Left, Top);
                }
                catch { }
            }
        }

        private void DrawerToggleButton_Click(object sender, RoutedEventArgs e) => SetDrawerOpen(!_drawerOpen);

        private void IssueBadgeButton_Click(object sender, RoutedEventArgs e)
        {
            _showingLogsTab = true;
            UpdateTabVisuals();
            SetDrawerOpen(true);
        }

        private void TabTimingsButton_Click(object sender, RoutedEventArgs e)
        {
            _showingLogsTab = false;
            UpdateTabVisuals();
        }

        private void TabLogsButton_Click(object sender, RoutedEventArgs e)
        {
            _showingLogsTab = true;
            UpdateTabVisuals();
        }

        private void CopyLogsButton_Click(object sender, RoutedEventArgs e)
        {
            if (_logs.Count == 0) return;
            try
            {
                StringBuilder sb = new StringBuilder();
                foreach (LogItemView item in _logs)
                {
                    sb.Append('[').Append(item.LevelTag).Append("] ");
                    if (!string.IsNullOrEmpty(item.Source)) sb.Append('(').Append(item.Source).Append(") ");
                    sb.Append(item.Category);
                    if (item.RepeatCount > 1) sb.Append(" x").Append(item.RepeatCount);
                    sb.AppendLine();
                    if (item.RawMessages != null && item.RawMessages.Count > 0)
                    {
                        foreach (string raw in item.RawMessages)
                            sb.Append("  -> ").AppendLine(raw);
                    }
                    else
                    {
                        sb.Append("  -> ").AppendLine(item.RawMessage);
                    }
                }
                Clipboard.SetText(sb.ToString());
                CopyLogsText.Text = "已复制";
            }
            catch { }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

        private void SetDrawerOpen(bool open)
        {
            _drawerOpen = open;
            DiagnosticsDrawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            DrawerToggleText.Text = open ? "▴" : "▾";
            if (open)
            {
                _autoCloseAt = null;
                Dispatcher.BeginInvoke(new Action(ClampInsideWorkArea), DispatcherPriority.Loaded);
            }
        }

        private void UpdateTabVisuals()
        {
            TimingsPanel.Visibility = _showingLogsTab ? Visibility.Collapsed : Visibility.Visible;
            LogsPanel.Visibility = _showingLogsTab ? Visibility.Visible : Visibility.Collapsed;
            CopyLogsButton.Visibility = _showingLogsTab && _logs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            TabTimingsButton.Background = !_showingLogsTab ? new SolidColorBrush(Color.FromRgb(38, 43, 57)) : Brushes.Transparent;
            TabTimingsButton.Foreground = !_showingLogsTab ? new SolidColorBrush(Color.FromRgb(243, 245, 249)) : new SolidColorBrush(Color.FromRgb(142, 150, 168));
            TabLogsButton.Background = _showingLogsTab ? new SolidColorBrush(Color.FromRgb(38, 43, 57)) : Brushes.Transparent;
            TabLogsButton.Foreground = _showingLogsTab ? new SolidColorBrush(Color.FromRgb(243, 245, 249)) : new SolidColorBrush(Color.FromRgb(142, 150, 168));
        }

        private void UiTimer_Tick(object sender, EventArgs e)
        {
            if (!_demoMode && _gameExited)
            {
                Close();
                return;
            }

            if (_autoCloseAt.HasValue && DateTime.UtcNow >= _autoCloseAt.Value && !_drawerOpen)
            {
                Close();
                return;
            }

            while (_eventQueue.TryDequeue(out ProgressEvent evt))
            {
                ApplyDiscreteEvent(evt);
            }

            ProgressEvent latest = Interlocked.Exchange(ref _latestProgress, null);
            if (latest != null && latest.Seq >= _lastProgressSeq)
            {
                _lastProgressSeq = latest.Seq;
                ApplyProgressSnapshot(latest);
            }

            string pipeErr = Interlocked.Exchange(ref _pipeError, null);
            if (pipeErr != null && !_sessionFinished)
            {
                SetStatusAccent(ErrorColor);
                PhaseCountText.Text = "连接中断";
                PhaseCountText.Foreground = new SolidColorBrush(ErrorColor);
                DetailSeparator.Visibility = Visibility.Visible;
                ActionDetailText.Text = pipeErr;
            }

            if (!_sessionFinished && !_demoMode)
            {
                TotalTimeText.Text = "总计 " + FormatClock(_totalWatch.Elapsed);

                TimeSpan currentSpan = _eventWatch.Elapsed;
                if (currentSpan.TotalSeconds >= 3.0d)
                {
                    SlowCurrentTimeText.Visibility = Visibility.Visible;
                    SlowCurrentTimeText.Text = "当前 " + FormatClock(currentSpan);
                }
                else
                {
                    SlowCurrentTimeText.Visibility = Visibility.Collapsed;
                }
            }

            if (!_sessionFinished)
            {
                _pulsePhase += 0.14d;
                double pulse01 = 0.5d + 0.5d * Math.Sin(_pulsePhase);
                StatusDotGlow.Opacity = 0.28d + 0.45d * pulse01;
            }
            else
            {
                StatusDotGlow.Opacity = 0.35d;
            }
        }

        private void ApplyProgressSnapshot(ProgressEvent evt)
        {
            if (evt.ModCount > 0) SegmentedBar.EnsureSlotCount(evt.ModCount);

            double nextTarget = Math.Max(0d, Math.Min(1d, evt.Progress / 10000.0d));
            if (nextTarget > _targetProgress) _targetProgress = nextTarget;
            PercentText.Text = ((int)Math.Round(_targetProgress * 100d)) + "%";

            string phaseCount;
            string actionDetail;
            string eventScopeKey;

            if (evt.Phase == "INIT")
            {
                phaseCount = evt.InitCount > 0 ? ("初始化 " + evt.InitIndex + "/" + evt.InitCount) : "初始化";
                actionDetail = ShortenInitializerName(!string.IsNullOrWhiteSpace(evt.Detail) ? evt.Detail : evt.Stage);
                eventScopeKey = "INIT|" + evt.ModSlot + "|" + evt.Detail;

                if (evt.ModSlot >= 0) SegmentedBar.MarkInitializing(evt.ModSlot, evt.ModName);
                else SegmentedBar.MarkAllReadDone();

                if (!_sessionFinished)
                {
                    SetStatusAccent(CrimsonColor);
                    PhaseCountText.Foreground = new SolidColorBrush(CrimsonSoftColor);
                }
            }
            else if (evt.Phase == "DONE")
            {
                phaseCount = "完成";
                actionDetail = evt.Detail ?? string.Empty;
                eventScopeKey = "DONE";
            }
            else
            {
                phaseCount = evt.ModCount > 0 ? ("读取 " + evt.ModIndex + "/" + evt.ModCount) : "读取";
                actionDetail = BuildReadActionSummary(evt.Stage, evt.Detail);
                // Keep current-item timer scoped to the whole MOD so fast XML sub-steps don't reset it
                eventScopeKey = "READ|" + evt.ModSlot + "|" + evt.ModId;

                if (evt.ModSlot >= 0) SegmentedBar.MarkReading(evt.ModSlot, evt.ModName);

                if (!_sessionFinished)
                {
                    SetStatusAccent(GoldColor);
                    PhaseCountText.Foreground = new SolidColorBrush(GoldColor);
                }
            }

            if (eventScopeKey != _lastEventScopeKey)
            {
                _lastEventScopeKey = eventScopeKey;
                _eventWatch.Restart();
                if (!_demoMode) SlowCurrentTimeText.Visibility = Visibility.Collapsed;
            }

            ModNameText.Text = string.IsNullOrEmpty(evt.ModName) ? "正在加载 MOD" : evt.ModName;
            PhaseCountText.Text = phaseCount;
            bool hasAction = !string.IsNullOrWhiteSpace(actionDetail);
            DetailSeparator.Visibility = hasAction ? Visibility.Visible : Visibility.Collapsed;
            ActionDetailText.Text = hasAction ? actionDetail : string.Empty;

            UpdateIssueBadges(evt.ErrorCount, evt.WarnCount);
        }

        private static string BuildReadActionSummary(string stage, string detail)
        {
            if (string.IsNullOrWhiteSpace(stage)) return detail ?? string.Empty;
            if (string.Equals(stage, "读取 MOD 内容", StringComparison.Ordinal))
                return detail ?? string.Empty;
            if (string.IsNullOrWhiteSpace(detail)) return stage;
            return stage + " (" + detail + ")";
        }

        private static string ShortenInitializerName(string fullName)
        {
            if (string.IsNullOrWhiteSpace(fullName)) return string.Empty;
            int lastDot = fullName.LastIndexOf('.');
            return lastDot >= 0 && lastDot + 1 < fullName.Length ? fullName.Substring(lastDot + 1) : fullName;
        }

        private void ApplyDiscreteEvent(ProgressEvent evt)
        {
            if (evt.Type == "init_plan")
            {
                int[] counts = ParseIntList(evt.SlotInitCounts);
                if (counts.Length > 0) SegmentedBar.ConfigureInitPlan(counts);
                return;
            }

            if (evt.Type == "item_done")
            {
                if (evt.Phase == "INIT")
                    SegmentedBar.MarkInitDone(evt.ModSlot, evt.ModName, evt.DurationMs, evt.Failed);
                else
                    SegmentedBar.MarkReadDone(evt.ModSlot, evt.ModName, evt.DurationMs, evt.Failed);

                RecordAggregatedTiming(evt);
                return;
            }

            if (evt.Type == "log")
            {
                LogItemView item = LogFormatter.CreateItem(evt);
                if (evt.ModSlot >= 0) SegmentedBar.MarkSlotIssue(evt.ModSlot, item.IsWarning);
                AddOrMergeLog(item);
                UpdateIssueBadges(Math.Max(_errorCount, evt.ErrorCount), Math.Max(_warnCount, evt.WarnCount));
                if (_showingLogsTab) CopyLogsButton.Visibility = Visibility.Visible;
                return;
            }

            if (evt.Type == "complete" || evt.Type == "fatal")
            {
                _sessionFinished = true;
                _sessionFatal = evt.Type == "fatal";
                _totalWatch.Stop();
                _eventWatch.Stop();
                SlowCurrentTimeText.Visibility = Visibility.Collapsed;
                UpdateIssueBadges(Math.Max(_errorCount, evt.ErrorCount), Math.Max(_warnCount, evt.WarnCount));

                if (!_sessionFatal)
                {
                    _targetProgress = 1.0d;
                    PercentText.Text = "100%";
                    SegmentedBar.MarkAllComplete();

                    ModNameText.Text = _errorCount > 0 ? ("MOD 加载完成（含 " + _errorCount + " 项错误）") : "MOD 加载完成";
                    PhaseCountText.Text = "完成";
                    PhaseCountText.Foreground = new SolidColorBrush(_errorCount > 0 ? AmberColor : SuccessColor);
                    SetStatusAccent(_errorCount > 0 ? AmberColor : SuccessColor);

                    ModTimingAggregate slowest = _modTimings.Values.OrderByDescending(x => x.TotalMs).FirstOrDefault();
                    DetailSeparator.Visibility = Visibility.Visible;
                    ActionDetailText.Text = slowest != null
                        ? ("最慢 MOD: " + slowest.ModName + " (" + FormatDuration(slowest.TotalMs) + ")")
                        : "准备进入图书馆";

                    TotalTimeText.Text = "总耗时 " + FormatDuration(evt.DurationMs > 0 ? evt.DurationMs : _totalWatch.ElapsedMilliseconds);

                    if (_errorCount == 0 && !_drawerOpen && !_demoMode)
                    {
                        _autoCloseAt = DateTime.UtcNow.AddMilliseconds(1100);
                    }
                }
                else
                {
                    SetStatusAccent(ErrorColor);
                    PhaseCountText.Text = "异常";
                    PhaseCountText.Foreground = new SolidColorBrush(ErrorColor);
                    ModNameText.Text = "MOD 加载流程中断";
                    DetailSeparator.Visibility = Visibility.Visible;
                    ActionDetailText.Text = string.IsNullOrEmpty(evt.Message) ? "发生致命异常" : evt.Message;
                    TotalTimeText.Text = "点击关闭";
                }
            }
        }

        private void RecordAggregatedTiming(ProgressEvent evt)
        {
            string key = !string.IsNullOrWhiteSpace(evt.ModId)
                ? evt.ModId
                : (!string.IsNullOrWhiteSpace(evt.ModName) ? evt.ModName : evt.Detail);
            if (string.IsNullOrWhiteSpace(key)) return;

            if (!_modTimings.TryGetValue(key, out ModTimingAggregate agg))
            {
                agg = new ModTimingAggregate
                {
                    Key = key,
                    ModName = !string.IsNullOrWhiteSpace(evt.ModName) ? evt.ModName : key
                };
                _modTimings[key] = agg;
            }
            else if (!string.IsNullOrWhiteSpace(evt.ModName))
            {
                agg.ModName = evt.ModName;
            }

            if (evt.Phase == "INIT")
            {
                long dur = Math.Max(0L, evt.DurationMs);
                agg.InitMs += dur;
                agg.InitCount++;
                if (dur >= agg.SlowestInitMs)
                {
                    agg.SlowestInitMs = dur;
                    agg.SlowestInitName = ShortenInitializerName(evt.Detail);
                }
            }
            else
            {
                agg.ReadMs = Math.Max(0L, evt.DurationMs);
                agg.HasRead = true;
            }

            if (evt.Failed) agg.Failed = true;
            RefreshTopTimings();
        }

        private void RefreshTopTimings()
        {
            TimingsEmptyText.Visibility = _modTimings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            List<ModTimingAggregate> ordered = _modTimings.Values
                .OrderByDescending(x => x.TotalMs)
                .Take(12)
                .ToList();

            long maxMs = ordered.Count > 0 ? Math.Max(1L, ordered[0].TotalMs) : 1L;
            double maxBarWidth = 428.0d;

            _topTimings.Clear();
            for (int i = 0; i < ordered.Count; i++)
            {
                ModTimingAggregate agg = ordered[i];
                string breakdown;
                if (agg.InitCount > 1)
                {
                    string initPart = agg.InitCount + " 项初始化 " + FormatDuration(agg.InitMs);
                    if (!string.IsNullOrEmpty(agg.SlowestInitName))
                        initPart += " · 最慢 " + agg.SlowestInitName + " " + FormatDuration(agg.SlowestInitMs);
                    breakdown = agg.HasRead ? ("读取 " + FormatDuration(agg.ReadMs) + " · " + initPart) : initPart;
                }
                else if (agg.HasRead && agg.InitCount == 1)
                {
                    breakdown = "读取 " + FormatDuration(agg.ReadMs) + "  ·  初始化 " + FormatDuration(agg.InitMs);
                }
                else if (agg.InitCount == 1)
                {
                    breakdown = "仅初始化 " + FormatDuration(agg.InitMs);
                }
                else
                {
                    breakdown = "仅读取资源（无代码初始化）";
                }

                Brush barBrush = agg.Failed
                    ? TimingErrorBarBrush
                    : (agg.InitMs >= agg.ReadMs ? TimingInitHeavyBarBrush : TimingNormalBarBrush);

                _topTimings.Add(new TimingItemView
                {
                    ModName = agg.ModName,
                    BreakdownText = breakdown,
                    DurationText = FormatDuration(agg.TotalMs),
                    BarWidth = Math.Max(12d, maxBarWidth * (agg.TotalMs / (double)maxMs)),
                    BarBrush = barBrush
                });
            }
        }

        private void AddOrMergeLog(LogItemView item)
        {
            LogsEmptyText.Visibility = Visibility.Collapsed;
            for (int i = 0; i < _logs.Count; i++)
            {
                if (string.Equals(_logs[i].GroupKey, item.GroupKey, StringComparison.Ordinal))
                {
                    LogItemView existing = _logs[i];
                    LogFormatter.MergeInto(existing, item);
                    _logs[i] = existing;
                    return;
                }
            }
            _logs.Add(item);
        }

        private static int[] ParseIntList(string csv)
        {
            if (string.IsNullOrWhiteSpace(csv)) return new int[0];
            string[] parts = csv.Split(',');
            int[] result = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                int.TryParse(parts[i].Trim(), out result[i]);
            }
            return result;
        }

        private void UpdateIssueBadges(int errors, int warns)
        {
            _errorCount = Math.Max(_errorCount, errors);
            _warnCount = Math.Max(_warnCount, warns);
            int total = _errorCount + _warnCount;
            TabLogsButton.Content = "问题日志 (" + total + ")";

            if (total <= 0)
            {
                IssueBadgeButton.Visibility = Visibility.Collapsed;
                return;
            }

            IssueBadgeButton.Visibility = Visibility.Visible;
            if (_errorCount > 0 && _warnCount > 0)
                IssueBadgeText.Text = _errorCount + "错·" + _warnCount + "警";
            else if (_errorCount > 0)
                IssueBadgeText.Text = _errorCount + " 错";
            else
                IssueBadgeText.Text = _warnCount + " 警";

            if (_errorCount > 0)
            {
                IssueBadgeButton.Background = new SolidColorBrush(Color.FromRgb(42, 29, 34));
                IssueBadgeButton.BorderBrush = new SolidColorBrush(Color.FromRgb(92, 48, 56));
                IssueBadgeButton.Foreground = new SolidColorBrush(Color.FromRgb(243, 132, 139));
            }
            else
            {
                IssueBadgeButton.Background = new SolidColorBrush(Color.FromRgb(43, 35, 22));
                IssueBadgeButton.BorderBrush = new SolidColorBrush(Color.FromRgb(102, 78, 35));
                IssueBadgeButton.Foreground = new SolidColorBrush(AmberColor);
            }
        }

        private void SetStatusAccent(Color color)
        {
            StatusDotCore.Fill = new SolidColorBrush(color);
            StatusDotGlow.Fill = new SolidColorBrush(Color.FromArgb(110, color.R, color.G, color.B));
        }

        private void ReadPipe(string pipeName)
        {
            try
            {
                using (NamedPipeClientStream client = new NamedPipeClientStream(".", pipeName, PipeDirection.In))
                {
                    client.Connect(30000);
                    using (StreamReader reader = new StreamReader(client, Encoding.UTF8))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            ProgressEvent evt = ProgressEvent.Parse(line);
                            if (evt == null) continue;
                            if (evt.Type == "progress" || evt.Type == "start")
                                Interlocked.Exchange(ref _latestProgress, evt);
                            else
                                _eventQueue.Enqueue(evt);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Interlocked.Exchange(ref _pipeError, ex.Message);
            }
        }

        private void StartDemoSimulation()
        {
            string[] names =
            {
                "BaseMod", "LS_Framework", "LeRougeEtLeNoir", "SouleTheHead", "SouleArcaeaMod",
                "皮肤合集 · 无代码包", "西西弗斯百货 · 裁缝之王", "SampleBrokenMod", "RedDice",
                "LiuYe_4.0", "SouleTool", "LibraryBGM_Pack"
            };

            SegmentedBar.EnsureSlotCount(names.Length);

            if (_demoPass1)
            {
                for (int i = 0; i < 7; i++)
                {
                    ApplyDiscreteEvent(new ProgressEvent { Type = "item_done", Phase = "READ", ModSlot = i, ModId = "m" + i, ModName = names[i], DurationMs = 180 + i * 95 });
                }
                ApplyProgressSnapshot(new ProgressEvent
                {
                    Seq = 1,
                    Type = "progress",
                    Progress = 2600,
                    Phase = "READ",
                    ModSlot = 7,
                    ModIndex = 8,
                    ModCount = names.Length,
                    ModId = "m7",
                    ModName = names[7],
                    Stage = "美术资源 · 角色皮肤",
                    Detail = "Skins"
                });
                TotalTimeText.Text = "总计 00:04";
                return;
            }

            // Pass 2 demo: all 12 read (dark gold), slots 0..5 covered bright crimson, slot 6 pulsing
            long[] readDurations = { 510, 290, 920, 440, 310, 680, 460, 220, 380, 520, 190, 240 };
            for (int i = 0; i < names.Length; i++)
            {
                ApplyDiscreteEvent(new ProgressEvent { Type = "item_done", Phase = "READ", ModSlot = i, ModId = "m" + i, ModName = names[i], DurationMs = readDurations[i] });
            }

            ApplyDiscreteEvent(new ProgressEvent { Type = "item_done", Phase = "INIT", ModSlot = 0, ModId = "m0", ModName = names[0], DurationMs = 3420 });
            ApplyDiscreteEvent(new ProgressEvent { Type = "item_done", Phase = "INIT", ModSlot = 1, ModId = "m1", ModName = names[1], DurationMs = 420 });
            ApplyDiscreteEvent(new ProgressEvent { Type = "item_done", Phase = "INIT", ModSlot = 2, ModId = "m2", ModName = names[2], DurationMs = 1280 });
            ApplyDiscreteEvent(new ProgressEvent { Type = "item_done", Phase = "INIT", ModSlot = 3, ModId = "m3", ModName = names[3], DurationMs = 890 });
            ApplyDiscreteEvent(new ProgressEvent { Type = "item_done", Phase = "INIT", ModSlot = 4, ModId = "m4", ModName = names[4], DurationMs = 310 });

            // Logs (with repeated warning folded x3 + 1 error)
            for (int r = 0; r < 3; r++)
                ApplyDiscreteEvent(new ProgressEvent { Type = "log", Phase = "READ", Level = "warn", ModSlot = 4, ModId = "m4", ModName = names[4], Message = "Aleady Exists : DiceCardSelfAbility_PowerUp2", WarnCount = r + 1 });
            ApplyDiscreteEvent(new ProgressEvent { Type = "log", Phase = "READ", Level = "error", ModSlot = 7, ModId = "m7", ModName = names[7], Message = "card info: Object reference not set to an instance of an object.", ErrorCount = 1, WarnCount = 3 });

            ApplyProgressSnapshot(new ProgressEvent
            {
                Seq = 10,
                Type = "progress",
                Progress = 6800,
                Phase = "INIT",
                ModSlot = 6,
                ModIndex = names.Length,
                ModCount = names.Length,
                InitIndex = 6,
                InitCount = 9,
                ModId = "m6",
                ModName = names[6],
                Stage = "执行 MOD 初始化",
                Detail = "CaiFengZhiKing.CaiFengKing_Initializer",
                ErrorCount = 1,
                WarnCount = 3
            });

            SlowCurrentTimeText.Visibility = Visibility.Visible;
            SlowCurrentTimeText.Text = "当前 00:05";
            TotalTimeText.Text = "总计 00:14";

            if (_demoLogs)
            {
                _showingLogsTab = true;
                UpdateTabVisuals();
            }
            if (_demoExpanded) SetDrawerOpen(true);
        }

        private static Process OpenGameProcess(int gamePid)
        {
            try { return Process.GetProcessById(gamePid); }
            catch { return null; }
        }

        private void GameProcessExited(object sender, EventArgs e) => _gameExited = true;

        private static string FormatClock(TimeSpan span)
        {
            return span.TotalHours >= 1d ? span.ToString(@"hh\:mm\:ss") : span.ToString(@"mm\:ss");
        }

        private static string FormatDuration(long ms)
        {
            if (ms < 1000L) return ms + " ms";
            if (ms < 60000L) return (ms / 1000.0d).ToString("0.00") + " s";
            TimeSpan span = TimeSpan.FromMilliseconds(ms);
            return ((int)span.TotalMinutes) + "m " + span.Seconds.ToString("00") + "s";
        }

        private static Brush Freeze(SolidColorBrush b)
        {
            b.Freeze();
            return b;
        }

        private Rect GetTargetMonitorWorkArea()
        {
            try
            {
                IntPtr gameHwnd = _gameProcess?.MainWindowHandle ?? IntPtr.Zero;
                IntPtr monitor = gameHwnd != IntPtr.Zero
                    ? MonitorFromWindow(gameHwnd, MONITOR_DEFAULTTONEAREST)
                    : MonitorFromPoint(new NativePoint { X = 0, Y = 0 }, MONITOR_DEFAULTTONEAREST);

                NativeMonitorInfo info = new NativeMonitorInfo { cbSize = Marshal.SizeOf(typeof(NativeMonitorInfo)) };
                if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
                {
                    PresentationSource source = PresentationSource.FromVisual(this);
                    Matrix toDip = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
                    Point tl = toDip.Transform(new Point(info.rcWork.Left, info.rcWork.Top));
                    Point br = toDip.Transform(new Point(info.rcWork.Right, info.rcWork.Bottom));
                    return new Rect(tl, br);
                }
            }
            catch { }
            return SystemParameters.WorkArea;
        }

        private static bool IsVisibleOnAnyScreen(double left, double top, double width, double height)
        {
            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vRight = vLeft + SystemParameters.VirtualScreenWidth;
            double vBottom = vTop + SystemParameters.VirtualScreenHeight;
            return left + 60 >= vLeft && left <= vRight - 60 && top + 40 >= vTop && top <= vBottom - 40;
        }

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(NativePoint pt, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref NativeMonitorInfo lpmi);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left; public int Top; public int Right; public int Bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct NativeMonitorInfo
        {
            public int cbSize;
            public NativeRect rcMonitor;
            public NativeRect rcWork;
            public uint dwFlags;
        }
    }
}
