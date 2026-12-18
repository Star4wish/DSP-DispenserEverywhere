using System;
using System.Collections.Generic;

namespace DispenserEverywhere.Core
{
    /// <summary>
    /// 隐藏「产物配送器」（双配送器方案 A2）——每星球状态由 DispenserPlanetSystem 持有。
    ///
    /// 装配器族宿主的实体配送器连接后，在同虚拟仓储上再生一台真实但不显示的 dispenser 实体：
    ///   * 跳过 PlanetFactory.CreateEntityDisplayComponents（无模型 / 碰撞体 / 小地图 / 音频）；
    ///   * Supply + 仅伊卡洛斯 Supply，运输机免费补满，充电功率拉满；
    ///   * 筛选随宿主配方产物同步（单主产物 / MultipleDelivery 六格）；
    ///   * 拆除实体配送器或宿主时同步删除；隐藏映射随 DSPCore 星球系统写入 .dspcore。
    /// </summary>
    public sealed partial class DispenserPlanetSystem
    {
        private const int DispenserItemId = 2107;

        private static bool FeatureEnabled
        {
            get { return ModConfig.Enabled.Value && ModConfig.EnableHiddenProductDispenser.Value; }
        }

        // ------------------------------------------------------------------ 查询

        internal bool IsHiddenEntity(PlanetFactory factory, int entityId)
        {
            return factory != null && factory == Factory && entityId > 0 && _hostByHiddenEntity.ContainsKey(entityId);
        }

        internal int HiddenEntityForHost(int hostEntityId)
        {
            return _hiddenByHost.TryGetValue(hostEntityId, out int eid) ? eid : 0;
        }

        internal void CollectHiddenEntityIds(List<int> target)
        {
            if (target == null) return;
            foreach (var kv in _hiddenByHost) target.Add(kv.Value);
        }

        internal string DumpAll(PlanetFactory factory)
        {
            if (factory == null || factory.planet == null) return "no factory";
            var sb = new System.Text.StringBuilder();
            var hosts = new List<int>(_hiddenByHost.Keys);
            hosts.Sort();
            for (int i = 0; i < hosts.Count; i++) sb.AppendLine(DebugInfo(factory, hosts[i]));
            if (hosts.Count == 0) sb.AppendLine("本星球没有隐藏配送器");
            return sb.ToString();
        }

        internal string DebugInfo(PlanetFactory factory, int hostEntityId)
        {
            if (factory == null) return "no factory";
            int planetId = factory.planet != null ? factory.planet.id : 0;
            if (!_hiddenByHost.TryGetValue(hostEntityId, out int eid)) return "host " + hostEntityId + " 无隐藏配送器";
            if (!IsEntityAlive(factory, eid)) return "host " + hostEntityId + " 注册的隐藏实体 " + eid + " 已失效";
            var e = factory.entityPool[eid];
            var d = factory.transport != null && e.dispenserId > 0 && e.dispenserId < factory.transport.dispenserPool.Length
                ? factory.transport.dispenserPool[e.dispenserId] : null;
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

        // ------------------------------------------------------------------ 事件入口（补丁调用）

        internal void OnPhysicalDispenserConnected(PlanetFactory factory, int dispenserId)
        {
            if (!FeatureEnabled || factory == null || factory != Factory) return;
            var pool = factory.transport != null ? factory.transport.dispenserPool : null;
            if (pool == null || dispenserId <= 0 || dispenserId >= pool.Length) return;
            var d = pool[dispenserId];
            if (d == null || d.id != dispenserId || d.storage == null) return;
            var bottom = d.storage.bottomStorage ?? d.storage;
            int host = bottom.entityId;
            if (host <= 0 || !IsEntityAlive(factory, host)) return;
            if (HostKinds.Classify(factory, host) != HostKind.Assembler) return;

            _pendingEnsure.Add(host);
            _pendingSync.Add(host);
        }

        internal void OnRecipeChanged(PlanetFactory factory, int assemblerEntityId)
        {
            if (!FeatureEnabled || factory == null || factory != Factory) return;
            if (!IsEntityAlive(factory, assemblerEntityId)) return;
            if (factory.entityPool[assemblerEntityId].assemblerId <= 0) return;
            if (_hiddenByHost.ContainsKey(assemblerEntityId)) _pendingSync.Add(assemblerEntityId);
        }

        /// <summary>
        /// 拆除配送器组件后：先判断是否为隐藏配送器（只注销状态，不碰仓储）；
        /// 若是实体配送器且宿主为装配器，先同步删除隐藏配送器；最后回收无人使用的虚拟仓储。
        /// </summary>
        internal void HandleDispenserRemoved(PlanetFactory factory, int dispenserId, int removedEntityId, StorageComponent storage)
        {
            if (factory == null) return;

            if (removedEntityId > 0 && _hostByHiddenEntity.ContainsKey(removedEntityId))
            {
                UnregisterByEntity(removedEntityId);
                Log.Info("[HiddenDispenser] 隐藏配送器 entity=" + removedEntityId + " 已移除（注销）");
                return;
            }
            if (_removingHidden) return;

            if (ModConfig.Enabled.Value && storage != null)
            {
                var bottom = storage.bottomStorage ?? storage;
                int hostEntity = bottom.entityId;
                if (hostEntity > 0 && IsEntityAlive(factory, hostEntity)
                    && HostKinds.Classify(factory, hostEntity) == HostKind.Assembler)
                {
                    RemoveForHost(factory, hostEntity);
                }
            }

            if (!ModConfig.Enabled.Value || storage == null) return;
            var binding = FindBinding(storage);
            if (binding == null) return;

            UnregisterBinding(storage);
            var pool = factory.transport != null ? factory.transport.dispenserPool : null;
            if (pool != null)
            {
                for (int i = 1; i < pool.Length; i++)
                {
                    var d = pool[i];
                    if (d == null || d.id != i || d.storage == null) continue;
                    var bs = d.storage.bottomStorage ?? d.storage;
                    if (bs == binding.Storage || d.storage == binding.Storage || d.storage == storage) return;
                }
            }

            var fs = factory.factoryStorage;
            if (fs == null || fs.storagePool == null) return;
            int storageId = binding.Storage != null ? binding.Storage.id : 0;
            if (storageId > 0 && storageId < fs.storagePool.Length && fs.storagePool[storageId] != null)
            {
                fs.RemoveStorageComponent(storageId);
            }
            if (factory.entityPool != null && binding.HostEntityId > 0 && binding.HostEntityId < factory.entityPool.Length
                && factory.entityPool[binding.HostEntityId].storageId == storageId)
            {
                factory.entityPool[binding.HostEntityId].storageId = 0;
            }
            Log.Info("[Cleanup] 配送器 " + dispenserId + " 拆除，回收宿主 " + binding.HostEntityId + " 的虚拟仓储 " + storageId);
        }

        /// <summary>宿主拆除前：删除同宿主隐藏产物配送器，并断开所有指向虚拟仓储的配送器指针。</summary>
        internal void HandleHostRemoving(PlanetFactory factory, int hostEntityId)
        {
            if (!ModConfig.Enabled.Value || factory == null || factory.entityPool == null) return;
            if (!HostKinds.IsVirtual(HostKinds.Classify(factory, hostEntityId))) return;
            if (!IsEntityAlive(factory, hostEntityId)) return;

            int storageId = factory.entityPool[hostEntityId].storageId;
            if (storageId <= 0) return;
            var fs = factory.factoryStorage;
            if (fs == null || fs.storagePool == null || storageId >= fs.storagePool.Length) return;
            var storage = fs.storagePool[storageId];
            if (storage == null) return;

            try { RemoveForHost(factory, hostEntityId); } catch (Exception ex) { Log.Error("[HiddenDispenser] 宿主拆除同步删除隐藏配送器异常：" + ex); }

            var pool = factory.transport != null ? factory.transport.dispenserPool : null;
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
                        Log.Info("[Cleanup] 宿主 " + hostEntityId + " 拆除，断开配送器 " + i);
                    }
                }
            }
            UnregisterBinding(storage);
            _pendingEnsure.Remove(hostEntityId);
            _pendingSync.Remove(hostEntityId);
        }

        internal HostBinding FindBinding(StorageComponent storage)
        {
            if (storage == null) return null;
            var baseStorage = storage.bottomStorage ?? storage;
            if (_bindingsByStorageId.TryGetValue(baseStorage.id, out var binding)) return binding;
            if (storage.id > 0 && _bindingsByStorageId.TryGetValue(storage.id, out binding)) return binding;
            return null;
        }

        // ------------------------------------------------------------------ 创建 / 同步 / 删除

        internal int ForceEnsure(PlanetFactory factory, int hostEntityId)
        {
            if (factory != Factory) return 0;
            return EnsureFor(factory, hostEntityId);
        }

        private int EnsureFor(PlanetFactory factory, int hostEntityId)
        {
            if (!FeatureEnabled || factory == null || factory != Factory) return 0;
            if (!IsEntityAlive(factory, hostEntityId)) return 0;
            if (HostKinds.Classify(factory, hostEntityId) != HostKind.Assembler) return 0;

            if (_hiddenByHost.TryGetValue(hostEntityId, out int existing))
            {
                if (IsEntityAlive(factory, existing) && factory.entityPool[existing].dispenserId > 0)
                {
                    SyncProducts(factory, hostEntityId);
                    return existing;
                }
                UnregisterByHost(hostEntityId);
            }

            var storage = EnsureVirtualStorage(factory, hostEntityId);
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

            // 默认：向其他配送器配送 + 仅向伊卡洛斯配送；运输机免费补满；充电功率由 SetPCState 后置拉满。
            dispenser.storageMode = EStorageDeliveryMode.Supply;
            dispenser.playerMode = EPlayerDeliveryMode.Supply;
            dispenser.courierAutoReplenish = true;
            int maxCouriers = 10;
            var desc = HostKinds.PrefabDescByModelIndexSafe(entity.modelIndex);
            if (desc != null && desc.dispenserMaxCourierCount > 0) maxCouriers = desc.dispenserMaxCourierCount;
            dispenser.idleCourierCount = maxCouriers;
            dispenser.energy = 0;

            RegisterHiddenMapping(hostEntityId, eid, dispenser);
            Log.Info("[HiddenDispenser] 宿主 " + hostEntityId + "（" + factory.entityPool[hostEntityId].protoId + "）"
                     + " 创建隐藏产物配送器 entity=" + eid + " dispenser=" + dispenser.id
                     + " storage=" + storage.id + " couriers=" + maxCouriers);

            SyncProducts(factory, hostEntityId);
            return eid;
        }

        internal bool RemoveForHost(PlanetFactory factory, int hostEntityId)
        {
            if (factory == null || factory != Factory) return false;
            if (!_hiddenByHost.TryGetValue(hostEntityId, out int eid)) return false;
            UnregisterByHost(hostEntityId);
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

        internal int ForceSync(PlanetFactory factory, int hostEntityId)
        {
            if (factory == null || factory != Factory) return 0;
            if (!_hiddenByHost.ContainsKey(hostEntityId)) { _pendingEnsure.Add(hostEntityId); return 0; }
            SyncProducts(factory, hostEntityId);
            return _hiddenByHost.TryGetValue(hostEntityId, out int eid) ? eid : 0;
        }

        private void SyncProducts(PlanetFactory factory, int hostEntityId)
        {
            if (factory == null || factory != Factory) return;
            int planetId = factory.planet != null ? factory.planet.id : 0;
            if (!_hiddenByHost.TryGetValue(hostEntityId, out int eid)) return;
            if (!IsEntityAlive(factory, eid) || factory.entityPool[eid].dispenserId <= 0)
            {
                UnregisterByHost(hostEntityId);
                return;
            }
            var pool = factory.transport != null ? factory.transport.dispenserPool : null;
            if (pool == null) return;
            var dispenser = pool[factory.entityPool[eid].dispenserId];
            if (dispenser == null || dispenser.id != factory.entityPool[eid].dispenserId)
            {
                UnregisterByHost(hostEntityId);
                return;
            }

            var products = GetProducts(factory, hostEntityId);

            // 隐藏配送器也跟随宿主最终放置点，位置变化时同步实体数据。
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

            // 无 MD（或该配送器不在 MD 侧表）：只送主产物。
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

        // ------------------------------------------------------------------ 注册表辅助

        private void RegisterHiddenMapping(int hostEntityId, int hiddenEntityId, DispenserComponent dispenser)
        {
            _hiddenByHost[hostEntityId] = hiddenEntityId;
            _hostByHiddenEntity[hiddenEntityId] = hostEntityId;
            if (dispenser != null)
            {
                if (_hiddenComponentsByEntity.TryGetValue(hiddenEntityId, out var old) && old != dispenser)
                {
                    DispenserWeakIndex.RemoveHidden(old);
                }
                _hiddenComponentsByEntity[hiddenEntityId] = dispenser;
                DispenserWeakIndex.SetHidden(dispenser, this);
            }
        }

        private void UnregisterByHost(int hostEntityId)
        {
            _pendingEnsure.Remove(hostEntityId);
            _pendingSync.Remove(hostEntityId);
            if (!_hiddenByHost.TryGetValue(hostEntityId, out int eid)) return;
            _hiddenByHost.Remove(hostEntityId);
            _hostByHiddenEntity.Remove(eid);
            if (_hiddenComponentsByEntity.TryGetValue(eid, out var component))
            {
                _hiddenComponentsByEntity.Remove(eid);
                DispenserWeakIndex.RemoveHidden(component);
            }
        }

        private void UnregisterByEntity(int hiddenEntityId)
        {
            if (_hostByHiddenEntity.TryGetValue(hiddenEntityId, out int host))
            {
                _hostByHiddenEntity.Remove(hiddenEntityId);
                if (_hiddenByHost.TryGetValue(host, out int mapped) && mapped == hiddenEntityId) _hiddenByHost.Remove(host);
                _pendingEnsure.Remove(host);
                _pendingSync.Remove(host);
            }
            if (_hiddenComponentsByEntity.TryGetValue(hiddenEntityId, out var component))
            {
                _hiddenComponentsByEntity.Remove(hiddenEntityId);
                DispenserWeakIndex.RemoveHidden(component);
            }
        }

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
                if (!IsEntityAlive(factory, eid)) continue;
                factory.ReadObjectConn(eid, 0, out _, out int other, out _);
                if (other > 0) return i;
            }
            return 0;
        }

        private void SafeRemoveEntity(PlanetFactory factory, int entityId)
        {
            if (!IsEntityAlive(factory, entityId)) return;
            _removingHidden = true;
            try { factory.RemoveEntityWithComponents(entityId, false); }
            catch (Exception ex) { Log.Error("[HiddenDispenser] 回滚删除实体 " + entityId + " 异常：" + ex); }
            finally { _removingHidden = false; }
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
