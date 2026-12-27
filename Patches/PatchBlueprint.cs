using DispenserEverywhere.Core;
using HarmonyLib;
using UnityEngine;

namespace DispenserEverywhere.Patches
{
    /// <summary>
    /// 蓝图粘贴支持（复制侧原版已可用：BlueprintBuilding 会记录 addonType==Storage 建筑的 slot0→宿主）。
    ///
    /// 需要放行的两处原版限制：
    ///   1) BuildTool_BlueprintPaste.CheckBuildConditions 只认可 storageId>0 的宿主，且显式拒绝基站宿主；
    ///   2) BuildTool_BlueprintPaste.CreatePrebuilds 对「配送器→基站」再次拒绝，直接不生成预建造。
    ///
    /// 处理方式：
    ///   * CheckBuildConditions 后置：若蓝图内已带宿主引用且宿主是白名单建筑 → 强制 Ok 并补 inputObjId；
    ///     若蓝图只含配送器（无宿主引用）→ 按图纸坐标在现有实体/预建造里找宿主并补 inputObjId；
    ///   * CreatePrebuilds 前缀：对「基站宿主」的配送器预览临时把 input 引用转成 inputObjId 并置空 input，
    ///     让原版跳过 isBattleBase 拒绝；后置恢复 input，避免影响后续 UI 逻辑。
    ///
    /// 真正的连接由 DispenserLinker 在实体化后补齐（兼容任意建造顺序）。
    /// </summary>
    [HarmonyPatch(typeof(BuildTool_BlueprintPaste))]
    internal static class PatchBlueprint
    {
        private sealed class SwappedInput
        {
            public BuildPreview Preview;
            public BuildPreview OriginalInput;
        }

        [System.ThreadStatic]
        private static System.Collections.Generic.List<SwappedInput> _swapped;

        [HarmonyPostfix]
        [HarmonyPatch("CheckBuildConditions")]
        internal static void CheckBuildConditions_Postfix(BuildTool_BlueprintPaste __instance, ref bool __result)
        {
            if (!ModConfig.Enabled.Value || !ModConfig.AllowBlueprint.Value) return;
            var pool = __instance.bpPool;
            int cursor = __instance.bpCursor;
            if (pool == null || cursor <= 0) return;

            bool changed = false;
            for (int i = 0; i < cursor && i < pool.Length; i++)
            {
                var bp = pool[i];
                if (bp?.desc == null) continue;
                if (!bp.desc.isDispenser || bp.desc.addonType != EAddonType.Storage) continue;
                if (bp.condition == EBuildCondition.Ok) continue;
                if (!CanForce(bp.condition)) continue;

                // 1) 蓝图内已带宿主引用（复制时记录）
                if (bp.input != null && bp.input.desc != null)
                {
                    if (IsLinkableHostDesc(bp.input.desc))
                    {
                        var originalCondition = bp.condition;
                        int objId = bp.input.objId;
                        if (objId != 0 && bp.inputObjId == 0)
                        {
                            bp.inputObjId = objId;
                            bp.inputFromSlot = PlanetFactory.kAddonSlot;
                            bp.inputToSlot = 0;
                        }
                        bp.condition = EBuildCondition.Ok;
                        changed = true;
                        if (Log.DebugThrottledDue("blueprint.force-host"))
                        {
                            Log.Debug("[Blueprint] 放行配送器预览（蓝图宿主 "
                                      + (bp.input.desc.isBattleBase ? "基站" : "装配器族/采矿机")
                                      + "，原条件=" + originalCondition + "）");
                        }
                        continue;
                    }
                }

                // 2) 蓝图缺少宿主引用：先在同一粘贴预览池里按几何找宿主预览（蓝图自身带建筑但引用丢失的场景）
                if (bp.input == null && bp.inputObjId == 0)
                {
                    var hostPreview = FindHostPreviewByGeometry(pool, cursor, i, bp);
                    if (hostPreview != null)
                    {
                        bp.input = hostPreview;
                        bp.inputFromSlot = PlanetFactory.kAddonSlot;
                        bp.inputToSlot = 0;
                        bp.condition = EBuildCondition.Ok;
                        changed = true;
                        if (Log.DebugThrottledDue("blueprint.force-geometry"))
                            Log.Debug("[Blueprint] 配送器预览按几何补蓝图内宿主预览（item=" + hostPreview.item.ID + "）");
                        continue;
                    }
                }

                // 3) 蓝图只含配送器：按坐标找现有宿主（实体或预建造）
                if (bp.input == null && bp.inputObjId == 0)
                {
                    int host = DispenserLinker.FindLinkableHostAt(__instance.factory, bp.lpos);
                    if (host <= 0)
                    {
                        int pb = DispenserLinker.FindLinkableHostPrebuildAt(__instance.factory, bp.lpos);
                        if (pb > 0) host = -pb;
                    }
                    if (host != 0)
                    {
                        bp.inputObjId = host;
                        bp.inputFromSlot = PlanetFactory.kAddonSlot;
                        bp.inputToSlot = 0;
                        bp.condition = EBuildCondition.Ok;
                        changed = true;
                        if (Log.DebugThrottledDue("blueprint.force-coordinate"))
                            Log.Debug("[Blueprint] 配送器预览按坐标补宿主 " + host);
                    }
                }
            }

            if (!changed) return;

            bool allOk = true;
            for (int i = 0; i < cursor && i < pool.Length; i++)
            {
                var bp = pool[i];
                if (bp == null || bp.bpgpuiModelId <= 0) continue;
                var c = bp.condition;
                if (c != EBuildCondition.Ok && c != EBuildCondition.NeedConn && c != EBuildCondition.NotEnoughItem)
                {
                    allOk = false;
                    break;
                }
            }
            if (allOk)
            {
                __result = true;
                try { __instance.actionBuild.model.cursorState = 0; } catch { }
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch("CreatePrebuilds")]
        internal static void CreatePrebuilds_Prefix(BuildTool_BlueprintPaste __instance)
        {
            if (!ModConfig.Enabled.Value || !ModConfig.AllowBlueprint.Value) return;
            var pool = __instance.bpPool;
            int cursor = __instance.bpCursor;
            if (pool == null) return;

            var swapped = _swapped;
            if (swapped == null)
            {
                swapped = new System.Collections.Generic.List<SwappedInput>();
                _swapped = swapped;
            }
            swapped.Clear();

            for (int i = 0; i < cursor && i < pool.Length; i++)
            {
                var bp = pool[i];
                if (bp?.desc == null) continue;
                if (!bp.desc.isDispenser || bp.desc.addonType != EAddonType.Storage) continue;
                if (bp.input == null || bp.input.desc == null || !bp.input.desc.isBattleBase) continue;

                int objId = bp.input.objId;
                if (objId == 0) continue;
                if (bp.inputObjId == 0)
                {
                    bp.inputObjId = objId;
                    bp.inputFromSlot = PlanetFactory.kAddonSlot;
                    bp.inputToSlot = 0;
                }
                swapped.Add(new SwappedInput { Preview = bp, OriginalInput = bp.input });
                bp.input = null;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("CreatePrebuilds")]
        internal static void CreatePrebuilds_Postfix()
        {
            var swapped = _swapped;
            if (swapped == null) return;
            for (int i = 0; i < swapped.Count; i++)
            {
                if (swapped[i].Preview != null) swapped[i].Preview.input = swapped[i].OriginalInput;
            }
            swapped.Clear();
        }

        /// <summary>在同一粘贴预览池里按「配送器位置 = 宿主顶面位置」找宿主预览（蓝图缺少宿主引用时的兜底）。</summary>
        private static BuildPreview FindHostPreviewByGeometry(BuildPreview[] pool, int cursor, int selfIndex, BuildPreview dispenser)
        {
            if (pool == null || dispenser == null) return null;
            Vector3 target = dispenser.lpos;
            float bestSqr = 0.04f;   // ~20cm
            BuildPreview best = null;
            for (int j = 0; j < cursor && j < pool.Length; j++)
            {
                if (j == selfIndex) continue;
                var host = pool[j];
                if (host == null || host.desc == null || host.item == null) continue;
                if (host.desc.isDispenser || !IsLinkableHostDesc(host.desc)) continue;
                var placement = HostKinds.GetPlacementForPreview(host.item.ID, host.lpos, host.lrot, host.desc,
                                                                 ModConfig.ExtraTopOffset.Value);
                Vector3 expected = placement.Position;
                float sqr = (expected - target).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = host;
                }
            }
            return best;
        }

        internal static bool IsLinkableHostDesc(PrefabDesc desc)
        {
            if (desc == null) return false;
            if (desc.isBattleBase) return ModConfig.AllowBattleBase.Value;
            if (desc.isVeinCollector) return ModConfig.AllowBigMiner.Value;
            if (desc.isAssemblyLike()) return ModConfig.AllowAssembler.Value;
            if (desc.isStorage) return true;
            return false;
        }

        private static bool CanForce(EBuildCondition condition)
        {
            switch (condition)
            {
                case EBuildCondition.Collide:
                case EBuildCondition.NeedAddonStorage:
                case EBuildCondition.NeedGround:
                case EBuildCondition.BlueprintNeedAddonTheCorrectPosition:
                case EBuildCondition.BlueprintBPOverlap:
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>PrefabDesc 便捷判定（装配器族：只含固体 I/O 的 Smelt/Chemical/Assemble）。</summary>
    internal static class PrefabDescExtensions
    {
        internal static bool isAssemblyLike(this PrefabDesc desc)
        {
            return desc != null && desc.isAssembler;   // v1.1.0：液体建筑（精炼厂/对撞机）同样支持
        }
    }
}
