using DispenserEverywhere.Core;
using HarmonyLib;

namespace DispenserEverywhere.Patches
{
    /// <summary>
    /// 生命周期清理：
    ///   拆除配送器 → 若宿主上的虚拟仓储已无人使用，一并移除并把 host.storageId 归零（不留存档垃圾）；
    ///   拆除宿主   → 先把指向它的配送器 storage 指针断开，避免 tick 访问已释放的仓储。
    /// </summary>
    [HarmonyPatch(typeof(PlanetTransport))]
    internal static class PatchTransportLifecycle
    {
        internal sealed class DispenserRemovalState
        {
            public StorageComponent Storage;
            public int EntityId;
        }

        [HarmonyPrefix]
        [HarmonyPatch("RemoveDispenserComponent")]
        internal static void RemoveDispenserComponent_Prefix(PlanetTransport __instance, int id, out DispenserRemovalState __state)
        {
            __state = null;
            if (!ModConfig.Enabled.Value) return;
            var pool = __instance.dispenserPool;
            if (pool == null || id <= 0 || id >= pool.Length) return;
            var d = pool[id];
            if (d == null || d.id != id) return;
            __state = new DispenserRemovalState { Storage = d.storage, EntityId = d.entityId };
        }

        [HarmonyPostfix]
        [HarmonyPatch("RemoveDispenserComponent")]
        internal static void RemoveDispenserComponent_Postfix(PlanetTransport __instance, int id, DispenserRemovalState __state)
        {
            if (__state == null) return;
            var factory = __instance.factory;
            if (factory == null) return;
            try
            {
                if (DispenserPlanetSystem.TryGet(factory, out var system))
                {
                    system.HandleDispenserRemoved(factory, id, __state.EntityId, __state.Storage);
                }
            }
            catch (System.Exception ex) { Log.Error("[Cleanup] 配送器拆除清理异常：" + ex); }
        }
    }

    [HarmonyPatch(typeof(PlanetFactory))]
    internal static class PatchFactoryLifecycle
    {
        [HarmonyPrefix]
        [HarmonyPatch("RemoveEntityWithComponents")]
        internal static void RemoveEntityWithComponents_Prefix(PlanetFactory __instance, int id)
        {
            if (!ModConfig.Enabled.Value) return;
            try
            {
                if (DispenserPlanetSystem.TryGet(__instance, out var system))
                {
                    system.HandleHostRemoving(__instance, id);
                }
            }
            catch (System.Exception ex) { Log.Error("[Cleanup] 宿主拆除清理异常：" + ex); }
        }
    }
}
