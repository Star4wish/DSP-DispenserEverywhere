using System;
using BepInEx;
using BepInEx.Logging;
using DispenserEverywhere.Core;
using DispenserEverywhere.Dev;
using DispenserEverywhere.Patches;
using HarmonyLib;

namespace DispenserEverywhere
{
    /// <summary>
    /// 物流配送器「全建筑挂载」。
    ///
    /// 核心思路（详见开发文档）：
    ///  1. 放置放行：BuildTool_Addon 的白名单宿主（制造台族 / 熔炉族 / 化工厂 / 战场分析基站）；
    ///  2. 宿主解析：建造时给没有 storageId 的宿主补一个「虚拟仓储」（真实 StorageComponent），
    ///     从而让原版 PlanetTransport.ConnectToDispenser 与两个 MOD 的 tick 都能原样工作；
    ///  3. 取放改道：虚拟仓储的 PickFromStorage / InsertIntoStorage（含 Precalc）转译到
    ///     装配器的 produced[] / served[]，不往虚拟仓储里存任何物品（卸载 MOD 不产生复制/丢失）。
    /// </summary>
    [BepInPlugin(Guid, "DispenserEverywhere", Version)]
    [BepInProcess("DSPGAME.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "star4wish.dsp.dispensereverywhere";
        public const string Version = "1.3.0";

        internal static Plugin Instance;
        internal static ManualLogSource LogSource;
        internal static Harmony Harmony;

        private void Awake()
        {
            Instance = this;
            LogSource = Logger;
            try
            {
                ModConfig.Init(Config);
                Log.Init();
                Harmony = new Harmony(Guid);
                PatchRegistry.InstallAll(Harmony);
                if (ModConfig.EnableDevConsole.Value)
                {
                    DevHarness.Init();
                }
                Log.Info("[DispenserEverywhere] 已加载 v" + Version + "（Harmony 补丁已安装）");
            }
            catch (Exception ex)
            {
                Logger.LogError("[DispenserEverywhere] 初始化失败：" + ex);
            }
        }

        private void Update()
        {
            try { FlightControlTech.EnsureRegistered(); }
            catch (Exception ex) { Logger.LogError("[DispenserEverywhere] FlightControlTech.EnsureRegistered 异常：" + ex); }
            try
            {
                if (ModConfig.Enabled.Value) HiddenDispensers.Update();
            }
            catch (Exception ex)
            {
                Logger.LogError("[DispenserEverywhere] HiddenDispensers.Update 异常：" + ex);
            }
            if (!ModConfig.EnableDevConsole.Value) return;
            try { DevHarness.Tick(); }
            catch (Exception ex) { Logger.LogError("[DispenserEverywhere] DevHarness.Tick 异常：" + ex); }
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
