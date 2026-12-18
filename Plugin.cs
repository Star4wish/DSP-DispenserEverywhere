using System;
using BepInEx;
using BepInEx.Logging;
using DispenserEverywhere.Core;
using DispenserEverywhere.Dev;
using DispenserEverywhere.Patches;
using DSPCore;
using HarmonyLib;

namespace DispenserEverywhere
{
    /// <summary>
    /// 物流配送器「全建筑挂载」——DSPCore 原生重构版。
    ///
    /// 引导由 DSPCore 托管：DspCore.Bind → OptionsSection 配置 → Data 科技内容 → Patch 条件补丁平台
    /// → PlanetSystem 每星球状态/Tick/侧车存档 → Lifecycle.OnUpdate 开发命令台（仅开发期）。
    /// 业务仍围绕三点：放置放行、空虚拟仓储让原版连接成立、真实库存改写到装配器/大矿机。
    /// </summary>
    [BepInPlugin(Guid, PluginName, Version)]
    [BepInDependency(DSPCorePlugin.PluginGuid)]
    [BepInProcess("DSPGAME.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "star4wish.dsp.dispensereverywhere";
        public const string PluginName = "DispenserEverywhere";
        public const string Version = "2.0.0";

        internal static Plugin Instance;
        internal static ManualLogSource LogSource;
        internal static ModContext Mod;
        internal static Harmony Harmony;

        private void Awake()
        {
            Instance = this;
            LogSource = Logger;
            try
            {
                Mod = DspCore.Bind(this);
                Mod.SetDisplayName(Localization.ModTitleKey);
                Localization.Register(Mod);
                ModConfig.Init(Mod);
                Log.Init();

                FlightControlTech.Register(Mod);
                Mod.PlanetSystem<DispenserPlanetSystem>(DispenserPlanetSystem.PlanetSystemId);
                // DSPCore 0.2.0 的星球系统 Update 在并行工厂更新路径下不触发；隐藏产物队列由 DSPCore 帧级 Lifecycle 驱动。
                Lifecycle.OnUpdate(DispenserPlanetSystem.TickAll);
                Lifecycle.OnDestroyed(DispenserPlanetSystem.ClearRuntimeRegistry);

                Harmony = new Harmony(Guid);
                DispenserEverywhere.Patches.PatchRegistry.InstallAll(Mod, Harmony);

                if (ModConfig.EnableDevConsole.Value)
                {
                    DevHarness.Init(Mod);
                    Lifecycle.OnUpdate(DevHarness.Tick);
                    Lifecycle.OnDestroyed(DevHarness.Shutdown);
                }
                Log.Info("[DispenserEverywhere] 已加载 v" + Version + "（DSPCore " + DspCore.Version + " 原生）");
            }
            catch (Exception ex)
            {
                Logger.LogError("[DispenserEverywhere] 初始化失败：" + ex);
            }
        }

        private void OnDestroy()
        {
            try
            {
                DevHarness.Shutdown();
                Harmony?.UnpatchSelf();
            }
            catch { }
        }
    }
}
