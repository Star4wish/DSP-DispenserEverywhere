using DSPCore;
using HarmonyLib;

namespace DispenserEverywhere.Patches
{
    /// <summary>通过 DSPCore 的条件补丁平台装配本模组的 Harmony 补丁。</summary>
    internal static class PatchRegistry
    {
        internal static void InstallAll(ModContext mod, Harmony harmony)
        {
            mod.Patch(
                id: "game-hooks",
                apply: () => harmony.PatchAll(typeof(PatchRegistry).Assembly),
                configure: options => options.Description = "Dispenser Everywhere 游戏运行时钩子（放置 / IO / 蓝图 / 隐藏配送器 / 兼容修复）");
        }
    }
}
