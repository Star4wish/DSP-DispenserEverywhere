using System.Threading;

namespace DispenserEverywhere.Core
{
    /// <summary>
    /// 虚拟仓储宿主（装配器族 / 大型采矿机）的真实库存读写。
    ///
    /// 装配器族的库存全部在 AssemblerComponent 里：
    ///   - 产物：produced[]，物品 id 来自 recipeExecuteData.products[]（与 PickFrom 的装配器分支一致）；
    ///   - 原料：served[] / incServed[]，上限与 AssemblerComponent.UpdateNeeds() 完全一致：
    ///       num2 = speedOverride * 180 / recipeExecuteData.timeSpend + 1（最小 2）
    ///       cap[i] = requireCounts[i] * num2
    ///
    /// 所有操作都和原版一样锁 entityMutexs[hostEntityId]。
    /// </summary>
    internal static class HostInventory
    {
        // ---------------------------------------------------------------- supply

        internal static bool TryPick(PlanetFactory factory, int hostEntityId, int itemId, int count,
                                     out int taken, out int inc)
        {
            taken = 0;
            inc = 0;
            if (count <= 0) return false;
            var kind = HostKinds.Classify(factory, hostEntityId);
            switch (kind)
            {
                case HostKind.Assembler:
                    return TryPickAssembler(factory, hostEntityId, itemId, count, out taken, out inc);
                case HostKind.BigMiner:
                    return TryPickBigMiner(factory, hostEntityId, itemId, count, out taken, out inc);
                default:
                    return false;
            }
        }

        internal static int PrecalcPick(PlanetFactory factory, int hostEntityId, int itemId, int needCnt)
        {
            if (needCnt <= 0) return 0;
            var kind = HostKinds.Classify(factory, hostEntityId);
            switch (kind)
            {
                case HostKind.Assembler:
                    return PrecalcPickAssembler(factory, hostEntityId, itemId, needCnt);
                case HostKind.BigMiner:
                    return PrecalcPickBigMiner(factory, hostEntityId, itemId, needCnt);
                default:
                    return 0;
            }
        }

        private static bool TryPickAssembler(PlanetFactory f, int hostEntityId, int itemId, int count,
                                             out int taken, out int inc)
        {
            taken = 0;
            inc = 0;
            var asm = GetAssembler(f, hostEntityId, out var mutex, out var asmId);
            if (asm.recipeExecuteData == null) return false;

            var products = asm.recipeExecuteData.products;
            if (products == null) return false;

            int n = 0;
            if (mutex != null) Monitor.Enter(mutex);
            try
            {
                asm = f.factorySystem.assemblerPool[asmId];
                var produced = asm.produced;
                if (produced == null) return true;
                for (int i = 0; i < products.Length && i < produced.Length; i++)
                {
                    if (products[i] != itemId || produced[i] <= 0) continue;
                    int take = produced[i] < count - n ? produced[i] : count - n;
                    produced[i] -= take;
                    n += take;
                    if (n >= count) break;
                }
                f.factorySystem.assemblerPool[asmId].produced = produced;
            }
            finally
            {
                if (mutex != null) Monitor.Exit(mutex);
            }

            taken = n;
            return true;
        }

        private static int PrecalcPickAssembler(PlanetFactory f, int hostEntityId, int itemId, int needCnt)
        {
            var asm = GetAssembler(f, hostEntityId, out var mutex, out _);
            if (asm.recipeExecuteData == null) return 0;
            var products = asm.recipeExecuteData.products;
            var produced = asm.produced;
            if (products == null || produced == null) return 0;

            int available = 0;
            if (mutex != null) Monitor.Enter(mutex);
            try
            {
                for (int i = 0; i < products.Length && i < produced.Length; i++)
                {
                    if (products[i] == itemId && produced[i] > 0) available += produced[i];
                }
            }
            finally
            {
                if (mutex != null) Monitor.Exit(mutex);
            }
            return available < needCnt ? available : needCnt;
        }

        /// <summary>
        /// 大型采矿机（大型采矿机 2316 / 无人机采矿基站 2714 等 isVeinCollector+isStation 建筑）：
        /// 产物真正落在 StationComponent.storage[]（站内库存），MinerComponent.productId/productCount 只是暂存。
        /// 取货走原版 StationComponent.TakeItem（自带批量/inc 语义与内部锁），和 PickFrom 的 station 分支一致。
        /// </summary>
        private static bool TryPickBigMiner(PlanetFactory f, int hostEntityId, int itemId, int count,
                                            out int taken, out int inc)
        {
            taken = 0;
            inc = 0;
            var e = f.entityPool[hostEntityId];

            if (e.stationId > 0 && f.transport?.stationPool != null && e.stationId < f.transport.stationPool.Length)
            {
                var station = f.transport.stationPool[e.stationId];
                if (station != null && station.id == e.stationId && station.storage != null)
                {
                    int takeItemId = itemId;
                    int takeCount = count;
                    int stationInc = 0;
                    bool hasMutex = f.entityMutexs != null && hostEntityId < f.entityMutexs.Length && f.entityMutexs[hostEntityId] != null;
                    if (hasMutex) Monitor.Enter(f.entityMutexs[hostEntityId]);
                    try
                    {
                        station.TakeItem(ref takeItemId, ref takeCount, out stationInc);
                    }
                    finally
                    {
                        if (hasMutex) Monitor.Exit(f.entityMutexs[hostEntityId]);
                    }
                    if (takeItemId == itemId && takeCount > 0)
                    {
                        taken = takeCount;
                        inc = stationInc;
                        return true;
                    }
                    return true;
                }
            }

            // 兜底：普通采矿机类（有 minerId 无站内库存）的暂存计数
            if (e.minerId > 0 && f.factorySystem?.minerPool != null && e.minerId < f.factorySystem.minerPool.Length)
            {
                var miner = f.factorySystem.minerPool[e.minerId];
                if (miner.productId == itemId && miner.productCount > 0)
                {
                    int take = miner.productCount < count ? miner.productCount : count;
                    miner.productCount -= take;
                    f.factorySystem.minerPool[e.minerId] = miner;
                    taken = take;
                    return true;
                }
            }
            return true;
        }

        private static int PrecalcPickBigMiner(PlanetFactory f, int hostEntityId, int itemId, int needCnt)
        {
            var e = f.entityPool[hostEntityId];
            int available = 0;

            if (e.stationId > 0 && f.transport?.stationPool != null && e.stationId < f.transport.stationPool.Length)
            {
                var station = f.transport.stationPool[e.stationId];
                if (station != null && station.id == e.stationId && station.storage != null)
                {
                    var storage = station.storage;
                    for (int i = 0; i < storage.Length; i++)
                    {
                        if (storage[i].itemId == itemId && storage[i].count > 0) available += storage[i].count;
                    }
                }
            }
            if (e.minerId > 0 && f.factorySystem?.minerPool != null && e.minerId < f.factorySystem.minerPool.Length)
            {
                var miner = f.factorySystem.minerPool[e.minerId];
                if (miner.productId == itemId && miner.productCount > 0) available += miner.productCount;
            }
            return available < needCnt ? available : needCnt;
        }

        // ---------------------------------------------------------------- demand

        internal static bool TryInsert(PlanetFactory factory, int hostEntityId, int itemId, int count, int inc,
                                       out int inserted, out int remainInc)
        {
            inserted = 0;
            remainInc = inc;
            if (count <= 0) return false;
            var kind = HostKinds.Classify(factory, hostEntityId);
            if (kind == HostKind.Assembler)
            {
                return TryInsertAssembler(factory, hostEntityId, itemId, count, inc, out inserted, out remainInc);
            }
            return false;
        }

        internal static int PrecalcInsert(PlanetFactory factory, int hostEntityId, int itemId, int needCnt)
        {
            if (needCnt <= 0) return 0;
            var kind = HostKinds.Classify(factory, hostEntityId);
            if (kind != HostKind.Assembler) return 0;
            return PrecalcInsertAssembler(factory, hostEntityId, itemId, needCnt);
        }

        private static bool TryInsertAssembler(PlanetFactory f, int hostEntityId, int itemId, int count, int inc,
                                               out int inserted, out int remainInc)
        {
            inserted = 0;
            remainInc = inc;
            var asm = GetAssembler(f, hostEntityId, out var mutex, out var asmId);
            var data = asm.recipeExecuteData;
            if (data == null || data.requires == null || data.requireCounts == null) return false;

            int num2 = InputBufferMultiplier(asm);

            if (mutex != null) Monitor.Enter(mutex);
            try
            {
                asm = f.factorySystem.assemblerPool[asmId];
                var requires = data.requires;
                var requireCounts = data.requireCounts;
                var served = asm.served;
                var incServed = asm.incServed;
                if (served == null || incServed == null) return true;

                int remaining = count;
                for (int i = 0; i < requires.Length && i < served.Length && remaining > 0; i++)
                {
                    if (requires[i] != itemId) continue;
                    int cap = requireCounts[i] * num2 - served[i];
                    if (cap <= 0) continue;
                    int n = cap < remaining ? cap : remaining;
                    served[i] += n;
                    remaining -= n;
                }

                int added = count - remaining;
                if (added > 0 && inc != 0)
                {
                    int incAdded = added == count ? inc : (int)((long)inc * added / count);
                    if (incAdded > 0)
                    {
                        // 和原版 InsertInto 的装配器分支一样：整批 inc 记到匹配的槽位上
                        for (int i = 0; i < requires.Length && i < incServed.Length; i++)
                        {
                            if (requires[i] == itemId)
                            {
                                incServed[i] += incAdded;
                                break;
                            }
                        }
                    }
                    remainInc = inc - incAdded;
                }
                else if (added > 0)
                {
                    remainInc = 0;
                }

                f.factorySystem.assemblerPool[asmId].served = served;
                f.factorySystem.assemblerPool[asmId].incServed = incServed;
                inserted = added;
            }
            finally
            {
                if (mutex != null) Monitor.Exit(mutex);
            }
            return true;
        }

        private static int PrecalcInsertAssembler(PlanetFactory f, int hostEntityId, int itemId, int needCnt)
        {
            var asm = GetAssembler(f, hostEntityId, out var mutex, out _);
            var data = asm.recipeExecuteData;
            if (data == null || data.requires == null || data.requireCounts == null) return 0;

            int num2 = InputBufferMultiplier(asm);

            int capacity = 0;
            if (mutex != null) Monitor.Enter(mutex);
            try
            {
                var requires = data.requires;
                var requireCounts = data.requireCounts;
                var served = asm.served;
                if (served == null) return 0;
                for (int i = 0; i < requires.Length && i < served.Length; i++)
                {
                    if (requires[i] != itemId) continue;
                    int cap = requireCounts[i] * num2 - served[i];
                    if (cap > 0) capacity += cap;
                }
            }
            finally
            {
                if (mutex != null) Monitor.Exit(mutex);
            }
            return capacity < needCnt ? capacity : needCnt;
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>与 AssemblerComponent.UpdateNeeds() 完全相同：speedOverride*180/timeSpend+1，最小 2。</summary>
        internal static int InputBufferMultiplier(AssemblerComponent asm)
        {
            if (asm.recipeExecuteData == null) return 2;
            int timeSpend = asm.recipeExecuteData.timeSpend;
            if (timeSpend <= 0) return 2;
            int num2 = asm.speedOverride * 180 / timeSpend + 1;
            return num2 < 2 ? 2 : num2;
        }

        private static AssemblerComponent GetAssembler(PlanetFactory f, int hostEntityId, out object mutex, out int asmId)
        {
            mutex = null;
            asmId = 0;
            if (f == null || f.entityPool == null || f.factorySystem?.assemblerPool == null) return default(AssemblerComponent);
            if (hostEntityId <= 0 || hostEntityId >= f.entityPool.Length) return default(AssemblerComponent);

            asmId = f.entityPool[hostEntityId].assemblerId;
            if (asmId <= 0 || asmId >= f.factorySystem.assemblerPool.Length) return default(AssemblerComponent);

            if (f.entityMutexs != null && hostEntityId < f.entityMutexs.Length)
            {
                mutex = f.entityMutexs[hostEntityId];
            }
            return f.factorySystem.assemblerPool[asmId];
        }
    }
}
