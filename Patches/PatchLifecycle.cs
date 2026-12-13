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
            try { HiddenDispensers.OnDispenserRemoved(factory, id, __state.EntityId, __state.Storage); } catch { }

            if (!ModConfig.Enabled.Value || __state.Storage == null) return;
            if (!VirtualStorages.TryGetByStorage(__state.Storage, out var binding)) return;
            VirtualStorages.Unbind(__state.Storage);

            if (factory == null) return;

            // 还有别的配送器在用这块仓储吗？（理论上一个附加物槽只挂一个）
            var pool = __instance.dispenserPool;
            if (pool != null)
            {
                for (int i = 1; i < pool.Length; i++)
                {
                    var d = pool[i];
                    if (d == null || d.id != i || d.storage == null) continue;
                    var bs = d.storage.bottomStorage ?? d.storage;
                    if (bs == __state.Storage || d.storage == __state.Storage) return;
                }
            }

            var fs = factory.factoryStorage;
            if (fs?.storagePool == null) return;
            int storageId = binding.Storage != null ? binding.Storage.id : 0;
            if (storageId > 0 && storageId < fs.storagePool.Length && fs.storagePool[storageId] != null)
            {
                fs.RemoveStorageComponent(storageId);
            }
            if (factory.entityPool != null && binding.HostEntityId > 0 && binding.HostEntityId < factory.entityPool.Length)
            {
                if (factory.entityPool[binding.HostEntityId].storageId == storageId)
                {
                    factory.entityPool[binding.HostEntityId].storageId = 0;
                }
            }
            Log.Info("[Cleanup] 配送器 " + id + " 拆除，回收宿主 " + binding.HostEntityId + " 的虚拟仓储 " + storageId);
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
            if (!HostKinds.IsVirtual(HostKinds.Classify(__instance, id))) return;
            if (__instance.entityPool == null || id <= 0 || id >= __instance.entityPool.Length) return;

            int storageId = __instance.entityPool[id].storageId;
            if (storageId <= 0) return;
            var fs = __instance.factoryStorage;
            if (fs?.storagePool == null || storageId >= fs.storagePool.Length) return;
            var storage = fs.storagePool[storageId];
            if (storage == null) return;

            // 先删隐藏产物配送器（它没有 addon 连接，原版不会自动清）
            try { HiddenDispensers.OnHostRemoving(__instance, id); } catch { }

            // 把指向该虚拟仓储的配送器断开：storage 置空后原版 tick 会立刻 return，不会访问已释放组件
            var transport = __instance.transport;
            var pool = transport?.dispenserPool;
            if (pool != null)
            {
                for (int i = 1; i < pool.Length; i++)
                {
                    var d = pool[i];
                    if (d == null || d.id != i || d.storage == null) continue;
                    var bs = d.storage.bottomStorage ?? d.storage;
                    if (bs == storage || d.storage == storage)
                    {
                        d.storage = null;
                        d.storageId = 0;
                        Log.Info("[Cleanup] 宿主 " + id + " 拆除，断开配送器 " + i);
                    }
                }
            }
            VirtualStorages.Unbind(storage);
        }
    }
}
