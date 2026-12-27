using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace DispenserEverywhere.Core
{
    /// <summary>
    /// 配送器全建筑挂载的每星球运行时系统（MOD 自管，随 PlanetFactory 懒创建）。
    ///
    /// 接管原静态字典的全部职责：
    ///   * 虚拟仓储绑定（只在本星球工厂内有效）；
    ///   * 蓝图成对修复的「预建造 → 实体」映射；
    ///   * 隐藏产物配送器的注册表、事件队列与主线程 Tick；
    ///   * 隐藏映射通过 DSPCore 0.3.0 的 mod.Save.Register 写入 .dspcore 侧车，
    ///     并在缺少侧车数据时从原版连接关系自愈重建。
    /// </summary>
    public sealed partial class DispenserPlanetSystem
    {
        private const int SaveFormatVersion = 1;
        private const int MaxPlanetsInSave = 1024;
        private const int MaxEntitiesPerTick = 32;

        private static readonly object ActiveLock = new object();
        private static readonly object HintsLock = new object();
        private static readonly List<DispenserPlanetSystem> ActiveSystems = new List<DispenserPlanetSystem>();
        private static readonly ConditionalWeakTable<PlanetFactory, DispenserPlanetSystem> Systems =
            new ConditionalWeakTable<PlanetFactory, DispenserPlanetSystem>();
        private static readonly Dictionary<int, Dictionary<int, int>> RestoredHiddenHints =
            new Dictionary<int, Dictionary<int, int>>();

        private readonly Dictionary<int, HostBinding> _bindingsByStorageId = new Dictionary<int, HostBinding>();
        private readonly Dictionary<int, int> _hiddenByHost = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _hostByHiddenEntity = new Dictionary<int, int>();
        private readonly Dictionary<int, DispenserComponent> _hiddenComponentsByEntity = new Dictionary<int, DispenserComponent>();
        private readonly HashSet<int> _pendingEnsure = new HashSet<int>();
        private readonly HashSet<int> _pendingSync = new HashSet<int>();
        private readonly DispenserLinker _linker;

        private bool _creatingHidden;
        private bool _connectingHidden;
        private bool _removingHidden;
        private bool _importing;
        private bool _processingQueues;

        private DispenserPlanetSystem(PlanetFactory factory)
        {
            Factory = factory;
            _linker = new DispenserLinker(this);
            lock (ActiveLock) ActiveSystems.Add(this);
        }

        internal PlanetFactory Factory { get; }
        internal DispenserLinker Linker { get { return _linker; } }
        internal bool IsCreatingHidden { get { return _creatingHidden; } }
        internal bool IsImporting { get { return _importing; } }
        internal bool IsBusy { get { return _creatingHidden || _connectingHidden || _removingHidden; } }
        internal int PendingEnsureCount { get { return _pendingEnsure.Count; } }
        internal int PendingSyncCount { get { return _pendingSync.Count; } }
        internal int BindingCount { get { return _bindingsByStorageId.Count; } }
        internal int HiddenCount { get { return _hiddenByHost.Count; } }

        internal static bool TryGet(PlanetFactory factory, out DispenserPlanetSystem system)
        {
            system = null;
            if (factory == null) return false;
            lock (ActiveLock)
            {
                system = Systems.GetValue(factory, f => new DispenserPlanetSystem(f));
            }
            return true;
        }

        internal static bool TryGetExisting(PlanetFactory factory, out DispenserPlanetSystem system)
        {
            system = null;
            if (factory == null) return false;
            lock (ActiveLock)
            {
                return Systems.TryGetValue(factory, out system);
            }
        }

        private static bool IsEntityAlive(PlanetFactory factory, int entityId)
        {
            return factory != null && factory.entityPool != null
                   && entityId > 0 && entityId < factory.entityPool.Length
                   && factory.entityPool[entityId].id == entityId;
        }

        // ------------------------------------------------------------------ 存档（DSPCore mod.Save）

        internal static void SaveHiddenMappings(BinaryWriter writer)
        {
            if (writer == null) return;
            var byPlanet = new Dictionary<int, List<KeyValuePair<int, int>>>();
            DispenserPlanetSystem[] snapshot;
            lock (ActiveLock) snapshot = ActiveSystems.ToArray();
            for (int i = 0; i < snapshot.Length; i++)
            {
                var system = snapshot[i];
                var factory = system.Factory;
                if (factory == null || factory.planet == null || factory.entityPool == null) continue;
                int planetId = factory.planet.id;
                if (planetId <= 0) continue;
                foreach (var kv in system._hiddenByHost)
                {
                    if (!IsEntityAlive(factory, kv.Key) || !IsEntityAlive(factory, kv.Value)) continue;
                    if (!byPlanet.TryGetValue(planetId, out var pairs))
                    {
                        pairs = new List<KeyValuePair<int, int>>();
                        byPlanet[planetId] = pairs;
                    }
                    pairs.Add(kv);
                }
            }

            var planetIds = new List<int>(byPlanet.Keys);
            planetIds.Sort();
            int total = 0;
            writer.Write(SaveFormatVersion);
            writer.Write(planetIds.Count);
            for (int i = 0; i < planetIds.Count; i++)
            {
                int planetId = planetIds[i];
                var pairs = byPlanet[planetId];
                pairs.Sort((a, b) => a.Key.CompareTo(b.Key));
                writer.Write(planetId);
                writer.Write(pairs.Count);
                for (int j = 0; j < pairs.Count; j++)
                {
                    writer.Write(pairs[j].Key);
                    writer.Write(pairs[j].Value);
                }
                total += pairs.Count;
            }
            Log.Debug("[PlanetSystem] 保存隐藏映射 " + total + " 条（" + planetIds.Count + " 个星球）");
        }

        internal static void LoadHiddenMappings(BinaryReader reader)
        {
            ResetAllRuntimeState();
            if (reader == null) return;
            int version = reader.ReadInt32();
            if (version < 1 || version > SaveFormatVersion)
            {
                Log.Warn("[PlanetSystem] 忽略不支持的星球系统存档版本 " + version);
                return;
            }
            int planetCount = reader.ReadInt32();
            if (planetCount < 0 || planetCount > MaxPlanetsInSave)
                throw new InvalidDataException("Invalid hidden planet count: " + planetCount);
            int total = 0;
            for (int i = 0; i < planetCount; i++)
            {
                int planetId = reader.ReadInt32();
                int count = reader.ReadInt32();
                if (count < 0 || count > 1000000) throw new InvalidDataException("Invalid hidden dispenser count: " + count);
                Dictionary<int, int> hints = null;
                if (planetId > 0)
                {
                    lock (HintsLock)
                    {
                        if (!RestoredHiddenHints.TryGetValue(planetId, out hints))
                        {
                            hints = new Dictionary<int, int>();
                            RestoredHiddenHints[planetId] = hints;
                        }
                    }
                }
                for (int j = 0; j < count; j++)
                {
                    int host = reader.ReadInt32();
                    int hidden = reader.ReadInt32();
                    if (hints != null && host > 0 && hidden > 0)
                    {
                        hints[host] = hidden;
                        total++;
                    }
                }
            }
            Log.Debug("[PlanetSystem] 读取隐藏映射提示 " + total + " 条（" + planetCount + " 个星球）");
        }

        private static Dictionary<int, int> TakeRestoredHiddenHints(int planetId)
        {
            if (planetId <= 0) return new Dictionary<int, int>();
            lock (HintsLock)
            {
                if (!RestoredHiddenHints.TryGetValue(planetId, out var hints)) return new Dictionary<int, int>();
                RestoredHiddenHints.Remove(planetId);
                return hints;
            }
        }

        // ------------------------------------------------------------------ 帧级驱动

        /// <summary>由 DSPCore.Lifecycle.OnUpdate 每帧驱动，统一排空各星球的隐藏产物队列。</summary>
        internal static void TickAll()
        {
            if (!ModConfig.Enabled.Value) return;
            DispenserPlanetSystem[] snapshot;
            lock (ActiveLock)
            {
                if (ActiveSystems.Count == 0) return;
                snapshot = ActiveSystems.ToArray();
            }
            for (int i = 0; i < snapshot.Length; i++)
            {
                try { snapshot[i].ProcessPendingQueues(); }
                catch (Exception ex) { Log.Error("[PlanetSystem] TickAll 异常：" + ex); }
            }
        }

        private void ProcessPendingQueues()
        {
            if (!ModConfig.Enabled.Value || _processingQueues) return;
            if (_pendingEnsure.Count == 0 && _pendingSync.Count == 0) return;
            _processingQueues = true;
            try
            {
                if (_pendingEnsure.Count > 0)
                {
                    var batch = TakePending(_pendingEnsure);
                    for (int i = 0; i < batch.Length; i++)
                    {
                        int host = batch[i];
                        try { EnsureFor(Factory, host); }
                        catch (Exception ex) { Log.Error("[HiddenDispenser] 创建隐藏配送器失败 host=" + host + "：" + ex); }
                    }
                }

                if (_pendingSync.Count > 0)
                {
                    var batch = TakePending(_pendingSync);
                    for (int i = 0; i < batch.Length; i++)
                    {
                        int host = batch[i];
                        try { SyncProducts(Factory, host); }
                        catch (Exception ex) { Log.Error("[HiddenDispenser] 同步产物筛选失败 host=" + host + "：" + ex); }
                    }
                }
            }
            finally { _processingQueues = false; }
        }

        private int[] TakePending(HashSet<int> set)
        {
            int n = Math.Min(set.Count, MaxEntitiesPerTick);
            var batch = new int[n];
            int cursor = 0;
            foreach (int key in set)
            {
                batch[cursor++] = key;
                if (cursor >= n) break;
            }
            for (int i = 0; i < n; i++) set.Remove(batch[i]);
            return batch;
        }

        private void ClearRuntimeState()
        {
            foreach (var kv in _bindingsByStorageId)
            {
                if (kv.Value != null && kv.Value.Storage != null) DispenserWeakIndex.RemoveBinding(kv.Value.Storage);
            }
            _bindingsByStorageId.Clear();

            foreach (var kv in _hiddenComponentsByEntity)
            {
                DispenserWeakIndex.RemoveHidden(kv.Value);
            }
            _hiddenComponentsByEntity.Clear();
            _hiddenByHost.Clear();
            _hostByHiddenEntity.Clear();
            _pendingEnsure.Clear();
            _pendingSync.Clear();
            _linker.Clear();
        }

        // ------------------------------------------------------------------ 原版工厂生命周期入口（补丁调用）

        internal void OnFactoryImportBegin()
        {
            // 丢弃旧工厂对象的缓存绑定与隐藏映射；读档提示保存在全局表里，由 Import 后置重建消费。
            ClearRuntimeState();
            _importing = true;
        }

        internal void OnFactoryImported()
        {
            _importing = false;
            RebuildFromFactory("Import");
        }

        internal void OnFactoryFree()
        {
            lock (ActiveLock)
            {
                Systems.Remove(Factory);
                ActiveSystems.Remove(this);
            }
            ClearRuntimeState();
            _importing = false;
            _creatingHidden = false;
            _connectingHidden = false;
            _removingHidden = false;
        }

        internal static void ClearRuntimeRegistry()
        {
            ResetAllRuntimeState();
        }

        private static void ResetAllRuntimeState()
        {
            DispenserPlanetSystem[] snapshot;
            lock (ActiveLock)
            {
                snapshot = ActiveSystems.ToArray();
                for (int i = 0; i < snapshot.Length; i++)
                {
                    if (snapshot[i].Factory != null) Systems.Remove(snapshot[i].Factory);
                }
                ActiveSystems.Clear();
            }
            for (int i = 0; i < snapshot.Length; i++) snapshot[i].ClearRuntimeState();
            lock (HintsLock) RestoredHiddenHints.Clear();
        }

        /// <summary>
        /// 从原版已导入的 dispenser 连接重建本星球系统状态。
        /// 规则：共享虚拟仓储；有 addon 连接的是实体配送器，同仓储的其余配送器是隐藏产物配送器。
        /// </summary>
        internal void RebuildFromFactory(string reason)
        {
            var factory = Factory;
            int planetId = factory != null && factory.planet != null ? factory.planet.id : 0;
            var hints = TakeRestoredHiddenHints(planetId);
            ClearRuntimeState();
            if (factory == null || factory.transport == null || factory.transport.dispenserPool == null
                || factory.entityPool == null || factory.factoryStorage == null)
            {
                return;
            }

            int bindings = 0;
            int hidden = 0;
            int physical = 0;
            int cursor = Math.Min(factory.transport.dispenserCursor, factory.transport.dispenserPool.Length);
            for (int i = 1; i < cursor; i++)
            {
                var d = factory.transport.dispenserPool[i];
                if (d == null || d.id != i || d.storage == null) continue;
                var baseStorage = d.storage.bottomStorage ?? d.storage;
                int host = HostKinds.HostEntityForStorage(factory, baseStorage);
                if (host <= 0) continue;
                var kind = HostKinds.Classify(factory, host);
                if (!HostKinds.IsVirtual(kind)) continue;
                int bindingsBefore = _bindingsByStorageId.Count;
                if (RegisterBinding(factory, host, kind, baseStorage) == null) continue;
                if (_bindingsByStorageId.Count > bindingsBefore) bindings++;

                if (kind != HostKind.Assembler) continue;
                if (IsPhysicalDispenser(factory, d))
                {
                    physical++;
                    _pendingEnsure.Add(host);
                    _pendingSync.Add(host);
                    continue;
                }

                if (_hiddenByHost.TryGetValue(host, out int existing) && existing != d.entityId)
                {
                    Log.Warn("[HiddenDispenser] 宿主 " + host + " 存在多台隐藏配送器（" + existing + "," + d.entityId + "），保留 " + existing);
                    continue;
                }
                RegisterHiddenMapping(host, d.entityId, d);
                _pendingSync.Add(host);
                hidden++;
            }

            int matchedHints = 0;
            if (hints.Count > 0)
            {
                foreach (var kv in hints)
                {
                    if (_hiddenByHost.TryGetValue(kv.Key, out int actual) && actual == kv.Value) matchedHints++;
                }
            }
            Log.Info("[PlanetSystem] " + reason + " 重建：绑定 " + bindings + "，实体配送器 " + physical
                     + "，隐藏配送器 " + hidden + "，侧车提示匹配 " + matchedHints + "/" + hints.Count
                     + "，待处理队列 " + _pendingEnsure.Count + "/" + _pendingSync.Count);
        }

        private static bool IsPhysicalDispenser(PlanetFactory factory, DispenserComponent dispenser)
        {
            int eid = dispenser.entityId;
            if (!IsEntityAlive(factory, eid)) return false;
            factory.ReadObjectConn(eid, 0, out _, out int other, out _);
            return other > 0 && IsEntityAlive(factory, other);
        }

        internal void OnDispenserConnected(PlanetFactory factory, int dispenserId, int storageId)
        {
            if (factory == null || storageId <= 0) return;
            var fs = factory.factoryStorage;
            if (fs == null || fs.storagePool == null || storageId >= fs.storagePool.Length) return;
            var storage = fs.storagePool[storageId];
            if (storage == null || storage.entityId <= 0) return;

            int host = HostKinds.HostEntityForStorage(factory, storage);
            if (host <= 0) return;
            var kind = HostKinds.Classify(factory, host);
            if (!HostKinds.IsVirtual(kind)) return;

            RegisterBinding(factory, host, kind, storage);
            try
            {
                var pool = factory.transport != null ? factory.transport.dispenserPool : null;
                var d = pool != null && dispenserId > 0 && dispenserId < pool.Length ? pool[dispenserId] : null;
                if (d != null && d.id == dispenserId && d.entityId > 0)
                {
                    HostKinds.RepositionDispenserEntity(factory, host, d.entityId);
                }
            }
            catch { }

            if (kind == HostKind.Assembler && !_importing && !IsBusy)
            {
                OnPhysicalDispenserConnected(factory, dispenserId);
            }
        }

        // ------------------------------------------------------------------ 绑定与虚拟仓储

        internal HostBinding RegisterBinding(PlanetFactory factory, int hostEntityId, HostKind kind, StorageComponent storage)
        {
            if (factory == null || storage == null || hostEntityId <= 0) return null;
            var baseStorage = storage.bottomStorage ?? storage;
            if (!_bindingsByStorageId.TryGetValue(baseStorage.id, out var binding))
            {
                binding = new HostBinding();
                _bindingsByStorageId[baseStorage.id] = binding;
            }
            binding.System = this;
            binding.HostEntityId = hostEntityId;
            binding.Kind = kind;
            binding.Storage = baseStorage;
            DispenserWeakIndex.SetBinding(baseStorage, binding);
            Log.Debug("[PlanetSystem] 登记绑定 " + binding);
            return binding;
        }

        internal bool UnregisterBinding(StorageComponent storage)
        {
            if (storage == null) return false;
            var baseStorage = storage.bottomStorage ?? storage;
            HostBinding binding;
            if (!_bindingsByStorageId.TryGetValue(baseStorage.id, out binding)) return false;
            _bindingsByStorageId.Remove(baseStorage.id);
            DispenserWeakIndex.RemoveBinding(baseStorage);
            if (baseStorage != storage) DispenserWeakIndex.RemoveBinding(storage);
            return true;
        }

        internal static bool TryGetBinding(DispenserComponent dispenser, out HostBinding binding)
        {
            binding = null;
            return dispenser != null && DispenserWeakIndex.TryGetBinding(dispenser.storage, out binding);
        }

        /// <summary>为没有真实仓储的宿主建立 1 格空虚拟仓储；已有则原样返回。</summary>
        internal StorageComponent EnsureVirtualStorage(PlanetFactory factory, int hostEntityId)
        {
            if (factory == null || factory.entityPool == null) return null;
            if (hostEntityId <= 0 || hostEntityId >= factory.entityPool.Length) return null;
            var fs = factory.factoryStorage;
            if (fs == null || fs.storagePool == null) return null;

            int current = factory.entityPool[hostEntityId].storageId;
            if (current > 0 && current < fs.storagePool.Length)
            {
                var existing = fs.storagePool[current];
                if (existing != null && existing.id == current && existing.entityId == hostEntityId)
                {
                    return existing;
                }
            }

            var sc = fs.NewStorageComponent(hostEntityId, 1);
            if (sc == null) return null;
            sc.InitConn();
            Log.Info("[VirtualStorage] 为宿主 " + hostEntityId + " 建立虚拟仓储 id=" + sc.id
                     + "（原 storageId=" + current + "）");
            return sc;
        }
    }
}
