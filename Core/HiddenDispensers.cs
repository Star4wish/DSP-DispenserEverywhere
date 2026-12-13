using System;
using System.Collections.Generic;
using UnityEngine;

namespace DispenserEverywhere.Core
{
    /// <summary>
    /// 隐藏「产物配送器」（双配送器方案 A2）。
    ///
    /// 生产建筑（装配器族）上允许挂一台实体配送器；本类在宿主同一虚拟仓储上再创建一台
    /// **真实但不显示**的 dispenser 实体：
    ///   - 创建后跳过 <c>PlanetFactory.CreateEntityDisplayComponents</c>（无模型/无碰撞体/不占小地图/不可点）；
    ///   - 默认 storageMode=Supply（向其他配送器配送）+ playerMode=Supply（仅向伊卡洛斯配送）；
    ///   - 筛选格随宿主配方产物同步（事件驱动：配方变化 / 创建 / 读档 / MD 可用性变化）；
    ///   - 拆除实体配送器或宿主时同步删除；
    ///   - 存档：隐藏实体随原版存档保存，读档后由纯连接判定重建注册表（不需要自定义存档段）。
    ///
    /// 与实体配送器的识别规则（纯连接判定）：同虚拟仓储下的 dispenser 中，
    /// 宿主 addon 槽（slot0 连接 → 宿主 slot13）指向的那台是实体配送器，其余是隐藏配送器。
    /// </summary>
    internal static class HiddenDispensers
    {
        private const int DispenserItemId = 2107;
        private const int MaxEntitiesPerFrame = 32;

        // key = (planetId << 32) | entityId
        private static readonly Dictionary<long, int> HiddenByHost = new Dictionary<long, int>();
        private static readonly Dictionary<long, int> HostByHiddenEntity = new Dictionary<long, int>();
        private static readonly HashSet<long> PendingEnsure = new HashSet<long>();
        private static readonly HashSet<long> PendingSync = new HashSet<long>();
        private static readonly Dictionary<int, PlanetFactory> Factories = new Dictionary<int, PlanetFactory>();
        private static readonly HashSet<int> ImportingPlanets = new HashSet<int>();
        private static readonly HashSet<int> ImportDirtyPlanets = new HashSet<int>();

        private static bool _creatingHidden;
        private static bool _connectingHidden;
        private static bool _removingHidden;

        internal static bool IsCreatingHidden { get { return _creatingHidden; } }
        internal static bool IsBusy { get { return _creatingHidden || _connectingHidden || _removingHidden; } }
        internal static bool IsImporting(int planetId) { return ImportingPlanets.Contains(planetId); }

        private static bool FeatureEnabled
        {
            get { return ModConfig.Enabled.Value && ModConfig.EnableHiddenProductDispenser.Value; }
        }

        private static long HostKey(int planetId, int hostEntityId)
        {
            return ((long)planetId << 32) | (uint)hostEntityId;
        }

        private static long EntityKey(int planetId, int entityId)
        {
            return ((long)planetId << 32) | (uint)entityId;
        }

        // ------------------------------------------------------------------ 查询

        internal static bool IsHiddenEntity(PlanetFactory factory, int entityId)
        {
            if (factory == null || factory.planet == null || entityId <= 0) return false;
            return HostByHiddenEntity.ContainsKey(EntityKey(factory.planet.id, entityId));
        }

        internal static bool IsHiddenDispenserId(int dispenserId)
        {
            if (dispenserId <= 0) return false;
            foreach (var kv in HostByHiddenEntity)
            {
                long ek = kv.Key;
                int eid = (int)(ek & 0xFFFFFFFF);
                // 走宿主工厂确认
                var factory = ResolveFactory((int)(ek >> 32));
                if (factory == null || eid <= 0 || eid >= factory.entityPool.Length) continue;
                if (factory.entityPool[eid].id != eid) continue;
                if (factory.entityPool[eid].dispenserId == dispenserId) return true;
            }
            return false;
        }

        internal static int HiddenEntityForHost(PlanetFactory factory, int hostEntityId)
        {
            if (factory == null || factory.planet == null) return 0;
            if (HiddenByHost.TryGetValue(HostKey(factory.planet.id, hostEntityId), out int eid)) return eid;
            return 0;
        }

        internal static void CollectHiddenEntityIds(int planetId, List<int> target)
        {
            if (target == null) return;
            foreach (var kv in HiddenByHost)
            {
                long hk = kv.Key;
                if ((int)(hk >> 32) != planetId) continue;
                target.Add(kv.Value);
            }
        }

        internal static string DumpAll(PlanetFactory factory)
        {
            if (factory == null || factory.planet == null) return "no factory";
            int planetId = factory.planet.id;
            var sb = new System.Text.StringBuilder();
            int n = 0;
            foreach (var kv in HiddenByHost)
            {
                if ((int)(kv.Key >> 32) != planetId) continue;
                int host = (int)(kv.Key & 0xFFFFFFFF);
                n++;
                sb.AppendLine(DebugInfo(factory, host));
            }
            if (n == 0) sb.AppendLine("本星球没有隐藏配送器");
            return sb.ToString();
        }

        internal static int ForceEnsure(PlanetFactory factory, int hostEntityId)
        {
            return EnsureFor(factory, hostEntityId);
        }

        internal static string DebugInfo(PlanetFactory factory, int hostEntityId)
        {
            if (factory == null) return "no factory";
            int planetId = factory.planet != null ? factory.planet.id : 0;
            long hk = HostKey(planetId, hostEntityId);
            if (!HiddenByHost.TryGetValue(hk, out int eid)) return "host " + hostEntityId + " 无隐藏配送器";
            if (eid <= 0 || eid >= factory.entityPool.Length || factory.entityPool[eid].id != eid)
                return "host " + hostEntityId + " 注册的隐藏实体 " + eid + " 已失效";
            var e = factory.entityPool[eid];
            var d = factory.transport != null && e.dispenserId > 0 ? factory.transport.dispenserPool[e.dispenserId] : null;
            if (d == null) return "hidden entity=" + eid + " dispenserId=" + e.dispenserId + " 组件缺失";
            var sides = MultipleDeliveryBridge.GetSideFilters(planetId, d.id);
            string sideText = sides == null ? "n/a" : (sides[0] + "," + sides[1] + "," + sides[2] + "," + sides[3] + "," + sides[4]);
            return "hidden entity=" + eid + " dispenser=" + d.id + " storageId=" + d.storageId
                   + " storage=" + (d.storage != null ? d.storage.id.ToString() : "null")
                   + " mode=" + d.storageMode + " playerMode=" + d.playerMode
                   + " filter=" + d.filter + " side=[" + sideText + "]"
                   + " couriers=" + d.idleCourierCount + "/auto=" + d.courierAutoReplenish
                   + " energy=" + d.energy + "/" + d.energyMax + " energyPerTick=" + d.energyPerTick
                   + " pcId=" + d.pcId
                   + " modelId=" + e.modelId + " colliderId=" + e.colliderId + " mmblockId=" + e.mmblockId
                   + " pos=" + e.pos.ToString("F2");
        }

        // ------------------------------------------------------------------ 生命周期入口

        internal static void OnFactoryImportBegin(PlanetFactory factory)
        {
            if (factory == null || factory.planet == null) return;
            int planetId = factory.planet.id;
            ImportingPlanets.Add(planetId);
            ImportDirtyPlanets.Add(planetId);
            ClearPlanet(planetId);
            Factories[planetId] = factory;
        }

        internal static void OnFactoryImportEnd(PlanetFactory factory)
        {
            if (factory == null || factory.planet == null) return;
            int planetId = factory.planet.id;
            ImportingPlanets.Remove(planetId);
            Factories[planetId] = factory;

            var pool = factory.transport != null ? factory.transport.dispenserPool : null;
            if (pool == null) return;
            int cursor = factory.transport.dispenserCursor;
            int registered = 0;
            for (int i = 1; i < cursor && i < pool.Length; i++)
            {
                var d = pool[i];
                if (d == null || d.id != i) continue;
                var storage = d.storage;
                if (storage == null) continue;
                var bottom = storage.bottomStorage != null ? storage.bottomStorage : storage;
                int host = bottom.entityId;
                if (host <= 0 || host >= factory.entityPool.Length || factory.entityPool[host].id != host) continue;
                if (HostKinds.Classify(factory, host) != HostKind.Assembler) continue;

                int eid = d.entityId;
                bool isPhysical = false;
                if (eid > 0 && eid < factory.entityPool.Length && factory.entityPool[eid].id == eid)
                {
                    factory.ReadObjectConn(eid, 0, out _, out int other, out _);
                    isPhysical = other > 0;
                }

                if (isPhysical)
                {
                    PendingEnsure.Add(HostKey(planetId, host));
                }
                else
                {
                    long hk = HostKey(planetId, host);
                    if (HiddenByHost.TryGetValue(hk, out int old) && old != eid)
                    {
                        Log.Warn("[HiddenDispenser] 宿主 " + host + " 存在多台隐藏配送器（" + old + "," + eid + "），保留 " + old);
                    }
                    else
                    {
                        HiddenByHost[hk] = eid;
                        HostByHiddenEntity[EntityKey(planetId, eid)] = host;
                        registered++;
                    }
                    PendingSync.Add(hk);
                }
            }
            ImportDirtyPlanets.Remove(planetId);
            Log.Info("[HiddenDispenser] 读档重建：隐藏 " + registered + " 台，待补建/同步队列 "
                     + PendingEnsure.Count + "/" + PendingSync.Count);
        }

        internal static void OnFactoryFree(int planetId)
        {
            ClearPlanet(planetId);
            Factories.Remove(planetId);
            ImportingPlanets.Remove(planetId);
        }

        /// <summary>实体配送器连接到虚拟仓储时调用（建造/蓝图粘贴/链接修复路径）。</summary>
        internal static void OnPhysicalDispenserConnected(PlanetFactory factory, int dispenserId)
        {
            if (!FeatureEnabled || factory == null || factory.planet == null) return;
            var pool = factory.transport != null ? factory.transport.dispenserPool : null;
            if (pool == null || dispenserId <= 0 || dispenserId >= pool.Length) return;
            var d = pool[dispenserId];
            if (d == null || d.id != dispenserId || d.storage == null) return;
            var bottom = d.storage.bottomStorage != null ? d.storage.bottomStorage : d.storage;
            int host = bottom.entityId;
            if (host <= 0) return;
            if (HostKinds.Classify(factory, host) != HostKind.Assembler) return;

            int planetId = factory.planet.id;
            Factories[planetId] = factory;
            PendingEnsure.Add(HostKey(planetId, host));
            PendingSync.Add(HostKey(planetId, host));
        }

        /// <summary>配方变化（UI 改配方 / 粘贴建筑设置）时调用。</summary>
        internal static void OnRecipeChanged(PlanetFactory factory, int assemblerEntityId)
        {
            if (!FeatureEnabled || factory == null || factory.planet == null) return;
            if (assemblerEntityId <= 0 || assemblerEntityId >= factory.entityPool.Length) return;
            if (factory.entityPool[assemblerEntityId].id != assemblerEntityId) return;
            if (factory.entityPool[assemblerEntityId].assemblerId <= 0) return;
            int planetId = factory.planet.id;
            Factories[planetId] = factory;
            long hk = HostKey(planetId, assemblerEntityId);
            if (HiddenByHost.ContainsKey(hk)) PendingSync.Add(hk);
        }

        /// <summary>实体配送器拆除后调用（Postfix）。</summary>
        internal static void OnDispenserRemoved(PlanetFactory factory, int dispenserId, int removedEntityId, StorageComponent storage)
        {
            if (!ModConfig.Enabled.Value || factory == null || factory.planet == null) return;
            int planetId = factory.planet.id;

            if (removedEntityId > 0)
            {
                long ek = EntityKey(planetId, removedEntityId);
                if (HostByHiddenEntity.TryGetValue(ek, out int host))
                {
                    UnregisterByEntity(ek, host);
                    Log.Info("[HiddenDispenser] 隐藏配送器 entity=" + removedEntityId + " 已移除（注销）");
                    return;
                }
            }
            if (_removingHidden) return;

            int hostEntity = 0;
            if (storage != null)
            {
                var bottom = storage.bottomStorage != null ? storage.bottomStorage : storage;
                hostEntity = bottom.entityId;
            }
            if (hostEntity <= 0) return;
            if (HostKinds.Classify(factory, hostEntity) != HostKind.Assembler) return;
            RemoveForHost(factory, hostEntity);
        }

        /// <summary>宿主拆除前调用：先删掉隐藏配送器（无 addon 连接，原版不会自动清）。</summary>
        internal static void OnHostRemoving(PlanetFactory factory, int hostEntityId)
        {
            if (!ModConfig.Enabled.Value || factory == null) return;
            RemoveForHost(factory, hostEntityId);
        }

        // ------------------------------------------------------------------ 主线程 Tick

        /// <summary>主线程每帧调用：只处理事件队列（不做全量扫描）。</summary>
        internal static void Update()
        {
            if (!ModConfig.Enabled.Value) return;
            if (PendingEnsure.Count == 0 && PendingSync.Count == 0) return;

            if (PendingEnsure.Count > 0)
            {
                var keys = new long[Math.Min(PendingEnsure.Count, MaxEntitiesPerFrame)];
                int n = 0;
                foreach (var k in PendingEnsure)
                {
                    keys[n++] = k;
                    if (n >= keys.Length) break;
                }
                for (int i = 0; i < n; i++)
                {
                    PendingEnsure.Remove(keys[i]);
                    int planetId = (int)(keys[i] >> 32);
                    int host = (int)(keys[i] & 0xFFFFFFFF);
                    var factory = ResolveFactory(planetId);
                    if (factory == null) continue;
                    try { EnsureFor(factory, host); }
                    catch (Exception ex) { Log.Error("[HiddenDispenser] 创建隐藏配送器失败 host=" + host + "：" + ex); }
                }
            }

            if (PendingSync.Count > 0)
            {
                var keys = new long[Math.Min(PendingSync.Count, MaxEntitiesPerFrame)];
                int n = 0;
                foreach (var k in PendingSync)
                {
                    keys[n++] = k;
                    if (n >= keys.Length) break;
                }
                for (int i = 0; i < n; i++)
                {
                    PendingSync.Remove(keys[i]);
                    int planetId = (int)(keys[i] >> 32);
                    int host = (int)(keys[i] & 0xFFFFFFFF);
                    var factory = ResolveFactory(planetId);
                    if (factory == null) continue;
                    try { SyncProducts(factory, host); }
                    catch (Exception ex) { Log.Error("[HiddenDispenser] 同步产物筛选失败 host=" + host + "：" + ex); }
                }
            }
        }

        // ------------------------------------------------------------------ 创建 / 删除

        private static int EnsureFor(PlanetFactory factory, int hostEntityId)
        {
            if (!FeatureEnabled || factory == null || factory.planet == null) return 0;
            if (hostEntityId <= 0 || hostEntityId >= factory.entityPool.Length || factory.entityPool[hostEntityId].id != hostEntityId)
                return 0;
            if (HostKinds.Classify(factory, hostEntityId) != HostKind.Assembler) return 0;

            int planetId = factory.planet.id;
            long hk = HostKey(planetId, hostEntityId);

            if (HiddenByHost.TryGetValue(hk, out int existing))
            {
                if (IsEntityAlive(factory, existing) && factory.entityPool[existing].dispenserId > 0)
                {
                    SyncProducts(factory, hostEntityId);
                    return existing;
                }
                UnregisterByHost(hk);
            }

            var storage = VirtualStorages.EnsureFor(factory, hostEntityId);
            if (storage == null) return 0;

            int physical = FindPhysicalDispenser(factory, hostEntityId, storage);
            if (physical <= 0)
            {
                Log.Debug("[HiddenDispenser] 宿主 " + hostEntityId + " 还没有实体配送器，暂不创建隐藏配送器");
                return 0;
            }

            var item = LDB.items.Select(DispenserItemId);
            if (item == null)
            {
                Log.Warn("[HiddenDispenser] 找不到配送器物品 " + DispenserItemId);
                return 0;
            }

            var hostData = factory.entityPool[hostEntityId];
            var placement = HostKinds.GetPlacement(factory, hostEntityId, 0f);
            var ed = default(EntityData);
            ed.protoId = (short)DispenserItemId;
            ed.modelIndex = (short)item.ModelIndex;
            ed.pos = placement.Position;
            ed.rot = placement.Rotation;
            ed.alt = ed.pos.magnitude;
            ed.localized = true;

            int eid;
            _creatingHidden = true;
            try
            {
                eid = factory.AddEntityDataWithComponents(ed, 0);
            }
            catch (Exception ex)
            {
                Log.Error("[HiddenDispenser] AddEntityDataWithComponents 异常：" + ex);
                return 0;
            }
            finally
            {
                _creatingHidden = false;
            }
            if (eid <= 0) return 0;

            var entity = factory.entityPool[eid];
            if (entity.id != eid || entity.dispenserId <= 0)
            {
                Log.Warn("[HiddenDispenser] 实体 " + eid + " 未创建出 dispenser 组件（dispenserId=" + entity.dispenserId + "），回滚");
                SafeRemoveEntity(factory, eid);
                return 0;
            }

            var dispenser = factory.transport.dispenserPool[entity.dispenserId];
            bool prevConnecting = _connectingHidden;
            _connectingHidden = true;
            try
            {
                factory.transport.ConnectToDispenser(dispenser.id, storage.id);
            }
            finally
            {
                _connectingHidden = prevConnecting;
            }
            if (dispenser.storage == null)
            {
                Log.Warn("[HiddenDispenser] 隐藏配送器 " + dispenser.id + " 连接虚拟仓储 " + storage.id + " 失败，回滚");
                SafeRemoveEntity(factory, eid);
                return 0;
            }

            // 默认状态：向其他配送器配送 + 仅向伊卡洛斯配送；运输机免费补满；能量从 0 开始（充电功率由 SetPCState 补丁拉满）
            dispenser.storageMode = EStorageDeliveryMode.Supply;
            dispenser.playerMode = EPlayerDeliveryMode.Supply;
            dispenser.courierAutoReplenish = true;
            int maxCouriers = 10;
            var desc = HostKinds.PrefabDescByModelIndexSafe(entity.modelIndex);
            if (desc != null && desc.dispenserMaxCourierCount > 0) maxCouriers = desc.dispenserMaxCourierCount;
            dispenser.idleCourierCount = maxCouriers;
            dispenser.energy = 0;

            HiddenByHost[hk] = eid;
            HostByHiddenEntity[EntityKey(planetId, eid)] = hostEntityId;
            Factories[planetId] = factory;

            Log.Info("[HiddenDispenser] 宿主 " + hostEntityId + "（" + factory.entityPool[hostEntityId].protoId + "）"
                     + " 创建隐藏产物配送器 entity=" + eid + " dispenser=" + dispenser.id
                     + " storage=" + storage.id + " couriers=" + maxCouriers);

            SyncProducts(factory, hostEntityId);
            return eid;
        }

        internal static bool RemoveForHost(PlanetFactory factory, int hostEntityId)
        {
            if (factory == null || factory.planet == null) return false;
            long hk = HostKey(factory.planet.id, hostEntityId);
            if (!HiddenByHost.TryGetValue(hk, out int eid)) return false;
            UnregisterByHost(hk);
            if (!IsEntityAlive(factory, eid))
            {
                Log.Debug("[HiddenDispenser] 宿主 " + hostEntityId + " 的隐藏实体 " + eid + " 已不存在，仅清理注册");
                return true;
            }
            _removingHidden = true;
            try
            {
                factory.RemoveEntityWithComponents(eid, false);
                Log.Info("[HiddenDispenser] 宿主 " + hostEntityId + " 的隐藏产物配送器 entity=" + eid + " 已同步删除");
            }
            catch (Exception ex)
            {
                Log.Error("[HiddenDispenser] 删除隐藏配送器 entity=" + eid + " 异常：" + ex);
            }
            finally
            {
                _removingHidden = false;
            }
            return true;
        }

        internal static int ForceSync(PlanetFactory factory, int hostEntityId)
        {
            if (factory == null || factory.planet == null) return 0;
            long hk = HostKey(factory.planet.id, hostEntityId);
            if (!HiddenByHost.ContainsKey(hk)) { PendingEnsure.Add(hk); return 0; }
            SyncProducts(factory, hostEntityId);
            return HiddenByHost[hk];
        }

        private static void SyncProducts(PlanetFactory factory, int hostEntityId)
        {
            if (factory == null || factory.planet == null) return;
            int planetId = factory.planet.id;
            long hk = HostKey(planetId, hostEntityId);
            if (!HiddenByHost.TryGetValue(hk, out int eid)) return;
            if (!IsEntityAlive(factory, eid) || factory.entityPool[eid].dispenserId <= 0)
            {
                UnregisterByHost(hk);
                return;
            }
            var pool = factory.transport != null ? factory.transport.dispenserPool : null;
            if (pool == null) return;
            var dispenser = pool[factory.entityPool[eid].dispenserId];
            if (dispenser == null || dispenser.id != factory.entityPool[eid].dispenserId)
            {
                UnregisterByHost(hk);
                return;
            }

            var products = GetProducts(factory, hostEntityId);

            // 位置覆盖（v1.2.1）：隐藏配送器也跟随宿主的最终放置点
            var placement = HostKinds.GetPlacement(factory, hostEntityId, 0f);
            var hiddenEntity = factory.entityPool[eid];
            if (hiddenEntity.id == eid && (hiddenEntity.pos - placement.Position).sqrMagnitude > 0.0025f)
            {
                hiddenEntity.pos = placement.Position;
                hiddenEntity.rot = placement.Rotation;
                hiddenEntity.alt = placement.Position.magnitude;
                factory.entityPool[eid] = hiddenEntity;
            }

            bool md = MultipleDeliveryBridge.IsAvailable;
            int first = products.Count > 0 ? products[0] : 0;

            bool changed = dispenser.filter != first;
            bool[] desiredSides = new bool[5];
            int sideCount = 0;
            if (md && products.Count > 1)
            {
                for (int i = 1; i < products.Count && sideCount < 5; i++) desiredSides[sideCount++] = true;
                var sides = MultipleDeliveryBridge.GetSideFilters(planetId, dispenser.id);
                if (sides == null) changed = true;
                else
                {
                    for (int i = 0; i < 5; i++)
                    {
                        int want = i < sideCount ? products[i + 1] : 0;
                        if (sides[i] != want) { changed = true; break; }
                    }
                }
            }
            else if (md && products.Count <= 1)
            {
                var sides = MultipleDeliveryBridge.GetSideFilters(planetId, dispenser.id);
                if (sides != null)
                {
                    for (int i = 0; i < 5; i++) if (sides[i] != 0) { changed = true; break; }
                }
            }

            if (!changed && dispenser.storageMode == EStorageDeliveryMode.Supply
                && dispenser.playerMode == EPlayerDeliveryMode.Supply)
            {
                return;
            }

            dispenser.storageMode = EStorageDeliveryMode.Supply;
            dispenser.playerMode = EPlayerDeliveryMode.Supply;

            if (products.Count == 0)
            {
                if (md)
                {
                    for (int i = 0; i < 5; i++) MultipleDeliveryBridge.TrySetSideFilter(planetId, dispenser.id, i, 0);
                }
                if (dispenser.filter != 0) factory.transport.SetDispenserFilter(dispenser.id, 0);
                try { factory.transport.RefreshDispenserTraffic(dispenser.id); } catch { }
                Log.Info("[HiddenDispenser] 宿主 " + hostEntityId + " 配方为空，清空隐藏配送器筛选");
                return;
            }

            if (md && MultipleDeliveryBridge.TryApplySixSlotFilters(factory, dispenser, products))
            {
                Log.Info("[HiddenDispenser] 宿主 " + hostEntityId + " 产物同步（MD 六格）：" + JoinInts(products));
                return;
            }

            // 无 MD（或该配送器不在 MD 侧表）：只送主产物
            if (dispenser.filter != first) factory.transport.SetDispenserFilter(dispenser.id, first);
            try { factory.transport.RefreshDispenserTraffic(dispenser.id); } catch { }
            Log.Info("[HiddenDispenser] 宿主 " + hostEntityId + " 产物同步（单格主产物）：" + first);
        }

        private static List<int> GetProducts(PlanetFactory factory, int hostEntityId)
        {
            var list = new List<int>();
            if (factory == null || factory.factorySystem == null || factory.factorySystem.assemblerPool == null) return list;
            if (hostEntityId <= 0 || hostEntityId >= factory.entityPool.Length) return list;
            int asmId = factory.entityPool[hostEntityId].assemblerId;
            if (asmId <= 0 || asmId >= factory.factorySystem.assemblerPool.Length) return list;
            var asm = factory.factorySystem.assemblerPool[asmId];
            if (asm.id != asmId) return list;
            var data = asm.recipeExecuteData;
            if (data == null || data.products == null) return list;
            for (int i = 0; i < data.products.Length; i++)
            {
                int p = data.products[i];
                if (p > 0 && !list.Contains(p)) list.Add(p);
            }
            return list;
        }

        // ------------------------------------------------------------------ 辅助

        private static int FindPhysicalDispenser(PlanetFactory factory, int hostEntityId, StorageComponent storage)
        {
            var pool = factory.transport != null ? factory.transport.dispenserPool : null;
            if (pool == null) return 0;
            int cursor = factory.transport.dispenserCursor;
            for (int i = 1; i < cursor && i < pool.Length; i++)
            {
                var d = pool[i];
                if (d == null || d.id != i || d.storage == null) continue;
                if (d.storage.id != storage.id && d.storage.bottomStorage != storage && d.storage != storage) continue;
                int eid = d.entityId;
                if (eid <= 0 || eid >= factory.entityPool.Length || factory.entityPool[eid].id != eid) continue;
                factory.ReadObjectConn(eid, 0, out _, out int other, out _);
                if (other > 0) return i;
            }
            return 0;
        }

        private static bool IsEntityAlive(PlanetFactory factory, int entityId)
        {
            return factory != null && factory.entityPool != null
                   && entityId > 0 && entityId < factory.entityPool.Length
                   && factory.entityPool[entityId].id == entityId;
        }

        private static void SafeRemoveEntity(PlanetFactory factory, int entityId)
        {
            if (!IsEntityAlive(factory, entityId)) return;
            _removingHidden = true;
            try { factory.RemoveEntityWithComponents(entityId, false); }
            catch (Exception ex) { Log.Error("[HiddenDispenser] 回滚删除实体 " + entityId + " 异常：" + ex); }
            finally { _removingHidden = false; }
        }

        private static void UnregisterByHost(long hostKey)
        {
            if (HiddenByHost.TryGetValue(hostKey, out int eid))
            {
                HiddenByHost.Remove(hostKey);
                int planetId = (int)(hostKey >> 32);
                HostByHiddenEntity.Remove(EntityKey(planetId, eid));
            }
            PendingEnsure.Remove(hostKey);
            PendingSync.Remove(hostKey);
        }

        private static void UnregisterByEntity(long entityKey, int hostEntityId)
        {
            HostByHiddenEntity.Remove(entityKey);
            int planetId = (int)(entityKey >> 32);
            long hk = HostKey(planetId, hostEntityId);
            if (HiddenByHost.TryGetValue(hk, out int eid) && eid == (int)(entityKey & 0xFFFFFFFF))
            {
                HiddenByHost.Remove(hk);
            }
            PendingEnsure.Remove(hk);
            PendingSync.Remove(hk);
        }

        private static void ClearPlanet(int planetId)
        {
            List<long> dead = null;
            foreach (var kv in HiddenByHost)
            {
                if ((int)(kv.Key >> 32) != planetId) continue;
                dead = dead ?? new List<long>();
                dead.Add(kv.Key);
            }
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++)
                {
                    int eid = HiddenByHost[dead[i]];
                    HostByHiddenEntity.Remove(EntityKey(planetId, eid));
                    HiddenByHost.Remove(dead[i]);
                }
            }
            PendingEnsure.RemoveWhere(k => (int)(k >> 32) == planetId);
            PendingSync.RemoveWhere(k => (int)(k >> 32) == planetId);
        }

        private static PlanetFactory ResolveFactory(int planetId)
        {
            if (Factories.TryGetValue(planetId, out var f) && f != null && f.planet != null) return f;
            var arr = GameMain.data != null ? GameMain.data.factories : null;
            if (arr != null)
            {
                int count = GameMain.data.factoryCount;
                for (int i = 0; i < count && i < arr.Length; i++)
                {
                    var cand = arr[i];
                    if (cand != null && cand.planet != null && cand.planet.id == planetId)
                    {
                        Factories[planetId] = cand;
                        return cand;
                    }
                }
            }
            return null;
        }

        private static string JoinInts(List<int> list)
        {
            if (list == null || list.Count == 0) return "";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(list[i]);
            }
            return sb.ToString();
        }
    }
}
