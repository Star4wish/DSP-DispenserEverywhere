using DispenserEverywhere.Core;
using HarmonyLib;

namespace DispenserEverywhere.Patches
{
    /// <summary>
    /// 创建 &amp; 绑定：
    ///   NewDispenserComponent（建造时）—— 若宿主是没有 storageId 的装配器族/大矿机，先补虚拟仓储；
    ///     随后的原版代码会把 host.storageId 交给 ConnectToDispenser，因此连接是原版完成的。
    ///   ConnectToDispenser —— 所有建立链接的路径（建造 / 读档 Import / 蓝图 / Linker）都经过这里，
    ///     在这里登记「虚拟仓储 → 宿主」绑定，供 Precalc 补丁查询工厂上下文。
    /// </summary>
    [HarmonyPatch(typeof(PlanetTransport))]
    internal static class PatchCreation
    {
        [HarmonyPostfix]
        [HarmonyPatch("NewDispenserComponent")]
        internal static void NewDispenserComponent_Postfix(PlanetTransport __instance, int __result)
        {
            if (!ModConfig.Enabled.Value || __result <= 0) return;
            var factory = __instance.factory;
            if (factory == null) return;
            var pool = __instance.dispenserPool;
            if (pool == null || __result >= pool.Length) return;
            var dispenser = pool[__result];
            if (dispenser == null || dispenser.id != __result) return;

            factory.ReadObjectConn(dispenser.entityId, 0, out _, out int host, out _);
            if (host <= 0)
            {
                // 蓝图粘贴时宿主可能还是预建造（负 id），由 DispenserLinker 在实体化后补齐
                Log.Debug("[Create] 配送器 " + __result + " 宿主暂不可用（host=" + host + "）");
                return;
            }

            var kind = HostKinds.Classify(factory, host);
            if (!HostKinds.IsVirtual(kind)) return;

            var storage = VirtualStorages.EnsureFor(factory, host);
            if (storage != null)
            {
                Log.Info("[Create] 配送器 " + __result + " 挂到宿主 " + host + "（" + kind + "），虚拟仓储 id="
                         + storage.id + "；随后由原版 ConnectToDispenser 连接");
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("ConnectToDispenser")]
        internal static void ConnectToDispenser_Postfix(PlanetTransport __instance, int dispenserId, int storageId)
        {
            if (!ModConfig.Enabled.Value) return;
            if (dispenserId <= 0 || storageId <= 0) return;

            var factory = __instance.factory;
            var fs = factory?.factoryStorage;
            if (fs?.storagePool == null || storageId >= fs.storagePool.Length) return;

            var storage = fs.storagePool[storageId];
            if (storage == null || storage.entityId <= 0) return;

            var kind = HostKinds.Classify(factory, storage.entityId);
            if (!HostKinds.IsVirtual(kind)) return;

            VirtualStorages.Register(factory, storage.entityId, kind, storage);

            // 旧存档/旧蓝图迁移：命中位置覆盖表的宿主，把已存在的配送器挪到新位置/朝向
            try
            {
                int host = HostKinds.HostEntityForStorage(factory, storage);
                var d = __instance.dispenserPool[dispenserId];
                if (host > 0 && d != null && d.id == dispenserId && d.entityId > 0)
                {
                    HostKinds.RepositionDispenserEntity(factory, host, d.entityId);
                }
            }
            catch { }

            // 实体配送器接上装配器族宿主 → 排入「确保隐藏产物配送器存在」队列（主线程下一帧处理）
            if (kind == HostKind.Assembler
                && factory.planet != null
                && !HiddenDispensers.IsImporting(factory.planet.id)
                && !HiddenDispensers.IsBusy)
            {
                HiddenDispensers.OnPhysicalDispenserConnected(factory, dispenserId);
            }
        }
    }

    /// <summary>
    /// 实体化钩子：每次由预建造变成实体后，交给 DispenserLinker 做一次幂等的「成对修复」。
    /// 兼容蓝图粘贴的任意建造顺序（配送器先建 / 宿主先建）。
    /// </summary>
    [HarmonyPatch(typeof(PlanetFactory))]
    internal static class PatchFactoryBuildLifecycle
    {
        [HarmonyPostfix]
        [HarmonyPatch("AddEntityDataWithComponents")]
        internal static void AddEntityDataWithComponents_Postfix(PlanetFactory __instance, int prebuildId, int __result)
        {
            if (!ModConfig.Enabled.Value || __result <= 0) return;
            try
            {
                DispenserLinker.OnEntityBuilt(__instance, __result, prebuildId);
            }
            catch (System.Exception ex)
            {
                Log.Error("[Linker] OnEntityBuilt 异常：" + ex);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("AddPrebuildDataWithComponents")]
        internal static void AddPrebuildDataWithComponents_Postfix(PlanetFactory __instance, int __result)
        {
            if (!ModConfig.Enabled.Value || __result <= 0) return;
            try
            {
                // 预建造 id 可能被回收复用：新预建造创建时清掉旧的「预建造→实体」映射
                DispenserLinker.ClearPrebuild(__instance.planet.id, __result);
            }
            catch { }
        }

        [HarmonyPrefix]
        [HarmonyPatch("Import")]
        internal static void Import_Prefix(PlanetFactory __instance)
        {
            try { DispenserLinker.ClearPlanet(__instance.planet.id); } catch { }
            try { HiddenDispensers.OnFactoryImportBegin(__instance); } catch { }
        }

        [HarmonyPostfix]
        [HarmonyPatch("Import")]
        internal static void Import_Postfix(PlanetFactory __instance)
        {
            try { HiddenDispensers.OnFactoryImportEnd(__instance); } catch { }
        }

        [HarmonyPrefix]
        [HarmonyPatch("Free")]
        internal static void Free_Prefix(PlanetFactory __instance)
        {
            try { DispenserLinker.ClearPlanet(__instance.planet.id); } catch { }
            try { HiddenDispensers.OnFactoryFree(__instance.planet.id); } catch { }
        }
    }
}
