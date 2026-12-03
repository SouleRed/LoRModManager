using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace LoRModLoadingProgress.Overlay
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            EnablePerMonitorDpi();
            base.OnStartup(e);

            string[] args = e.Args ?? new string[0];
            bool demoMode = HasFlag(args, "--demo");
            bool demoExpanded = HasFlag(args, "--expanded");
            bool demoPass1 = HasFlag(args, "--pass1");
            bool demoLogs = HasFlag(args, "--logs");
            string pipe = GetArgument(args, "--pipe");
            int.TryParse(GetArgument(args, "--pid"), out int pid);

            if (!demoMode && (string.IsNullOrEmpty(pipe) || pid <= 0))
            {
                Shutdown();
                return;
            }

            OverlayWindow window = new OverlayWindow(pipe, pid, demoMode, demoExpanded, demoPass1, demoLogs);
            MainWindow = window;
            window.Show();
        }

        private static bool HasFlag(string[] args, string flag)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static string GetArgument(string[] args, string name)
        {
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            }
            return null;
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
