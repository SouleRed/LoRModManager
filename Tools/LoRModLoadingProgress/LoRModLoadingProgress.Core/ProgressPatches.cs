using HarmonyLib;
using Mod;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Debug = UnityEngine.Debug;

namespace LoRModLoadingProgress
{
    [HarmonyPatch(typeof(ModContentManager), nameof(ModContentManager.SetActiveContents))]
    internal static class SetActiveContentsProgressPatch
    {
        [HarmonyPrefix]
        private static void Prefix(List<ModContentInfo> targets) =>
            ObserverGuard.Run("start session", () => ProgressReporter.Start(targets));

        [HarmonyPostfix]
        private static void Postfix() =>
            ObserverGuard.Run("finish session", () => ProgressReporter.Finish(null));

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception)
        {
            if (__exception != null)
                ObserverGuard.Run("finish failed session", () => ProgressReporter.Finish(__exception));
            return __exception;
        }
    }

    [HarmonyPatch(typeof(ModContent), nameof(ModContent.LoadModContent))]
    internal static class LoadModContentProgressPatch
    {
        [HarmonyPrefix]
        private static void Prefix(ModContentInfo modContentInfo) =>
            ObserverGuard.Run("begin mod", () => ProgressReporter.BeginMod(modContentInfo));

        [HarmonyPostfix]
        private static void Postfix() =>
            ObserverGuard.Run("complete mod", () => ProgressReporter.CompleteMod(null));

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception)
        {
            if (__exception != null)
                ObserverGuard.Run("fail mod", () => ProgressReporter.CompleteMod(__exception));
            return __exception;
        }
    }

    [HarmonyPatch]
    internal static class ModContentStageProgressPatch
    {
        private sealed class StageDescriptor
        {
            internal readonly string DisplayName;
            internal readonly MethodInfo Method;
            internal readonly FieldInfo PathField;
            internal readonly Func<ModContentInfo, bool> IsExpected;
            internal readonly LoadingStageKind Kind;

            internal StageDescriptor(string methodName, string displayName, LoadingStageKind kind,
                string pathField = null, Func<ModContentInfo, bool> isExpected = null)
            {
                DisplayName = displayName;
                Kind = kind;
                Method = AccessTools.Method(typeof(ModContent), methodName);
                if (!string.IsNullOrEmpty(pathField)) PathField = AccessTools.Field(typeof(ModContent), pathField);
                IsExpected = isExpected;
            }
        }

        private static readonly StageDescriptor[] Stages =
        {
            new StageDescriptor("LoadStage", "配置数据 · 舞台", LoadingStageKind.Data,
                "_stageXmlPath", mod => mod?.invInfo?.fileInfo?.stageFile != null),
            new StageDescriptor("LoadEnemyUnit", "配置数据 · 敌方单位", LoadingStageKind.Data,
                "_enemyUnitXmlPath", mod => mod?.invInfo?.fileInfo?.enemyUnitFile != null),
            new StageDescriptor("LoadEquipLibrarianPage", "配置数据 · 司书核心书页", LoadingStageKind.Data,
                "_equipPageLibrarianXmlPath", mod => mod?.invInfo?.fileInfo?.librarianEquipPage != null),
            new StageDescriptor("LoadEquipEnemyPage", "配置数据 · 敌方核心书页", LoadingStageKind.Data,
                "_equipPageEnemyXmlPath", mod => mod?.invInfo?.fileInfo?.enemyEquipPage != null),
            new StageDescriptor("LoadCardDropTable", "配置数据 · 书页掉落表", LoadingStageKind.Data,
                "_cardDropTableXmlPath", mod => mod?.invInfo?.fileInfo?.cardDropTableFile != null),
            new StageDescriptor("LoadDropBook", "配置数据 · 掉落书籍", LoadingStageKind.Data,
                "_dropBookXmlPath", mod => mod?.invInfo?.fileInfo?.dropBookFile != null),
            new StageDescriptor("LoadCardInfo", "配置数据 · 战斗书页", LoadingStageKind.Data,
                "_cardInfoXmlPath", mod => mod?.invInfo?.fileInfo?.combatPageFile != null),
            new StageDescriptor("LoadDeck", "配置数据 · 敌方卡组", LoadingStageKind.Data,
                "_deckXmlPath", mod => mod?.invInfo?.fileInfo?.enemyDeckFile != null),
            new StageDescriptor("LoadDialog", "配置数据 · 战斗台词", LoadingStageKind.Data,
                "_dialogXmlPath", mod => mod?.invInfo?.fileInfo?.dialogFile != null),
            new StageDescriptor("LoadBookStory", "配置数据 · 书籍故事", LoadingStageKind.Data,
                "_bookStoryXmlPath", mod => mod?.invInfo?.fileInfo?.bookStoryFile != null),
            new StageDescriptor("LoadPassive", "配置数据 · 被动能力", LoadingStageKind.Data,
                "_passiveXmlPath", mod => mod?.invInfo?.fileInfo?.passiveFile != null),
            new StageDescriptor("LoadArtworks", "美术资源 · 战斗书页卡面", LoadingStageKind.Artwork),
            new StageDescriptor("LoadBookSkins", "美术资源 · 角色皮肤", LoadingStageKind.Skin),
            new StageDescriptor("LoadAssemblies", "程序集 · 扫描与能力注册", LoadingStageKind.Assembly)
        };

        private static readonly Dictionary<string, StageDescriptor> StagesByName = Stages
            .Where(stage => stage.Method != null)
            .ToDictionary(stage => stage.Method.Name, StringComparer.Ordinal);
        private static readonly FieldInfo ModInfoField = AccessTools.Field(typeof(ModContent), "_modInfo");

        private static IEnumerable<MethodBase> TargetMethods() =>
            StagesByName.Values.Select(stage => stage.Method);

        internal static int CountExpectedDataStages(ModContentInfo mod) =>
            Stages.Count(stage => stage.Kind == LoadingStageKind.Data
                && stage.Method != null
                && (stage.IsExpected == null || stage.IsExpected(mod)));

        [HarmonyPrefix]
        private static void Prefix(ModContent __instance, MethodBase __originalMethod)
        {
            ObserverGuard.Run("begin content stage", () =>
            {
                if (!StagesByName.TryGetValue(__originalMethod.Name, out StageDescriptor stage)) return;
                string path = stage.PathField?.GetValue(__instance) as string;
                string detail = string.IsNullOrEmpty(path) ? string.Empty : Path.GetFileName(path);
                ModContentInfo mod = ModInfoField?.GetValue(__instance) as ModContentInfo;
                ProgressReporter.BeginStage(mod, stage.DisplayName, detail);
            });
        }

        [HarmonyPostfix]
        private static void Postfix(MethodBase __originalMethod)
        {
            ObserverGuard.Run("complete content stage", () =>
            {
                if (StagesByName.TryGetValue(__originalMethod.Name, out StageDescriptor stage))
                    ProgressReporter.CompleteStage(stage.Kind, null);
            });
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(MethodBase __originalMethod, Exception __exception)
        {
            if (__exception != null)
            {
                ObserverGuard.Run("fail content stage", () =>
                {
                    if (StagesByName.TryGetValue(__originalMethod.Name, out StageDescriptor stage))
                        ProgressReporter.CompleteStage(stage.Kind, __exception);
                });
            }
            return __exception;
        }
    }

    [HarmonyPatch(typeof(AssemblyManager), nameof(AssemblyManager.LoadAllAssembly))]
    internal static class AssemblyScanProgressPatch
    {
        [HarmonyPrefix]
        private static void Prefix(string uid, string[] filenames) =>
            ObserverGuard.Run("report assembly scan", () => ProgressReporter.ReportAssemblyScan(uid, filenames));
    }

    [HarmonyPatch(typeof(AssemblyManager), "LoadTypesFromAssembly")]
    internal static class AssemblyTypeRegistrationProgressPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Assembly assembly) =>
            ObserverGuard.Run("begin assembly registration",
                () => ProgressReporter.BeginAssemblyRegistration(assembly));

        [HarmonyPostfix]
        private static void Postfix() =>
            ObserverGuard.Run("complete assembly registration",
                ProgressReporter.CompleteAssemblyRegistration);
    }

    [HarmonyPatch(typeof(AssemblyManager), nameof(AssemblyManager.CallAllInitializer))]
    internal static class InitializerObserverPatch
    {
        private static readonly FieldInfo InitializersField = AccessTools.Field(typeof(AssemblyManager), "_initializer");
        private static readonly HashSet<MethodBase> PatchedInitializers = new HashSet<MethodBase>();
        private static readonly MethodInfo InitializerStartMethod =
            AccessTools.Method(typeof(InitializerObserverPatch), nameof(InitializerStarted));
        private static readonly MethodInfo InitializerEndMethod =
            AccessTools.Method(typeof(InitializerObserverPatch), nameof(InitializerCompleted));
        private static readonly MethodInfo InitializerErrorMethod =
            AccessTools.Method(typeof(InitializerObserverPatch), nameof(InitializerFailed));

        [HarmonyPrefix]
        private static void Prefix(AssemblyManager __instance)
        {
            ObserverGuard.Run("observe initializers", () =>
            {
                List<ModInitializer> initializers = InitializersField?.GetValue(__instance) as List<ModInitializer>;
                List<Type> initTypes = new List<Type>();
                if (initializers != null)
                {
                    for (int i = 0; i < initializers.Count; i++)
                    {
                        initTypes.Add(initializers[i]?.GetType());
                    }
                }
                ProgressReporter.ConfigureInitializers(initTypes);
                if (initializers == null) return;

                foreach (ModInitializer initializer in initializers)
                {
                    Type initializerType = initializer?.GetType();
                    MethodInfo method = initializerType?.GetMethod(nameof(ModInitializer.OnInitializeMod),
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (method == null) continue;

                    if (!PatchedInitializers.Contains(method))
                    {
                        ObserverGuard.Run("patch initializer " + method.DeclaringType?.FullName, () =>
                        {
                            LoaderBootstrap.HarmonyInstance.Patch(method,
                                prefix: new HarmonyMethod(InitializerStartMethod),
                                postfix: new HarmonyMethod(InitializerEndMethod),
                                finalizer: new HarmonyMethod(InitializerErrorMethod));
                            PatchedInitializers.Add(method);
                        });
                    }
                }
            });
        }

        private static void InitializerStarted(ModInitializer __instance, MethodBase __originalMethod) =>
            ObserverGuard.Run("begin initializer",
                () => ProgressReporter.BeginInitializer(__instance, __originalMethod));

        private static void InitializerCompleted() =>
            ObserverGuard.Run("complete initializer",
                () => ProgressReporter.CompleteInitializer(null));

        private static Exception InitializerFailed(Exception __exception)
        {
            if (__exception != null)
                ObserverGuard.Run("fail initializer",
                    () => ProgressReporter.CompleteInitializer(__exception));
            return __exception;
        }
    }

    [HarmonyPatch(typeof(ModContentManager))]
    internal static class ModContentManagerLogPatch
    {
        private static readonly FieldInfo CurrentPidField = AccessTools.Field(typeof(ModContentManager), "_currentPid");

        [HarmonyPrefix]
        [HarmonyPatch(nameof(ModContentManager.AddErrorLog), new[] { typeof(string) })]
        private static void OnErrorString(ModContentManager __instance, string msg) =>
            ObserverGuard.Run("observe error log", () =>
                ProgressReporter.ReportGameLog(false, CurrentPidField?.GetValue(__instance) as string, msg));

        [HarmonyPrefix]
        [HarmonyPatch(nameof(ModContentManager.AddWarningLog), new[] { typeof(string) })]
        private static void OnWarningString(ModContentManager __instance, string msg) =>
            ObserverGuard.Run("observe warning log", () =>
                ProgressReporter.ReportGameLog(true, CurrentPidField?.GetValue(__instance) as string, msg));

        [HarmonyPrefix]
        [HarmonyPatch(nameof(ModContentManager.AddErrorLog), new[] { typeof(string), typeof(Exception) })]
        private static void OnErrorMessageException(ModContentManager __instance, string msg, Exception e) =>
            ObserverGuard.Run("observe error log", () =>
            {
                string detail = e == null ? msg : (string.IsNullOrEmpty(msg) ? e.Message : msg + ": " + e.Message);
                ProgressReporter.ReportGameLog(false, CurrentPidField?.GetValue(__instance) as string, detail);
            });

        [HarmonyPrefix]
        [HarmonyPatch(nameof(ModContentManager.AddErrorLog), new[] { typeof(Exception) })]
        private static void OnErrorException(ModContentManager __instance, Exception e) =>
            ObserverGuard.Run("observe error log", () =>
                ProgressReporter.ReportGameLog(false, CurrentPidField?.GetValue(__instance) as string, e?.Message));
    }

    internal static class ObserverGuard
    {
        internal static void Run(string operation, Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                try { Debug.LogError("[LoRModLoadingProgress] Observer failed during " + operation + ": " + ex); }
                catch { }
            }
        }
    }
}
