using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;

namespace DispenserEverywhere.Core
{
    /// <summary>
    /// 与 MultipleDelivery（六格配送器）的可选桥接。
    ///
    /// MD 的 6 个筛选格 = 原版 <c>DispenserComponent.filter</c>（第 1 格）+ 其侧表 <c>int[5]</c>（第 2~6 格）。
    /// 公开 API（内部类型，需反射）：
    ///   <c>MultipleDelivery_MOD.src.DispenserMutiFilterManager.Instance.SetDispenserFilter(planetId, dispenserId, filterIndex 0..4, itemId)</c>
    ///   <c>...GetMutiFilterdata(planetId) -&gt; Dictionary&lt;int,int[]&gt;</c>
    /// 设置后需调用 <c>PlanetTransport.RefreshDispenserTraffic(dispenserId)</c> 重建配对。
    ///
    /// 检测条件（“正确加载”）：BepInEx 已加载 GUID=<see cref="PluginGuid"/> 的插件，且能绑定到管理器类型/方法/实例。
    /// 任一步失败都安全回退为单格智能猜测。
    /// </summary>
    internal static class MultipleDeliveryBridge
    {
        internal const string PluginGuid = "org.ProfessorCat305.MultipleDelivery";
        private const string ManagerTypeName = "MultipleDelivery_MOD.src.DispenserMutiFilterManager";

        private static bool _initialized;
        private static bool _available;
        private static object _manager;
        private static MethodInfo _setFilter;
        private static MethodInfo _getFilterData;
        private static PropertyInfo _instanceProp;

        internal static bool PluginLoaded
        {
            get
            {
                try { return Chainloader.PluginInfos != null && Chainloader.PluginInfos.ContainsKey(PluginGuid); }
                catch { return false; }
            }
        }

        internal static bool IsAvailable
        {
            get
            {
                EnsureInitialized();
                return _available;
            }
        }

        internal static void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;
            if (!PluginLoaded)
            {
                Log.Info("[MD] 未检测到 MultipleDelivery（" + PluginGuid + "），智能猜测使用单格模式");
                return;
            }
            try
            {
                Type managerType = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try { managerType = asm.GetType(ManagerTypeName, false); }
                    catch { }
                    if (managerType != null) break;
                }
                if (managerType == null)
                {
                    Log.Warn("[MD] 已加载 MultipleDelivery 但未找到类型 " + ManagerTypeName + "，回退单格模式");
                    return;
                }
                _instanceProp = managerType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                _setFilter = managerType.GetMethod("SetDispenserFilter",
                    BindingFlags.Public | BindingFlags.Instance, null,
                    new[] { typeof(int), typeof(int), typeof(int), typeof(int) }, null);
                _getFilterData = managerType.GetMethod("GetMutiFilterdata",
                    BindingFlags.Public | BindingFlags.Instance, null,
                    new[] { typeof(int) }, null);
                _manager = _instanceProp != null ? _instanceProp.GetValue(null) : null;
                _available = _manager != null && _setFilter != null && _getFilterData != null;
                Log.Info("[MD] MultipleDelivery 已加载，6 格智能猜测=" + (_available ? "启用" : "不可用（回退单格）"));
            }
            catch (Exception ex)
            {
                _available = false;
                Log.Warn("[MD] 桥接初始化异常，回退单格模式：" + ex.Message);
            }
        }

        /// <summary>读取 MD 侧表 5 个格子；该配送器不在侧表里或未加载时返回 null。</summary>
        internal static int[] GetSideFilters(int planetId, int dispenserId)
        {
            if (!IsAvailable) return null;
            try
            {
                object dictObj = _getFilterData.Invoke(_manager, new object[] { planetId });
                if (dictObj is IDictionary dict && dict.Contains(dispenserId))
                {
                    if (dict[dispenserId] is int[] arr && arr.Length >= 5) return arr;
                }
            }
            catch (Exception ex)
            {
                Log.Debug("[MD] GetSideFilters 失败：" + ex.Message);
            }
            return null;
        }

        internal static bool TrySetSideFilter(int planetId, int dispenserId, int filterIndex, int itemId)
        {
            if (!IsAvailable || filterIndex < 0 || filterIndex > 4) return false;
            if (GetSideFilters(planetId, dispenserId) == null) return false;   // 该配送器不在 MD 侧表
            try
            {
                _setFilter.Invoke(_manager, new object[] { planetId, dispenserId, filterIndex, itemId });
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("[MD] SetDispenserFilter(dispenser=" + dispenserId + ", slot=" + filterIndex
                         + ", item=" + itemId + ") 失败：" + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 把 6 个格子整体改写为 items（第 1 格=原版 filter，第 2~6 格=MD 侧表），并刷新配对。
        /// 未加载 MD / 该配送器不在侧表时返回 false（调用方回退单格逻辑）。
        /// </summary>
        internal static bool TryApplySixSlotFilters(PlanetFactory factory, DispenserComponent dispenser, IList<int> items)
        {
            if (!IsAvailable || factory == null || dispenser == null) return false;
            int planetId = factory.planet.id;
            if (GetSideFilters(planetId, dispenser.id) == null) return false;

            // 先清空 5 个侧格，避免 MD 的“同物品不得重复”检查挡住原版格写入
            for (int i = 0; i < 5; i++) TrySetSideFilter(planetId, dispenser.id, i, 0);

            int first = items != null && items.Count > 0 ? items[0] : 0;
            if (first != 0 && dispenser.filter != first)
            {
                factory.transport.SetDispenserFilter(dispenser.id, first);
            }
            for (int i = 1; items != null && i < items.Count && i <= 5; i++)
            {
                TrySetSideFilter(planetId, dispenser.id, i - 1, items[i]);
            }
            factory.transport.RefreshDispenserTraffic(dispenser.id);
            return true;
        }
    }
}
