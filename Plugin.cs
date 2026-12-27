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
    /// 物流配送器「全建筑挂载」——DSPCore 0.3.0 原生版。
    ///
    /// 引导由 DSPCore 托管：DspCore.Bind → OptionsSection 配置 → Data 科技内容 → Patch 条件补丁平台
    /// → mod.Save 侧车存档 → Lifecycle.OnUpdate 帧级队列/开发命令台（仅开发期）。
    /// 业务仍围绕三点：放置放行、空虚拟仓储让原版连接成立、真实库存改写到装配器/大矿机。
    /// </summary>
    [BepInPlugin(Guid, PluginName, Version)]
    [BepInDependency(DSPCorePlugin.PluginGuid)]
    [BepInProcess("DSPGAME.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "star4wish.dsp.dispensereverywhere";
        public const string PluginName = "DispenserEverywhere";
        public const string Version = "2.1.0";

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
                Mod.Save.Register(
                    DispenserPlanetSystem.LoadHiddenMappings,
                    DispenserPlanetSystem.SaveHiddenMappings,
                    options => options.LoadOrder = CoreLoadOrder.Preload);
                // 每星球系统由 MOD 按 PlanetFactory 懒创建；隐藏产物队列由 DSPCore 帧级 Lifecycle 统一排空。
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
