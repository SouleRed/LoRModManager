using BepInEx;
using System;

namespace LoRModLoadingProgress.BepInExAdapter
{
    [BepInPlugin("SouleRed.LoRModLoadingProgress", "Library of Ruina Mod Loading Progress", "0.6.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private void Awake()
        {
            if (!HasModLaunchArg()) return;
            LoaderBootstrap.Initialize();
        }

        private static bool HasModLaunchArg()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "-mod", StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch
            {
                return true;
            }
            return false;
        }
    }
}
