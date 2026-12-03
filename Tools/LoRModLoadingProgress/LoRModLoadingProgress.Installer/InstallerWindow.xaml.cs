using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace LoRModLoadingProgress.Installer
{
    public partial class InstallerWindow : Window
    {
        private static readonly Color AccentColor = Color.FromRgb(224, 74, 88);
        private static readonly Color SuccessColor = Color.FromRgb(69, 186, 150);
        private static readonly Color WarningColor = Color.FromRgb(230, 164, 76);
        private static readonly Color InfoBlueColor = Color.FromRgb(106, 169, 232);
        private static readonly Color ErrorColor = Color.FromRgb(240, 100, 108);
        private static readonly Color MutedColor = Color.FromRgb(125, 133, 152);

        private readonly string _payloadRoot;
        private readonly bool _demoMode;
        private readonly string _packageVersion;
        private GameEnvironmentInfo _currentEnv;
        private double _progressRatio;
        private bool _busy;

        public InstallerWindow(string payloadRoot, bool demoMode)
        {
            InitializeComponent();
            _payloadRoot = payloadRoot;
            _demoMode = demoMode;
            _packageVersion = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            VersionBadgeText.Text = "v" + _packageVersion;

            Loaded += InstallerWindow_Loaded;
        }

        private void InstallerWindow_Loaded(object sender, RoutedEventArgs e)
        {
            List<string> games = InstallerEngine.FindGameDirectories();
            if (games.Count > 0)
            {
                PathTextBox.Text = games[0];
                SetStatus(games.Count == 1 ? "已从 Steam 自动定位游戏目录" : "检测到多个游戏目录，当前使用第一项", MutedColor);
            }
            else if (_demoMode)
            {
                PathTextBox.Text = @"E:\GAME\STEAM\steamapps\common\Library Of Ruina";
            }
            else
            {
                SetStatus("未自动找到游戏目录，请手动浏览选择", WarningColor);
            }

            UpdateModeHint();
            RefreshEnvironment();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_busy) Close();
        }

        private void PathTextBox_LostFocus(object sender, RoutedEventArgs e) => RefreshEnvironment();

        private void PathTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) RefreshEnvironment();
        }

        private void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            string initial = Directory.Exists(PathTextBox.Text) ? PathTextBox.Text : string.Empty;
            string picked = FolderPicker.PickFolder(hwnd, "选择 Library Of Ruina 游戏根目录", initial);
            if (string.IsNullOrWhiteSpace(picked)) return;
            PathTextBox.Text = picked;
            RefreshEnvironment();
        }

        private void OpenDirButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string dir = PathTextBox.Text?.Trim().Trim('"');
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
                }
            }
            catch { }
        }

        private void ModeRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            UpdateModeHint();
        }

        private void ProgressTrack_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateProgressBar();

        private void RefreshEnvironment()
        {
            UninstallConfirmBar.Visibility = Visibility.Collapsed;
            _currentEnv = null;

            string path = PathTextBox.Text?.Trim().Trim('"');
            OpenDirButton.IsEnabled = !string.IsNullOrEmpty(path) && Directory.Exists(path);

            if (!InstallerEngine.IsGameDirectory(path))
            {
                SetEnvStatus(string.IsNullOrWhiteSpace(path) ? "尚未选择有效的游戏目录" : "该目录不是《废墟图书馆》游戏根目录", ErrorColor);
                InstalledBadgeText.Text = string.Empty;
                InstallButton.Content = "立即安装";
                InstallButton.IsEnabled = false;
                UninstallButton.IsEnabled = false;
                return;
            }

            try
            {
                _currentEnv = InstallerEngine.Inspect(path);
                if (_currentEnv.Kind == GameEnvironmentKind.BepInEx)
                {
                    SetEnvStatus("当前环境：BepInEx 活动入口（推荐安装 BepInEx 插件版）", SuccessColor);
                }
                else if (_currentEnv.Kind == GameEnvironmentKind.Standalone)
                {
                    SetEnvStatus("当前环境：Standalone 独立入口", InfoBlueColor);
                }
                else if (_currentEnv.Kind == GameEnvironmentKind.None)
                {
                    SetEnvStatus(_currentEnv.BepInExInstalled
                        ? "检测到已安装 BepInEx 但入口未启用，自动模式将恢复并安装 BepInEx 版"
                        : "未检测到活动 Doorstop 入口，自动模式将安装 Standalone 版", WarningColor);
                }
                else
                {
                    SetEnvStatus("检测到不受支持的 Doorstop 入口：" + _currentEnv.DoorstopTarget, ErrorColor);
                }

                UpdateInstalledSummary();
                InstallButton.IsEnabled = _currentEnv.Kind != GameEnvironmentKind.Unsupported;
                UninstallButton.IsEnabled = _currentEnv.HasAnyInstallation;
                UpdateModeHint();
            }
            catch (Exception ex)
            {
                SetEnvStatus(ex.Message, ErrorColor);
                InstalledBadgeText.Text = string.Empty;
                InstallButton.IsEnabled = false;
                UninstallButton.IsEnabled = false;
            }
        }

        private void UpdateInstalledSummary()
        {
            if (_currentEnv == null || !_currentEnv.HasAnyInstallation)
            {
                InstalledBadgeText.Text = "未安装";
                InstalledBadgeText.Foreground = new SolidColorBrush(MutedColor);
                InstallButton.Content = "立即安装";
                return;
            }

            string modeLabel = _currentEnv.HasBepInExPlugin && _currentEnv.HasStandalonePlugin
                ? "BepInEx + Standalone"
                : _currentEnv.HasBepInExPlugin ? "BepInEx" : "Standalone";
            string ver = _currentEnv.ActiveInstalledVersion;

            if (string.IsNullOrEmpty(ver))
            {
                InstalledBadgeText.Text = "已安装（" + modeLabel + "）";
                InstalledBadgeText.Foreground = new SolidColorBrush(InfoBlueColor);
                InstallButton.Content = "更新至 " + _packageVersion;
            }
            else if (string.Equals(ver, _packageVersion, StringComparison.OrdinalIgnoreCase))
            {
                InstalledBadgeText.Text = "已安装 v" + ver + "（" + modeLabel + "）";
                InstalledBadgeText.Foreground = new SolidColorBrush(SuccessColor);
                InstallButton.Content = "重新安装";
            }
            else
            {
                InstalledBadgeText.Text = "已安装 v" + ver + "（" + modeLabel + "）→ 可更新";
                InstalledBadgeText.Foreground = new SolidColorBrush(WarningColor);
                InstallButton.Content = "更新至 " + _packageVersion;
            }
        }

        private void UpdateModeHint()
        {
            if (BepInExModeRadio.IsChecked == true)
            {
                ModeHintText.Text = "将插件安装至 BepInEx\\plugins\\LoRModLoadingProgress；若之前为 Standalone 会自动恢复或生成 BepInEx 入口并清理旧副本。";
            }
            else if (StandaloneModeRadio.IsChecked == true)
            {
                ModeHintText.Text = "通过 Unity Doorstop 直接加载进度条与独立依赖（不启动 BepInEx），切换前会自动备份已有 BepInEx 配置。";
            }
            else
            {
                string autoTarget = _currentEnv != null &&
                    (_currentEnv.Kind == GameEnvironmentKind.BepInEx || (_currentEnv.Kind == GameEnvironmentKind.None && _currentEnv.BepInExInstalled))
                    ? "当前将自动采用 BepInEx 插件模式。"
                    : "当前将自动采用 Standalone 独立模式。";
                ModeHintText.Text = "跟随当前游戏环境自动选择最合适的加载方式。" + autoTarget;
            }
        }

        private async void InstallButton_Click(object sender, RoutedEventArgs e)
        {
            UninstallConfirmBar.Visibility = Visibility.Collapsed;
            if (_demoMode)
            {
                SetProgress(1.0, SuccessColor);
                SetStatus("演示模式：已完成模拟安装", SuccessColor);
                return;
            }

            if (!InstallerEngine.IsGameDirectory(PathTextBox.Text))
            {
                SetStatus("请先选择有效的游戏目录", ErrorColor);
                return;
            }

            InstallerMode mode = BepInExModeRadio.IsChecked == true ? InstallerMode.BepInEx :
                StandaloneModeRadio.IsChecked == true ? InstallerMode.Standalone : InstallerMode.Auto;

            SetBusy(true);
            SetProgress(0.05, AccentColor);
            string targetPath = PathTextBox.Text;

            try
            {
                InstallResult result = await Task.Run(() => InstallerEngine.Install(_payloadRoot, targetPath, mode,
                    (percent, msg) => Dispatcher.Invoke(() =>
                    {
                        SetProgress(percent / 100.0d, AccentColor);
                        SetStatus(msg, Color.FromRgb(174, 182, 199));
                    })));

                SetProgress(1.0d, SuccessColor);
                string extra = result.CleanedOtherMode ? "，已清理旧模式残留" : string.Empty;
                if (result.GeneratedBepInExConfig) extra += "，已重建 BepInEx 入口";
                SetStatus("已完成 " + result.Mode + " 模式安装（v" + _packageVersion + extra + "）", SuccessColor);
                RefreshEnvironment();
            }
            catch (Exception ex)
            {
                SetProgress(1.0d, ErrorColor);
                SetStatus("安装失败：" + ex.Message, ErrorColor);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void UninstallButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || !InstallerEngine.IsGameDirectory(PathTextBox.Text)) return;
            UninstallConfirmBar.Visibility = Visibility.Visible;
        }

        private void CancelUninstallButton_Click(object sender, RoutedEventArgs e)
        {
            UninstallConfirmBar.Visibility = Visibility.Collapsed;
        }

        private async void ConfirmUninstallButton_Click(object sender, RoutedEventArgs e)
        {
            UninstallConfirmBar.Visibility = Visibility.Collapsed;
            if (_demoMode)
            {
                SetProgress(1.0, SuccessColor);
                SetStatus("演示模式：已完成模拟卸载", SuccessColor);
                return;
            }

            bool clearCache = ClearCacheCheckBox.IsChecked == true;
            string targetPath = PathTextBox.Text;

            SetBusy(true);
            SetProgress(0.05, WarningColor);

            try
            {
                UninstallResult result = await Task.Run(() => InstallerEngine.Uninstall(targetPath, clearCache,
                    (percent, msg) => Dispatcher.Invoke(() =>
                    {
                        SetProgress(percent / 100.0d, WarningColor);
                        SetStatus(msg, Color.FromRgb(174, 182, 199));
                    })));

                SetProgress(1.0d, SuccessColor);
                List<string> notes = new List<string>();
                if (result.RestoredBepInEx) notes.Add("已恢复 BepInEx 入口");
                if (result.ClearedUserCache) notes.Add("已清理用户缓存");
                string suffix = notes.Count > 0 ? "（" + string.Join("，", notes) + "）" : string.Empty;
                SetStatus("LoRModLoadingProgress 已卸载" + suffix, SuccessColor);
                RefreshEnvironment();
            }
            catch (Exception ex)
            {
                SetProgress(1.0d, ErrorColor);
                SetStatus("卸载失败：" + ex.Message, ErrorColor);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            PathTextBox.IsEnabled = !busy;
            BrowseButton.IsEnabled = !busy;
            AutoModeRadio.IsEnabled = !busy;
            BepInExModeRadio.IsEnabled = !busy;
            StandaloneModeRadio.IsEnabled = !busy;
            ClearCacheCheckBox.IsEnabled = !busy;
            InstallButton.IsEnabled = !busy && _currentEnv != null && _currentEnv.Kind != GameEnvironmentKind.Unsupported;
            UninstallButton.IsEnabled = !busy && _currentEnv != null && _currentEnv.HasAnyInstallation;
        }

        private void SetEnvStatus(string text, Color color)
        {
            EnvStatusDot.Fill = new SolidColorBrush(color);
            EnvStatusText.Text = text;
            EnvStatusText.Foreground = new SolidColorBrush(color);
        }

        private void SetStatus(string text, Color color)
        {
            StatusText.Text = text;
            StatusText.Foreground = new SolidColorBrush(color);
        }

        private void SetProgress(double ratio, Color color)
        {
            _progressRatio = Math.Max(0d, Math.Min(1d, ratio));
            BarGradStart.Color = color;
            BarGradEnd.Color = Color.FromRgb(
                (byte)Math.Min(255, color.R + 20),
                (byte)Math.Min(255, color.G + 18),
                (byte)Math.Min(255, color.B + 12));
            PercentText.Text = _progressRatio > 0d ? ((int)Math.Round(_progressRatio * 100d)) + "%" : string.Empty;
            UpdateProgressBar();
        }

        private void UpdateProgressBar()
        {
            double width = ProgressTrack.ActualWidth;
            if (width <= 1d) return;
            ProgressFill.Width = Math.Max(0d, Math.Min(width, width * _progressRatio));
        }
    }
}
