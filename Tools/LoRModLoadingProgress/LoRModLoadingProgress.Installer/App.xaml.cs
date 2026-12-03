using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace LoRModLoadingProgress.Installer
{
    public partial class App : Application
    {
        private string _payloadDirectory;

        protected override void OnStartup(StartupEventArgs e)
        {
            EnablePerMonitorDpi();
            base.OnStartup(e);

            bool demoMode = false;
            string[] args = e.Args ?? new string[0];
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--demo", StringComparison.OrdinalIgnoreCase))
                {
                    demoMode = true;
                    break;
                }
            }

            try
            {
                if (!demoMode)
                {
                    _payloadDirectory = PayloadArchive.Extract();
                }

                InstallerWindow window = new InstallerWindow(_payloadDirectory, demoMode);
                MainWindow = window;
                window.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show("安装器启动失败。\r\n\r\n" + ex.Message, "LoRModLoadingProgress",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                if (!string.IsNullOrEmpty(_payloadDirectory) && Directory.Exists(_payloadDirectory))
                    Directory.Delete(_payloadDirectory, true);
            }
            catch { }
            base.OnExit(e);
        }

        private static void EnablePerMonitorDpi()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; } catch { }
            try { if (SetProcessDpiAwareness(2) == 0) return; } catch { }
            try { SetProcessDPIAware(); } catch { }
        }

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();
    }
}
