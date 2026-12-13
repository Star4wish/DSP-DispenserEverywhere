using System.Collections.Generic;

namespace DispenserEverywhere.Core
{
    /// <summary>
    /// 「虚拟仓储」登记表。
    ///
    /// 装配器族没有 storageId，配送器的原版 tick 第一句就 return；我们给宿主补一个
    /// 真实注册的 StorageComponent（size=1、永远空），让 storage.bottomStorage.entityId
    /// 指向宿主本体、并让 entityPool[host].storageId &gt; 0，从而：
    ///   - 原版 DispenserComponent.InternalTick 的 storage 守卫通过；
    ///   - 原版 / MultipleDelivery 的 ConnectToDispenser / 存档 Import 全部原样可用；
    ///   - 真正的取放由 PatchIo 的 Prefix 转译到装配器的 produced[] / served[]。
    ///
    /// 虚拟仓储的 grids 永远保持为空：这样即使卸载 MOD，残留的 storageId 也只会读到一个空仓，
    /// 不会复制物品，也不会吞物品。
    /// </summary>
    internal static class VirtualStorages
    {
        internal sealed class Binding
        {
            public PlanetFactory Factory;
            public int HostEntityId;
            public HostKind Kind;
            public StorageComponent Storage;

            public override string ToString()
            {
                return "host=" + HostEntityId + " kind=" + Kind + " storage=" + (Storage != null ? Storage.id : 0);
            }
        }

        /// <summary>虚拟仓储的格子数。保持 1 格且为空；所有容量判断由 HostInventory 计算。</summary>
        internal const int StorageSize = 1;

        private static readonly Dictionary<StorageComponent, Binding> Bindings = new Dictionary<StorageComponent, Binding>();

        internal static StorageComponent EnsureFor(PlanetFactory factory, int hostEntityId)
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

            var sc = fs.NewStorageComponent(hostEntityId, StorageSize);
            if (sc == null) return null;
            sc.InitConn();
            Log.Info("[VirtualStorage] 为宿主 " + hostEntityId + " 建立虚拟仓储 id=" + sc.id
                     + "（原 storageId=" + current + "）");
            return sc;
        }

        internal static Binding Register(PlanetFactory factory, int hostEntityId, HostKind kind, StorageComponent storage)
        {
            if (factory == null || storage == null || hostEntityId <= 0) return null;
            var key = storage.bottomStorage != null ? storage.bottomStorage : storage;
            if (!Bindings.TryGetValue(key, out var binding))
            {
                binding = new Binding
                {
                    Factory = factory,
                    HostEntityId = hostEntityId,
                    Kind = kind,
                    Storage = key,
                };
                Bindings[key] = binding;
                Log.Debug("[VirtualStorage] 登记绑定 " + binding);
            }
            else
            {
                binding.Factory = factory;
                binding.HostEntityId = hostEntityId;
                binding.Kind = kind;
            }
            return binding;
        }

        internal static bool TryGet(DispenserComponent dispenser, out Binding binding)
        {
            binding = null;
            if (dispenser == null) return false;
            var storage = dispenser.storage;
            if (storage == null) return false;

            if (Bindings.TryGetValue(storage, out binding)) return true;
            if (storage.bottomStorage != null && Bindings.TryGetValue(storage.bottomStorage, out binding)) return true;
            if (storage.topStorage != null && Bindings.TryGetValue(storage.topStorage, out binding)) return true;
            return false;
        }

        internal static bool TryGetByStorage(StorageComponent storage, out Binding binding)
        {
            binding = null;
            if (storage == null) return false;
            return Bindings.TryGetValue(storage, out binding);
        }

        internal static bool TryGetByHost(PlanetFactory factory, int hostEntityId, out Binding binding)
        {
            binding = null;
            if (factory == null) return false;
            foreach (var kv in Bindings)
            {
                var b = kv.Value;
                if (b.Factory == factory && b.HostEntityId == hostEntityId)
                {
                    binding = b;
                    return true;
                }
            }
            return false;
        }

        internal static void Unbind(StorageComponent storage)
        {
            if (storage == null) return;
            Bindings.Remove(storage);
        }

        internal static void UnbindHost(PlanetFactory factory, int hostEntityId)
        {
            if (factory == null) return;
            List<StorageComponent> dead = null;
            foreach (var kv in Bindings)
            {
                if (kv.Value.Factory == factory && kv.Value.HostEntityId == hostEntityId)
                {
                    dead = dead ?? new List<StorageComponent>();
                    dead.Add(kv.Key);
                }
            }
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++) Bindings.Remove(dead[i]);
            }
        }

        internal static void ClearAll()
        {
            Bindings.Clear();
        }
    }
}
