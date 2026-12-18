using System.Collections.Generic;
using DispenserEverywhere.Core;
using HarmonyLib;

namespace DispenserEverywhere.Patches
{
    /// <summary>
    /// 「智能猜测」扩展：对挂在装配器族宿主上的配送器，点击智能猜测按**宿主配方**猜物品：
    ///   - 需求模式（Demand / 未设置）→ 取配方所需原料；供给模式（Supply）→ 取配方产物；
    ///   - v1.1.0 起液体物品同样参与（原版配送无人机可配送液体）；
    ///   - 检测到 MultipleDelivery 且其侧表可用时：把配方所需的**全部**物品一次性写入 6 个筛选格（原版格 + 5 侧格）；
    ///   - 未加载 MultipleDelivery 时退化为单格循环：若当前筛选已在候选里，点击循环到下一个候选。
    ///
    /// 原版 GuessFilter 依赖宿主仓储 contents，而虚拟仓储永远是空的，所以对这类宿主原版猜不出东西。
    /// </summary>
    [HarmonyPatch(typeof(DispenserComponent))]
    internal static class PatchGuessFilter
    {
        [System.ThreadStatic]
        private static bool _explicitClick;

        /// <summary>标记本次 GuessFilter 调用来自「用户显式点击智能猜测」（而不是建造时原版自动猜测）。</summary>
        internal static void BeginExplicit() { _explicitClick = true; }
        internal static void EndExplicit() { _explicitClick = false; }

        [HarmonyPrefix]
        [HarmonyPatch("GuessFilter")]
        internal static bool GuessFilter_Prefix(DispenserComponent __instance, PlanetFactory factory)
        {
            if (!ModConfig.Enabled.Value || !ModConfig.EnableRecipeGuess.Value) return true;
            if (__instance == null || factory == null) return true;
            if (!DispenserPlanetSystem.TryGetBinding(__instance, out var binding)) return true;
            if (binding.Kind != HostKind.Assembler) return true;
            // 建造时的原版自动猜测（非用户点击）：跳过，保持筛选为空，避免虚拟仓储被误猜成奇怪物品
            if (!_explicitClick)
            {
                Log.Debug("[Guess] 跳过建造时自动猜测（虚拟仓储宿主），filter 保持 " + __instance.filter);
                return false;
            }

            int host = binding.HostEntityId;
            if (host <= 0 || host >= factory.entityPool.Length || factory.entityPool[host].id != host) return true;
            int asmId = factory.entityPool[host].assemblerId;
            if (asmId <= 0 || factory.factorySystem?.assemblerPool == null) return true;

            var asm = factory.factorySystem.assemblerPool[asmId];
            var data = asm.recipeExecuteData;
            if (data == null) return true;

            int[] source = __instance.storageMode == EStorageDeliveryMode.Supply ? data.products : data.requires;
            if (source == null || source.Length == 0) return true;

            var candidates = new List<int>();
            for (int i = 0; i < source.Length; i++)
            {
                int itemId = source[i];
                if (itemId <= 0) continue;
                // v1.1.0：原版配送无人机可配送液体，不再跳过 ItemProto.isFluid(itemId)
                if (!candidates.Contains(itemId)) candidates.Add(itemId);
            }
            if (candidates.Count == 0) return true;

            // MultipleDelivery（六格配送器）已正确加载时：把“该配方所需的全部原料/产物”一次性放进 6 个筛选格
            if (MultipleDeliveryBridge.IsAvailable && MultipleDeliveryBridge.TryApplySixSlotFilters(factory, __instance, candidates))
            {
                int applied = candidates.Count < 6 ? candidates.Count : 6;
                Log.Info("[Guess] 配送器 " + __instance.id + " 按宿主 " + host + " 配方写入 " + applied
                         + " 个筛选格（MultipleDelivery 六格模式），模式=" + __instance.storageMode
                         + "：" + JoinItemNames(candidates, applied));
                return false;
            }

            int chosen;
            int current = __instance.filter;
            int idx = candidates.IndexOf(current);
            chosen = idx >= 0 ? candidates[(idx + 1) % candidates.Count] : candidates[0];

            factory.transport.SetDispenserFilter(__instance.id, chosen);
            var proto = LDB.items.Select(chosen);
            Log.Info("[Guess] 配送器 " + __instance.id + " 按宿主 " + host + " 配方猜为 " + chosen
                     + "（" + (proto != null ? proto.name : "?") + "），模式=" + __instance.storageMode);
            return false;
        }

        private static string JoinItemNames(List<int> items, int count)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < count && i < items.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                var proto = LDB.items.Select(items[i]);
                sb.Append(items[i]).Append('(').Append(proto != null ? proto.name : "?").Append(')');
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 智能猜测按钮：原版只在 filter==0 时调用 GuessFilter（已设置筛选后点击无反应）。
    /// 对装配器族宿主放开该限制，使「点击后自动把需求物品改为当前配方原料」可用；
    /// 多次点击在候选原料间循环。
    /// </summary>
    [HarmonyPatch(typeof(UIDispenserWindow))]
    internal static class PatchGuessButtonDirect
    {
        [HarmonyPrefix]
        [HarmonyPatch("OnGuessFilterButtonClick")]
        internal static bool Prefix(UIDispenserWindow __instance, int obj)
        {
            return GuessButtonHelper.TryHandle(__instance.dispenserId, __instance.factory, __instance.transport);
        }
    }

    [HarmonyPatch(typeof(UIControlPanelDispenserInspector))]
    internal static class PatchGuessButtonPanel
    {
        [HarmonyPrefix]
        [HarmonyPatch("OnGuessFilterButtonClick")]
        internal static bool Prefix(UIControlPanelDispenserInspector __instance, int obj)
        {
            return GuessButtonHelper.TryHandle(__instance.dispenserId, __instance.factory, __instance.transport);
        }
    }

    internal static class GuessButtonHelper
    {
        /// <summary>返回 false 表示已处理（不再走原版 filter==0 守卫）。</summary>
        internal static bool TryHandle(int dispenserId, PlanetFactory factory, PlanetTransport transport)
        {
            if (!ModConfig.Enabled.Value || !ModConfig.EnableRecipeGuess.Value) return true;
            if (dispenserId <= 0 || factory == null || transport == null) return true;
            var pool = transport.dispenserPool;
            if (pool == null || dispenserId >= pool.Length) return true;
            var d = pool[dispenserId];
            if (d == null || d.id != dispenserId) return true;
            if (!DispenserPlanetSystem.TryGetBinding(d, out var binding) || binding.Kind != HostKind.Assembler) return true;

            PatchGuessFilter.BeginExplicit();
            try { d.GuessFilter(factory); }
            finally { PatchGuessFilter.EndExplicit(); }
            return false;
        }
    }
}
