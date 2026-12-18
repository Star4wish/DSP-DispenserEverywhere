using System;
using System.Collections.Generic;
using UnityEngine;

namespace DispenserEverywhere.Core
{
    /// <summary>
    /// 建造成对修复器（每星球系统内一个实例）。
    ///
    /// 蓝图粘贴时所有建筑先成为预建造，再以不确定顺序实体化。原版只在自己实体化时拷贝自己的连接，
    /// 不会替另一侧补虚拟仓储或修复指向预建造负 id 的连接。本类在每次实体化后做一次幂等修复：
    ///   * 新实体是配送器：解析 slot0 → 宿主（实体 / 预建造映射 / 顶面位置兜底），补仓储并连接；
    ///   * 新实体是宿主：扫描尚未连接的配送器，按预建造引用或位置匹配补连接。
    /// 映射表归本实例所有，随星球系统创建和释放，不再使用跨存档静态字典。
    /// </summary>
    internal sealed class DispenserLinker
    {
        private readonly DispenserPlanetSystem _system;
        private readonly Dictionary<int, int> _prebuildToEntity = new Dictionary<int, int>();
        private int[] _areaIds = new int[256];

        internal DispenserLinker(DispenserPlanetSystem system)
        {
            _system = system;
        }

        internal int MappingCount { get { return _prebuildToEntity.Count; } }

        internal void Clear()
        {
            _prebuildToEntity.Clear();
        }

        // ---------------------------------------------------------------- 映射表

        internal void RegisterPrebuildEntity(int prebuildId, int entityId)
        {
            if (prebuildId <= 0 || entityId <= 0) return;
            var factory = _system.Factory;
            if (factory == null) return;
            if (_prebuildToEntity.Count > 200000) _prebuildToEntity.Clear();
            _prebuildToEntity[prebuildId] = entityId;
        }

        internal bool TryMapPrebuild(PlanetFactory factory, int prebuildId, out int entityId)
        {
            entityId = 0;
            if (factory == null || factory.entityPool == null || prebuildId <= 0) return false;
            if (!_prebuildToEntity.TryGetValue(prebuildId, out entityId)) return false;
            // 预建造 id 会被回收复用：目标实体必须仍然有效，否则视为陈旧映射。
            if (entityId <= 0 || entityId >= factory.entityPool.Length || factory.entityPool[entityId].id != entityId)
            {
                _prebuildToEntity.Remove(prebuildId);
                entityId = 0;
                return false;
            }
            return true;
        }

        internal void ClearPrebuild(int prebuildId)
        {
            if (prebuildId > 0) _prebuildToEntity.Remove(prebuildId);
        }

        // ---------------------------------------------------------------- 入口

        internal void OnEntityBuilt(PlanetFactory factory, int entityId, int prebuildId)
        {
            if (factory == null || factory.entityPool == null || entityId <= 0) return;
            if (entityId >= factory.entityPool.Length || factory.entityPool[entityId].id != entityId) return;
            // 隐藏产物配送器由 Hidden partial 自己管理连接，不参与成对修复（避免写出 addon 连接）。
            if (_system.IsCreatingHidden || _system.IsHiddenEntity(factory, entityId)) return;

            if (prebuildId > 0) RegisterPrebuildEntity(prebuildId, entityId);

            var desc = HostKinds.Desc(factory, entityId);
            if (desc == null) return;

            if (desc.isDispenser)
            {
                RepairDispenser(factory, entityId);
                return;
            }

            var kind = HostKinds.Classify(factory, entityId);
            if (kind == HostKind.Assembler || kind == HostKind.BigMiner
                || kind == HostKind.BattleBase || kind == HostKind.RealStorage)
            {
                RepairHost(factory, entityId, prebuildId);
            }
        }

        // ---------------------------------------------------------------- 配送器侧修复

        internal bool RepairDispenser(PlanetFactory factory, int dispenserEntityId)
        {
            if (factory == null || factory.entityPool == null) return false;
            if (dispenserEntityId <= 0 || dispenserEntityId >= factory.entityPool.Length) return false;
            var transport = factory.transport;
            if (transport == null || transport.dispenserPool == null) return false;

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

            if (host <= 0) host = FindLinkableHostAt(factory, factory.entityPool[dispenserEntityId].pos);

            if (host > 0) return Link(factory, dispenser, host);

            // 宿主仍是预建造：保留负引用，等宿主实体化后由 RepairHost 收尾。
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

        internal void RepairHost(PlanetFactory factory, int hostEntityId, int hostPrebuildId)
        {
            var transport = factory.transport;
            var pool = transport != null ? transport.dispenserPool : null;
            if (pool == null) return;

            for (int i = 1; i < pool.Length; i++)
            {
                var dispenser = pool[i];
                if (dispenser == null || dispenser.id != i || dispenser.entityId <= 0) continue;
                if (IsLinked(factory, dispenser)) continue;

                factory.ReadObjectConn(dispenser.entityId, 0, out _, out int other, out _);
                bool match;
                if (hostPrebuildId > 0 && other == -hostPrebuildId) match = true;
                else if (other > 0 && other == hostEntityId) match = true;
                else if (other == 0) match = IsNearHostTop(factory, hostEntityId, dispenser.entityId);
                else match = false;

                if (match && Link(factory, dispenser, hostEntityId))
                {
                    Log.Info("[Linker] 宿主 " + hostEntityId + " 实体化后补齐配送器 " + i + " 的连接");
                }
            }
        }

        // ---------------------------------------------------------------- 连接

        internal bool Link(PlanetFactory factory, DispenserComponent dispenser, int hostEntityId)
        {
            if (factory == null || dispenser == null || hostEntityId <= 0) return false;
            if (factory.entityPool == null || hostEntityId >= factory.entityPool.Length) return false;
            if (factory.entityPool[hostEntityId].id != hostEntityId) return false;

            var kind = HostKinds.Classify(factory, hostEntityId);
            StorageComponent storage = null;
            if (HostKinds.IsVirtual(kind))
            {
                storage = _system.EnsureVirtualStorage(factory, hostEntityId);
                if (storage != null) _system.RegisterBinding(factory, hostEntityId, kind, storage);
            }
            else if (kind == HostKind.RealStorage || kind == HostKind.BattleBase)
            {
                int storageId = factory.entityPool[hostEntityId].storageId;
                var fs = factory.factoryStorage;
                if (storageId > 0 && fs != null && fs.storagePool != null && storageId < fs.storagePool.Length)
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

            // 双向写连接：配送器 slot0 ↔ 宿主 slot13（WriteObjectConn 自身会写对向槽）。
            factory.WriteObjectConn(dispenser.entityId, 0, isOutput: false, hostEntityId, PlanetFactory.kAddonSlot);

            Log.Info("[Linker] 连接完成：配送器 " + dispenser.id + "（entity " + dispenser.entityId
                     + "）↔ 宿主 " + hostEntityId + "（" + kind + "），仓储 " + storage.id);
            return true;
        }

        // ---------------------------------------------------------------- 无状态查询

        internal static bool IsLinked(PlanetFactory factory, DispenserComponent dispenser)
        {
            if (factory == null || dispenser == null) return false;
            var storage = dispenser.storage;
            if (storage == null || storage.id <= 0 || storage.entityId <= 0) return false;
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

        /// <summary>按宿主最终顶面位置在附近找可挂载实体。</summary>
        internal static int FindLinkableHostAt(PlanetFactory factory, Vector3 dispenserPos)
        {
            if (factory == null || factory.entityPool == null) return 0;
            int cursor = 0;
            var areaIds = new int[256];
            int n;
            try
            {
                n = factory.GetEntitiesInArea(dispenserPos, 5f, ref areaIds, ref cursor, ignoreAltitude: false);
            }
            catch
            {
                return 0;
            }
            int best = 0;
            float bestD2 = float.MaxValue;
            for (int i = 0; i < n && i < areaIds.Length; i++)
            {
                int id = areaIds[i];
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

        /// <summary>按宿主最终顶面位置在预建造池里找可挂载宿主（用于蓝图「配送器先建」时延后连接）。</summary>
        internal static int FindLinkableHostPrebuildAt(PlanetFactory factory, Vector3 dispenserPos)
        {
            if (factory == null || factory.prebuildPool == null) return 0;
            int best = 0;
            float bestD2 = float.MaxValue;
            for (int pb = 1; pb < factory.prebuildCursor && pb < factory.prebuildPool.Length; pb++)
            {
                if (factory.prebuildPool[pb].id != pb) continue;
                var item = LDB.items.Select(factory.prebuildPool[pb].protoId);
                var desc = item != null ? item.prefabDesc : null;
                if (desc == null) continue;
                bool linkable = desc.isBattleBase || desc.isStorage || desc.isAssembler || desc.isVeinCollector;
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
