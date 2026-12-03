using HarmonyLib;
using System;
using UnityEngine;

namespace LoRModLoadingProgress
{
    public static class LoaderBootstrap
    {
        private const string HarmonyId = "SouleRed.LoRModLoadingProgress";
        private static readonly object Sync = new object();
        private static bool _initialized;
        internal static Harmony HarmonyInstance { get; private set; }

        public static void Initialize()
        {
            lock (Sync)
            {
                if (_initialized) return;
                if (!HasModLaunchArg()) return;
                _initialized = true;

                try
                {
                    HarmonyInstance = new Harmony(HarmonyId);
                    HarmonyInstance.PatchAll(typeof(LoaderBootstrap).Assembly);
                    Debug.Log("[LoRModLoadingProgress] Initialized.");
                }
                catch (Exception ex)
                {
                    _initialized = false;
                    Debug.LogError("[LoRModLoadingProgress] Initialization failed: " + ex);
                    throw;
                }
            }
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
