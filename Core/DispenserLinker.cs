using System.Collections.Generic;
using UnityEngine;

namespace DispenserEverywhere.Core
{
    /// <summary>
    /// 建造成对修复器（Dispenser Linker）。
    ///
    /// 为什么需要它：
    ///   - 蓝图粘贴时，所有建筑先变成「预建造」，连接写在预建造池里（指向负 id）；
    ///   - 之后建造顺序由施工系统决定：宿主和配送器谁先变成实体并不固定；
    ///   - 原版只在自己变成实体时复制「自己的」连接（HandleObjectConnChangeWhenBuild），
    ///     不会改写别人指向自己的预建造负引用，也不会替我们补虚拟仓储。
    ///
    /// 本类在每次实体化后做一次幂等的「成对修复」：
    ///   * 新实体是配送器：解析槽 0 → 宿主（负引用用预建造映射表解析，或按顶面位置兜底），
    ///     给需要虚拟仓储的宿主补仓储，然后 ConnectToDispenser + 双向连接；
    ///   * 新实体是宿主：扫描所有未连接的配送器，若其槽 0 指向「本宿主的预建造 id」或位置正好在宿主顶面，
    ///     立即完成连接（覆盖「配送器先建、宿主后建」的顺序）。
    ///
    /// 该逻辑对普通建造是幂等的（已连接直接返回），因此也顺带覆盖了旧档/异常存档的修复。
    /// </summary>
    internal static class DispenserLinker
    {
        /// <summary>预建造 id → 已实体化 id 的映射（key = planetId &lt;&lt; 32 | prebuildId）。</summary>
        private static readonly Dictionary<long, int> PrebuildToEntity = new Dictionary<long, int>();

        private const int MapSoftLimit = 200000;
        private static int[] AreaIds = new int[256];

        // ---------------------------------------------------------------- 映射表

        private static long Key(int planetId, int prebuildId)
        {
            return ((long)planetId << 32) | (uint)prebuildId;
        }

        internal static void RegisterPrebuildEntity(int planetId, int prebuildId, int entityId)
        {
            if (planetId <= 0 || prebuildId <= 0 || entityId <= 0) return;
            if (PrebuildToEntity.Count > MapSoftLimit) PrebuildToEntity.Clear();
            PrebuildToEntity[Key(planetId, prebuildId)] = entityId;
        }

        internal static bool TryMapPrebuild(PlanetFactory factory, int prebuildId, out int entityId)
        {
            entityId = 0;
            if (factory == null || factory.entityPool == null) return false;
            if (factory.planet == null || factory.planet.id <= 0 || prebuildId <= 0) return false;
            if (!PrebuildToEntity.TryGetValue(Key(factory.planet.id, prebuildId), out entityId)) return false;
            // 预建造 id 会被回收复用；映射目标实体必须仍然有效，否则视为陈旧
            if (entityId <= 0 || entityId >= factory.entityPool.Length || factory.entityPool[entityId].id != entityId)
            {
                entityId = 0;
                return false;
            }
            return true;
        }

        /// <summary>预建造 id 被重新创建时调用，清除可能陈旧的「预建造→实体」映射。</summary>
        internal static void ClearPrebuild(int planetId, int prebuildId)
        {
            if (planetId <= 0 || prebuildId <= 0) return;
            PrebuildToEntity.Remove(Key(planetId, prebuildId));
        }

        internal static void ClearPlanet(int planetId)
        {
            if (planetId <= 0) return;
            List<long> dead = null;
            foreach (var kv in PrebuildToEntity)
            {
                if ((int)(kv.Key >> 32) == planetId)
                {
                    dead = dead ?? new List<long>();
                    dead.Add(kv.Key);
                }
            }
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++) PrebuildToEntity.Remove(dead[i]);
            }
        }

        internal static void ClearAll()
        {
            PrebuildToEntity.Clear();
        }

        // ---------------------------------------------------------------- 入口

        /// <summary>AddEntityDataWithComponents 后置：新实体化完成后做一次成对修复。</summary>
        internal static void OnEntityBuilt(PlanetFactory factory, int entityId, int prebuildId)
        {
            if (factory == null || entityId <= 0 || factory.entityPool == null) return;
            if (entityId >= factory.entityPool.Length) return;
            if (factory.entityPool[entityId].id != entityId) return;
            // 隐藏产物配送器由 HiddenDispensers 自己管理连接，不参与 Linker 的成对修复（避免写出 addon 连接）
            if (HiddenDispensers.IsCreatingHidden || HiddenDispensers.IsHiddenEntity(factory, entityId)) return;

            if (prebuildId > 0)
            {
                RegisterPrebuildEntity(factory.planet.id, prebuildId, entityId);
            }

            var desc = HostKinds.Desc(factory, entityId);
            if (desc == null) return;

            if (desc.isDispenser)
            {
                RepairDispenser(factory, entityId);
                return;
            }

            var kind = HostKinds.Classify(factory, entityId);
            if (kind == HostKind.Assembler || kind == HostKind.BigMiner ||
                kind == HostKind.BattleBase || kind == HostKind.RealStorage)
            {
                RepairHost(factory, entityId, prebuildId);
            }
        }

        // ---------------------------------------------------------------- 配送器侧修复

        internal static bool RepairDispenser(PlanetFactory factory, int dispenserEntityId)
        {
            if (factory == null || factory.entityPool == null) return false;
            if (dispenserEntityId <= 0 || dispenserEntityId >= factory.entityPool.Length) return false;
            var transport = factory.transport;
            if (transport?.dispenserPool == null) return false;

            int dispenserId = factory.entityPool[dispenserEntityId].dispenserId;
            if (dispenserId <= 0 || dispenserId >= transport.dispenserPool.Length) return false;
            var dispenser = transport.dispenserPool[dispenserId];
            if (dispenser == null || dispenser.id != dispenserId) return false;
            if (IsLinked(factory, dispenser)) return true;

            int host = 0;
            factory.ReadObjectConn(dispenserEntityId, 0, out _, out int other, out _);
            if (other > 0)
            {
                host = other;
            }
            else if (other < 0)
            {
                if (TryMapPrebuild(factory, -other, out int mapped)) host = mapped;
            }

            if (host <= 0 && factory.entityPool != null)
            {
                host = FindLinkableHostAt(factory, factory.entityPool[dispenserEntityId].pos);
            }

            if (host > 0)
            {
                return Link(factory, dispenser, host);
            }

            // 宿主还是预建造：先把连接写到两边的预建造/实体池，等宿主实体化时由 RepairHost 收尾
            if (other < 0 && factory.prebuildPool != null)
            {
                int pb = -other;
                if (pb > 0 && pb < factory.prebuildPool.Length && factory.prebuildPool[pb].id == pb)
                {
                    factory.WriteObjectConn(dispenserEntityId, 0, isOutput: false, -pb, PlanetFactory.kAddonSlot);
                    Log.Debug("[Linker] 配送器 " + dispenserEntityId + " 等待宿主预建造 " + pb + " 实体化");
                }
            }
            return false;
        }

        // ---------------------------------------------------------------- 宿主侧修复

        internal static void RepairHost(PlanetFactory factory, int hostEntityId, int hostPrebuildId)
        {
            var transport = factory.transport;
            var pool = transport?.dispenserPool;
            if (pool == null) return;

            for (int i = 1; i < pool.Length; i++)
            {
                var dispenser = pool[i];
                if (dispenser == null || dispenser.id != i || dispenser.entityId <= 0) continue;
                if (IsLinked(factory, dispenser)) continue;

                factory.ReadObjectConn(dispenser.entityId, 0, out _, out int other, out _);
                bool match;
                if (hostPrebuildId > 0 && other == -hostPrebuildId)
                {
                    match = true;
                }
                else if (other > 0 && other == hostEntityId)
                {
                    match = true;
                }
                else if (other == 0)
                {
                    match = IsNearHostTop(factory, hostEntityId, dispenser.entityId);
                }
                else
                {
                    match = false;
                }

                if (match && Link(factory, dispenser, hostEntityId))
                {
                    Log.Info("[Linker] 宿主 " + hostEntityId + " 实体化后补齐配送器 " + i + " 的连接");
                }
            }
        }

        // ---------------------------------------------------------------- 连接

        internal static bool Link(PlanetFactory factory, DispenserComponent dispenser, int hostEntityId)
        {
            if (factory == null || dispenser == null || hostEntityId <= 0) return false;
            if (hostEntityId >= factory.entityPool.Length) return false;
            if (factory.entityPool[hostEntityId].id != hostEntityId) return false;

            var kind = HostKinds.Classify(factory, hostEntityId);
            StorageComponent storage = null;
            if (HostKinds.IsVirtual(kind))
            {
                storage = VirtualStorages.EnsureFor(factory, hostEntityId);
            }
            else if (kind == HostKind.RealStorage || kind == HostKind.BattleBase)
            {
                int storageId = factory.entityPool[hostEntityId].storageId;
                var fs = factory.factoryStorage;
                if (storageId > 0 && fs?.storagePool != null && storageId < fs.storagePool.Length)
                {
                    storage = fs.storagePool[storageId];
                }
            }

            if (storage == null)
            {
                Log.Debug("[Linker] 宿主 " + hostEntityId + "（" + kind + "）没有可用仓储，跳过连接");
                return false;
            }

            if (dispenser.storage != storage || dispenser.storageId != storage.id)
            {
                factory.transport.ConnectToDispenser(dispenser.id, storage.id);
            }
            if (HostKinds.IsVirtual(kind))
            {
                VirtualStorages.Register(factory, hostEntityId, kind, storage);
            }

            // 双向写连接：配送器 slot0 ↔ 宿主 slot13（WriteObjectConn 自身会写对向槽）
            factory.WriteObjectConn(dispenser.entityId, 0, isOutput: false, hostEntityId, PlanetFactory.kAddonSlot);

            Log.Info("[Linker] 连接完成：配送器 " + dispenser.id + "（entity " + dispenser.entityId
                     + "）↔ 宿主 " + hostEntityId + "（" + kind + "），仓储 " + storage.id);
            return true;
        }

        // ---------------------------------------------------------------- 查询

        internal static bool IsLinked(PlanetFactory factory, DispenserComponent dispenser)
        {
            if (dispenser == null) return false;
            var storage = dispenser.storage;
            if (storage == null || storage.id <= 0) return false;
            if (storage.entityId <= 0) return false;
            if (factory.entityPool == null || storage.entityId >= factory.entityPool.Length) return false;
            return factory.entityPool[storage.entityId].id == storage.entityId;
        }

        private static bool IsNearHostTop(PlanetFactory factory, int hostEntityId, int dispenserEntityId)
        {
            if (dispenserEntityId <= 0 || dispenserEntityId >= factory.entityPool.Length) return false;
            Vector3 hostTop = HostKinds.GetPlacement(factory, hostEntityId, ModConfig.ExtraTopOffset.Value).Position;
            float d2 = (factory.entityPool[dispenserEntityId].pos - hostTop).sqrMagnitude;
            return d2 < 1.5f * 1.5f;
        }

        /// <summary>按「宿主顶面位置」在附近找可挂载宿主（实体）。</summary>
        internal static int FindLinkableHostAt(PlanetFactory factory, Vector3 dispenserPos)
        {
            if (factory == null || factory.entityPool == null) return 0;
            int cursor = 0;
            int n;
            try
            {
                n = factory.GetEntitiesInArea(dispenserPos, 5f, ref AreaIds, ref cursor, ignoreAltitude: false);
            }
            catch
            {
                return 0;
            }
            int best = 0;
            float bestD2 = float.MaxValue;
            for (int i = 0; i < n && i < AreaIds.Length; i++)
            {
                int id = AreaIds[i];
                if (id <= 0 || id >= factory.entityPool.Length) continue;
                if (factory.entityPool[id].id != id) continue;
                var kind = HostKinds.Classify(factory, id);
                if (!HostKinds.IsVirtual(kind) && kind != HostKind.BattleBase && kind != HostKind.RealStorage) continue;
                Vector3 top = HostKinds.GetPlacement(factory, id, ModConfig.ExtraTopOffset.Value).Position;
                float d2 = (top - dispenserPos).sqrMagnitude;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    best = id;
                }
            }
            return bestD2 <= 1.5f * 1.5f ? best : 0;
        }

        /// <summary>按位置在预建造池里找可挂载宿主（用于粘贴顺序「配送器先建」时延后连接）。</summary>
        internal static int FindLinkableHostPrebuildAt(PlanetFactory factory, Vector3 dispenserPos)
        {
            if (factory?.prebuildPool == null) return 0;
            int best = 0;
            float bestD2 = float.MaxValue;
            for (int pb = 1; pb < factory.prebuildCursor && pb < factory.prebuildPool.Length; pb++)
            {
                if (factory.prebuildPool[pb].id != pb) continue;
                var item = LDB.items.Select(factory.prebuildPool[pb].protoId);
                var desc = item?.prefabDesc;
                if (desc == null) continue;
                bool linkable = desc.isBattleBase || desc.isStorage ||
                                desc.isAssembler ||
                                desc.isVeinCollector;
                if (!linkable) continue;
                var pos = factory.prebuildPool[pb].pos;
                Vector3 top = HostKinds.GetPlacementForPreview(item.ID, pos, factory.prebuildPool[pb].rot, desc,
                                                             ModConfig.ExtraTopOffset.Value).Position;
                float d2 = (top - dispenserPos).sqrMagnitude;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    best = pb;
                }
            }
            return bestD2 <= 1.5f * 1.5f ? best : 0;
        }
    }
}
