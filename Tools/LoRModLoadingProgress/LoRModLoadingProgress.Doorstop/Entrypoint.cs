using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace Doorstop
{
    public static class Entrypoint
    {
        private static readonly object Sync = new object();
        private static readonly HashSet<string> LocalAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "LoRModLoadingProgress.Core",
            "0Harmony",
            "MonoMod.RuntimeDetour",
            "MonoMod.Utils",
            "Mono.Cecil",
            "Mono.Cecil.Mdb",
            "Mono.Cecil.Pdb",
            "Mono.Cecil.Rocks"
        };
        private static bool _started;
        private static bool _initializing;
        private static bool _initialized;
        private static bool _failed;
        private static string _root;

        public static void Start()
        {
            if (!HasModLaunchArg()) return;

            lock (Sync)
            {
                if (_started) return;
                _started = true;
                _root = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;
                AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            }
            TryInitialize();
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

        private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
        {
            if (args?.LoadedAssembly != null &&
                string.Equals(args.LoadedAssembly.GetName().Name, "Assembly-CSharp", StringComparison.Ordinal))
            {
                TryInitialize();
                return;
            }
            TryInitialize();
        }

        private static void TryInitialize()
        {
            lock (Sync)
            {
                if (_initialized || _initializing || _failed || !IsLoaded("Assembly-CSharp")) return;
                _initializing = true;
            }

            bool succeeded = false;
            try
            {
                foreach (string name in LocalAssemblies)
                {
                    string path = Path.Combine(_root, name + ".dll");
                    if (!File.Exists(path)) throw new FileNotFoundException("Required standalone dependency was not found.", path);
                }
                Assembly core = Assembly.LoadFrom(Path.Combine(_root, "LoRModLoadingProgress.Core.dll"));
                Type bootstrap = core.GetType("LoRModLoadingProgress.LoaderBootstrap", true);
                bootstrap.GetMethod("Initialize", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
                succeeded = true;
                Log("Initialized standalone loader.");
            }
            catch (Exception ex)
            {
                Log("Initialization failed: " + ex);
            }
            finally
            {
                lock (Sync)
                {
                    _initializing = false;
                    _initialized = succeeded;
                    _failed = !succeeded;
                    AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
                    // Keep AssemblyResolve attached on success because dynamic Harmony patching
                    // during CallAllInitializer may lazily resolve MonoMod/Cecil assemblies.
                    if (!succeeded)
                    {
                        AppDomain.CurrentDomain.AssemblyResolve -= ResolveAssembly;
                    }
                }
            }
        }

        private static bool IsLoaded(string name)
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                if (assemblies[i].GetName().Name == name) return true;
            }
            return false;
        }

        private static Assembly ResolveAssembly(object sender, ResolveEventArgs args)
        {
            try
            {
                string name = new AssemblyName(args.Name).Name;
                if (!LocalAssemblies.Contains(name)) return null;
                string path = Path.Combine(_root, name + ".dll");
                return File.Exists(path) ? Assembly.LoadFrom(path) : null;
            }
            catch
            {
                return null;
            }
        }

        private static void Log(string message)
        {
            try
            {
                File.AppendAllText(Path.Combine(_root, "LoRModLoadingProgress.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + Environment.NewLine);
            }
            catch
            {
            }
        }
    }
}
