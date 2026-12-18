using System.Runtime.CompilerServices;

namespace DispenserEverywhere.Core
{
    /// <summary>
    /// 虚拟仓储宿主绑定。实例由所属星球的 <see cref="DispenserPlanetSystem"/> 持有；
    /// 这里只保存一次解析结果，真正的生命周期与状态归星球系统所有。
    /// </summary>
    internal sealed class HostBinding
    {
        internal DispenserPlanetSystem System;
        internal PlanetFactory Factory { get { return System != null ? System.Factory : null; } }
        internal int HostEntityId;
        internal HostKind Kind;
        internal StorageComponent Storage;

        public override string ToString()
        {
            return "host=" + HostEntityId + " kind=" + Kind + " storage=" + (Storage != null ? Storage.id : 0);
        }
    }

    /// <summary>
    /// 只为「没有工厂参数的 DispenserComponent 钩子」服务的弱引用索引：
    /// DispenserComponent 不记录所属 PlanetFactory，因此 Precalc / 充能补丁用仓储对象反查星球系统里的绑定。
    /// 键是弱引用，值不阻止仓储被回收；星球系统释放时会主动移除条目。
    /// </summary>
    internal static class DispenserWeakIndex
    {
        private static readonly ConditionalWeakTable<StorageComponent, HostBinding> Bindings =
            new ConditionalWeakTable<StorageComponent, HostBinding>();

        private static readonly ConditionalWeakTable<DispenserComponent, DispenserPlanetSystem> Hidden =
            new ConditionalWeakTable<DispenserComponent, DispenserPlanetSystem>();

        internal static void SetBinding(StorageComponent storage, HostBinding binding)
        {
            if (storage == null || binding == null) return;
            Bindings.Remove(storage);
            Bindings.Add(storage, binding);
        }

        internal static void RemoveBinding(StorageComponent storage)
        {
            if (storage != null) Bindings.Remove(storage);
        }

        internal static bool TryGetBinding(StorageComponent storage, out HostBinding binding)
        {
            binding = null;
            if (storage == null) return false;
            if (Bindings.TryGetValue(storage, out binding)) return true;
            if (storage.bottomStorage != null && Bindings.TryGetValue(storage.bottomStorage, out binding)) return true;
            if (storage.topStorage != null && Bindings.TryGetValue(storage.topStorage, out binding)) return true;
            binding = null;
            return false;
        }

        internal static void SetHidden(DispenserComponent dispenser, DispenserPlanetSystem system)
        {
            if (dispenser == null || system == null) return;
            Hidden.Remove(dispenser);
            Hidden.Add(dispenser, system);
        }

        internal static void RemoveHidden(DispenserComponent dispenser)
        {
            if (dispenser != null) Hidden.Remove(dispenser);
        }

        internal static bool IsHidden(DispenserComponent dispenser)
        {
            return dispenser != null && Hidden.TryGetValue(dispenser, out _);
        }
    }
}
