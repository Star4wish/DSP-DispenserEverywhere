using System;
using System.Text;
using System.Threading;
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
                IoDebugStats.NotePick(entityId, itemId, count, taken);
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
                IoDebugStats.NoteInsert(entityId, itemId, count, inserted, remainInc);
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
            IoDebugStats.NotePrecalcPick(binding.HostEntityId, itemId, needCnt, __result);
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
            IoDebugStats.NotePrecalcInsert(binding.HostEntityId, itemId, needCnt, __result);
            return false;
        }
    }

    /// <summary>
    /// 取放/预判每 tick 都会被大量调用，逐次写日志会刷屏（实测几分钟就能把 LogOutput 撑到数十 MB）。
    /// Verbose 开启时改为每秒最多一条汇总，保留调用次数与最近一次样本，便于排查。
    /// </summary>
    internal static class IoDebugStats
    {
        private const int IntervalMs = 1000;

        private static int _pickCount;
        private static int _insertCount;
        private static int _precalcPickCount;
        private static int _precalcInsertCount;
        private static int _lastPickHost, _lastPickItem, _lastPickWant, _lastPickResult;
        private static int _lastInsertHost, _lastInsertItem, _lastInsertWant, _lastInsertResult, _lastInsertRemainInc;
        private static int _lastPrecalcPickHost, _lastPrecalcPickItem, _lastPrecalcPickNeed, _lastPrecalcPickResult;
        private static int _lastPrecalcInsertHost, _lastPrecalcInsertItem, _lastPrecalcInsertNeed, _lastPrecalcInsertResult;
        private static int _lastFlushTick;

        internal static void NotePick(int host, int item, int want, int result)
        {
            if (!Log.IsVerbose) return;
            _lastPickHost = host;
            _lastPickItem = item;
            _lastPickWant = want;
            _lastPickResult = result;
            Interlocked.Increment(ref _pickCount);
            MaybeFlush();
        }

        internal static void NoteInsert(int host, int item, int want, int result, int remainInc)
        {
            if (!Log.IsVerbose) return;
            _lastInsertHost = host;
            _lastInsertItem = item;
            _lastInsertWant = want;
            _lastInsertResult = result;
            _lastInsertRemainInc = remainInc;
            Interlocked.Increment(ref _insertCount);
            MaybeFlush();
        }

        internal static void NotePrecalcPick(int host, int item, int need, int result)
        {
            if (!Log.IsVerbose) return;
            _lastPrecalcPickHost = host;
            _lastPrecalcPickItem = item;
            _lastPrecalcPickNeed = need;
            _lastPrecalcPickResult = result;
            Interlocked.Increment(ref _precalcPickCount);
            MaybeFlush();
        }

        internal static void NotePrecalcInsert(int host, int item, int need, int result)
        {
            if (!Log.IsVerbose) return;
            _lastPrecalcInsertHost = host;
            _lastPrecalcInsertItem = item;
            _lastPrecalcInsertNeed = need;
            _lastPrecalcInsertResult = result;
            Interlocked.Increment(ref _precalcInsertCount);
            MaybeFlush();
        }

        private static void MaybeFlush()
        {
            int now = Environment.TickCount;
            int last = Volatile.Read(ref _lastFlushTick);
            if (unchecked(now - last) < IntervalMs) return;
            if (Interlocked.CompareExchange(ref _lastFlushTick, now, last) != last) return;

            int pick = Interlocked.Exchange(ref _pickCount, 0);
            int insert = Interlocked.Exchange(ref _insertCount, 0);
            int precalcPick = Interlocked.Exchange(ref _precalcPickCount, 0);
            int precalcInsert = Interlocked.Exchange(ref _precalcInsertCount, 0);
            if (pick == 0 && insert == 0 && precalcPick == 0 && precalcInsert == 0) return;

            var sb = new StringBuilder(192);
            sb.Append("[IO] ").Append(IntervalMs).Append("ms 汇总：");
            if (pick > 0)
            {
                sb.Append("Pick=").Append(pick)
                  .Append("（末次 host=").Append(_lastPickHost)
                  .Append(" item=").Append(_lastPickItem)
                  .Append(" want=").Append(_lastPickWant)
                  .Append(" -> ").Append(_lastPickResult).Append("）");
            }
            if (insert > 0)
            {
                if (pick > 0) sb.Append("；");
                sb.Append("Insert=").Append(insert)
                  .Append("（末次 host=").Append(_lastInsertHost)
                  .Append(" item=").Append(_lastInsertItem)
                  .Append(" want=").Append(_lastInsertWant)
                  .Append(" -> ").Append(_lastInsertResult)
                  .Append(" remainInc=").Append(_lastInsertRemainInc).Append("）");
            }
            if (precalcPick > 0)
            {
                if (pick > 0 || insert > 0) sb.Append("；");
                sb.Append("PrecalcPick=").Append(precalcPick)
                  .Append("（末次 host=").Append(_lastPrecalcPickHost)
                  .Append(" item=").Append(_lastPrecalcPickItem)
                  .Append(" need=").Append(_lastPrecalcPickNeed)
                  .Append(" -> ").Append(_lastPrecalcPickResult).Append("）");
            }
            if (precalcInsert > 0)
            {
                if (pick > 0 || insert > 0 || precalcPick > 0) sb.Append("；");
                sb.Append("PrecalcInsert=").Append(precalcInsert)
                  .Append("（末次 host=").Append(_lastPrecalcInsertHost)
                  .Append(" item=").Append(_lastPrecalcInsertItem)
                  .Append(" need=").Append(_lastPrecalcInsertNeed)
                  .Append(" -> ").Append(_lastPrecalcInsertResult).Append("）");
            }
            Log.Debug(sb.ToString());
        }
    }
}
