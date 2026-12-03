using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace LoRModLoadingProgress.Overlay
{
    internal sealed class OverlaySettings
    {
        private readonly string _filePath;

        internal bool HasPosition { get; private set; }
        internal double Left { get; private set; }
        internal double Top { get; private set; }

        internal OverlaySettings()
        {
            _filePath = ResolvePath();
            Load();
        }

        internal void SavePosition(double left, double top)
        {
            if (double.IsNaN(left) || double.IsInfinity(left) || double.IsNaN(top) || double.IsInfinity(top))
                return;

            HasPosition = true;
            Left = Math.Round(left, 1);
            Top = Math.Round(top, 1);

            if (string.IsNullOrEmpty(_filePath)) return;
            try
            {
                string dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string content = "left=" + Left.ToString(CultureInfo.InvariantCulture) + Environment.NewLine
                    + "top=" + Top.ToString(CultureInfo.InvariantCulture) + Environment.NewLine;
                File.WriteAllText(_filePath, content, new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        internal void ClearPosition()
        {
            HasPosition = false;
            if (string.IsNullOrEmpty(_filePath)) return;
            try
            {
                if (File.Exists(_filePath)) File.Delete(_filePath);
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
                double? left = null;
                double? top = null;
                foreach (string line in File.ReadLines(_filePath, Encoding.UTF8))
                {
                    int idx = line.IndexOf('=');
                    if (idx <= 0) continue;
                    string key = line.Substring(0, idx).Trim();
                    string val = line.Substring(idx + 1).Trim();
                    if (!double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
                        continue;
                    if (key == "left") left = num;
                    else if (key == "top") top = num;
                }
                if (left.HasValue && top.HasValue)
                {
                    Left = left.Value;
                    Top = top.Value;
                    HasPosition = true;
                }
            }
            catch
            {
            }
        }

        private static string ResolvePath()
        {
            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile))
                {
                    return Path.Combine(profile, "AppData", "LocalLow", "Project Moon", "LibraryOfRuina",
                        "LoRModLoadingProgress", "overlay.ini");
                }
            }
            catch
            {
            }
            return null;
        }
    }
}
