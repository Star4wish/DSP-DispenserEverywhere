using DispenserEverywhere.Core;
using HarmonyLib;

namespace DispenserEverywhere.Patches
{
    /// <summary>
    /// 修复「虚拟仓储把生产建筑当成储物仓」导致的检视面板问题。
    ///
    /// 原版 UIGame.OnPlayerInspecteeChange 用 `entityPool[objId].storageId` 决定是否打开储物仓窗口：
    /// 我们的虚拟仓储让制造台/熔炉/化工厂的 storageId &gt; 0，于是左键点击会被储物仓窗口抢占；
    /// 而检视状态机（inspectAssemblerId 等）残留时，原版不会再重开生产建筑窗口，表现为「拆了配送器也打不开」。
    ///
    /// 处理：
    ///   1) 方法执行期间把虚拟宿主的 storageId 临时置 0，结束后恢复 —— 让原版逻辑完全按「没有仓储的生产建筑」走；
    ///   2) 若点击的是装配器族宿主且生产建筑窗口未打开（状态机残留兜底），强制打开原版装配器窗口。
    /// 虚拟仓储本身、取放补丁、存档数据都不受影响（storageId 只在该方法执行期间临时为零）。
    /// </summary>
    [HarmonyPatch(typeof(UIGame))]
    internal static class PatchInspect
    {
        [HarmonyPrefix]
        [HarmonyPatch("OnPlayerInspecteeChange")]
        internal static void Prefix(UIGame __instance, EObjectType objType, int objId, out int __state)
        {
            __state = 0;
            if (!ModConfig.Enabled.Value || !ModConfig.FixInspectWindow.Value) return;
            if (objType != EObjectType.None || objId <= 0) return;

            var factory = GameMain.mainPlayer?.factory;
            if (factory?.entityPool == null || objId >= factory.entityPool.Length) return;
            if (factory.entityPool[objId].id != objId) return;
            if (!HostKinds.IsVirtual(HostKinds.Classify(factory, objId))) return;

            int storageId = factory.entityPool[objId].storageId;
            if (storageId > 0)
            {
                __state = storageId;
                factory.entityPool[objId].storageId = 0;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("OnPlayerInspecteeChange")]
        internal static void Postfix(UIGame __instance, EObjectType objType, int objId, int __state)
        {
            var factory = GameMain.mainPlayer?.factory;
            if (__state > 0)
            {
                if (factory?.entityPool != null && objId > 0 && objId < factory.entityPool.Length
                    && factory.entityPool[objId].id == objId)
                {
                    factory.entityPool[objId].storageId = __state;
                }
            }

            if (!ModConfig.Enabled.Value || !ModConfig.FixInspectWindow.Value) return;
            if (objType != EObjectType.None || objId <= 0) return;
            if (factory?.entityPool == null || objId >= factory.entityPool.Length) return;

            var kind = HostKinds.Classify(factory, objId);
            if (kind != HostKind.Assembler) return;   // 大矿机保留原版矿机/物流站窗口行为

            if (__instance.assemblerWindow != null && !__instance.assemblerWindow.active)
            {
                __instance.assemblerWindow.assemblerId = factory.entityPool[objId].assemblerId;
                __instance.ShutAllFunctionWindow();
                __instance.OpenAssemblerWindow();
                Log.Debug("[Inspect] 状态机残留兜底：强制打开装配器窗口 entity=" + objId);
            }
        }
    }
}
