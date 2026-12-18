using DispenserEverywhere.Core;
using HarmonyLib;

namespace DispenserEverywhere.Patches
{
    /// <summary>
    /// 取放改道：只对「有虚拟仓储的装配器族宿主」生效，其他实体（储物仓 / 基站 / 分拣器 / 物流塔…）
    /// 一律放行到原版实现。因此原版与 MultipleDelivery 的 tick 都不需要改一行。
    /// </summary>
    [HarmonyPatch(typeof(PlanetFactory))]
    internal static class PatchPlanetFactoryIo
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlanetFactory.PickFromStorage))]
        internal static bool PickFromStorage_Prefix(PlanetFactory __instance, int entityId, int itemId, int count,
                                                    out int inc, ref int __result)
        {
            inc = 0;
            if (!ModConfig.Enabled.Value || !ModConfig.EnableSupply.Value) return true;
            if (!IsVirtualHostEntity(__instance, entityId)) return true;

            if (HostInventory.TryPick(__instance, entityId, itemId, count, out int taken, out inc))
            {
                __result = taken;
                Log.Debug("[IO] Pick host=" + entityId + " item=" + itemId + " want=" + count + " -> " + taken);
                return false;
            }
            inc = 0;
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlanetFactory.InsertIntoStorage))]
        internal static bool InsertIntoStorage_Prefix(PlanetFactory __instance, int entityId, int itemId, int count,
                                                      int inc, out int remainInc, bool useBan, ref int __result)
        {
            remainInc = inc;
            if (!ModConfig.Enabled.Value || !ModConfig.EnableDemand.Value) return true;
            if (!IsVirtualHostEntity(__instance, entityId)) return true;

            if (HostInventory.TryInsert(__instance, entityId, itemId, count, inc, out int inserted, out remainInc))
            {
                __result = inserted;
                Log.Debug("[IO] Insert host=" + entityId + " item=" + itemId + " want=" + count + " -> " + inserted
                          + " remainInc=" + remainInc);
                return false;
            }
            remainInc = inc;
            return true;
        }

        /// <summary>宿主必须有我们补的虚拟仓储（entityPool.storageId&gt;0）才改道，避免影响「没挂配送器」的装配器。</summary>
        internal static bool IsVirtualHostEntity(PlanetFactory factory, int entityId)
        {
            if (factory == null || factory.entityPool == null) return false;
            if (entityId <= 0 || entityId >= factory.entityPool.Length) return false;
            if (factory.entityPool[entityId].storageId <= 0) return false;
            return HostKinds.IsVirtual(HostKinds.Classify(factory, entityId));
        }
    }

    /// <summary>
    /// 供需容量预判。原版（和 MultipleDelivery 抄过去的方法体）在真正取放之前会调用
    /// PickFromStoragePrecalc / InsertIntoStoragePrecalc 决定「能取多少 / 能放多少」；
    /// 虚拟仓储的格子是空的，所以这里必须换成宿主真实库存的容量。
    /// </summary>
    [HarmonyPatch(typeof(DispenserComponent))]
    internal static class PatchDispenserPrecalc
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(DispenserComponent.PickFromStoragePrecalc))]
        internal static bool PickFromStoragePrecalc_Prefix(DispenserComponent __instance, int itemId, int needCnt,
                                                           ref int __result)
        {
            __result = 0;
            if (!ModConfig.Enabled.Value || !ModConfig.EnableSupply.Value) return true;
            if (!DispenserPlanetSystem.TryGetBinding(__instance, out var binding)) return true;

            __result = HostInventory.PrecalcPick(binding.Factory, binding.HostEntityId, itemId, needCnt);
            Log.Debug("[Precalc] pick host=" + binding.HostEntityId + " item=" + itemId + " need=" + needCnt
                      + " -> " + __result);
            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(DispenserComponent.InsertIntoStoragePrecalc))]
        internal static bool InsertIntoStoragePrecalc_Prefix(DispenserComponent __instance, int itemId, int needCnt,
                                                             bool useBan, ref int __result)
        {
            __result = 0;
            if (!ModConfig.Enabled.Value || !ModConfig.EnableDemand.Value) return true;
            if (!DispenserPlanetSystem.TryGetBinding(__instance, out var binding)) return true;

            __result = HostInventory.PrecalcInsert(binding.Factory, binding.HostEntityId, itemId, needCnt);
            Log.Debug("[Precalc] insert host=" + binding.HostEntityId + " item=" + itemId + " need=" + needCnt
                      + " -> " + __result);
            return false;
        }
    }
}
