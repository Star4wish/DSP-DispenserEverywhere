using DispenserEverywhere.Core;
using HarmonyLib;
using UnityEngine;

namespace DispenserEverywhere.Patches
{
    /// <summary>
    /// 放置放行：
    ///   UpdateRaycast  —— 把鼠标指向的白名单建筑认定为附加物宿主（原版只认 isStorage &amp;&amp; !isBattleBase）；
    ///   DeterminePreviews —— 把预览落点抬到宿主顶面、朝向对齐宿主、写入 slot13 → slot0 连接；
    ///   CheckBuildConditions —— 忽略落点碰撞/贴地误判（仅白名单宿主）。
    /// </summary>
    [HarmonyPatch(typeof(BuildTool_Addon))]
    internal static class PatchPlacement
    {
        [HarmonyPostfix]
        [HarmonyPatch(nameof(BuildTool_Addon.UpdateRaycast))]
        internal static void UpdateRaycast_Postfix(BuildTool_Addon __instance)
        {
            if (!ModConfig.Enabled.Value || !ModConfig.ModifyPlacement.Value) return;

            var tool = __instance;
            var hand = tool.handPrefabDesc;
            if (Log.DebugThrottledDue("placement.raycast"))
            {
                Log.Debug("[Placement] UpdateRaycast postfix hand=model" + (hand != null ? hand.modelIndex.ToString() : "null")
                          + " isDispenser=" + (hand != null && hand.isDispenser)
                          + " castObjectId=" + tool.castObjectId);
            }
            if (hand == null || !hand.isDispenser) return;

            // 原版已经选中了储物仓宿主（含大储物仓堆叠），完全走原版路径
            if (tool.castObjectId != 0) return;

            int host = HostKinds.FindTargetEntity(tool);
            if (Log.DebugThrottledDue("placement.probe"))
            {
                Log.Debug("[Placement] 目标探测 host=" + host
                          + " rayOrigin=" + tool.mouseRay.origin.ToString("F2")
                          + " rayDir=" + tool.mouseRay.direction.ToString("F2"));
            }
            if (host <= 0) return;

            var factory = tool.factory;
            if (factory == null) return;

            var kind = HostKinds.Classify(factory, host);
            if (!HostKinds.IsVirtual(kind) && kind != HostKind.BattleBase)
            {
                if (Log.DebugThrottledDue("placement.reject-kind"))
                    Log.Debug("[Placement] 射线命中实体 " + host + "，但不是可挂载宿主（kind=" + kind + "）");
                return;
            }
            if (!HostKinds.PlacementAllowed(kind))
            {
                if (Log.DebugThrottledDue("placement.reject-config"))
                    Log.Debug("[Placement] 宿主 " + host + " 类型 " + kind + " 未在配置中放行");
                return;
            }

            var top = HostKinds.GetPlacement(factory, host, ModConfig.ExtraTopOffset.Value).Position;
            tool.castObjectId = host;
            tool.castObjectPos = top;
            tool.cursorTarget = top;
            tool.cursorValid = true;
            tool.multiLevelCovering = true;
            try { tool.controller.cmd.test = top; } catch { /* 仅视觉/调试字段，失败不影响放置 */ }
            if (Log.DebugThrottledDue("placement.select-host"))
                Log.Debug("[Placement] 选中宿主 " + host + " kind=" + kind + " top=" + top.ToString("F2"));
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(BuildTool_Addon.DeterminePreviews))]
        internal static void DeterminePreviews_Postfix(BuildTool_Addon __instance)
        {
            if (!ModConfig.Enabled.Value || !ModConfig.ModifyPlacement.Value) return;

            var tool = __instance;
            var hand = tool.handPrefabDesc;
            if (hand == null || !hand.isDispenser) return;

            int host = tool.castObjectId;
            if (host <= 0) return;

            var factory = tool.factory;
            if (factory == null) return;

            var kind = HostKinds.Classify(factory, host);
            if (!HostKinds.IsVirtual(kind) && kind != HostKind.BattleBase) return;
            if (!HostKinds.PlacementAllowed(kind)) return;

            var e = factory.entityPool[host];
            var placement = HostKinds.GetPlacement(factory, host, ModConfig.ExtraTopOffset.Value);
            var top = placement.Position;
            var rot = placement.Rotation;
            var previews = tool.buildPreviews;
            if (previews == null) return;

            for (int i = 0; i < previews.Count; i++)
            {
                var bp = previews[i];
                if (bp == null) continue;
                bp.lpos = top;
                bp.lpos2 = top;
                bp.lrot = rot;
                bp.lrot2 = rot;
                bp.inputObjId = host;
                bp.inputFromSlot = PlanetFactory.kAddonSlot;
                bp.inputToSlot = 0;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(BuildTool_Addon.CheckBuildConditions))]
        internal static void CheckBuildConditions_Postfix(BuildTool_Addon __instance, ref bool __result)
        {
            if (!ModConfig.Enabled.Value || !ModConfig.ModifyPlacement.Value) return;

            var tool = __instance;
            var hand = tool.handPrefabDesc;
            if (hand == null || !hand.isDispenser) return;

            int host = tool.castObjectId;
            if (host <= 0) return;

            var factory = tool.factory;
            if (factory == null) return;

            var kind = HostKinds.Classify(factory, host);
            if (!HostKinds.IsVirtual(kind) && kind != HostKind.BattleBase) return;
            if (!HostKinds.PlacementAllowed(kind)) return;

            bool allOk = true;
            var previews = tool.buildPreviews;
            if (previews == null) return;
            for (int i = 0; i < previews.Count; i++)
            {
                var bp = previews[i];
                if (bp == null) continue;
                if (bp.condition != EBuildCondition.Ok)
                {
                    bool force = CanForce(bp.condition) && ModConfig.ForcePlacementOk.Value;
                    if (force)
                    {
                        if (Log.DebugThrottledDue("placement.force-ok"))
                            Log.Debug("[Placement] 宿主 " + host + "（" + kind + "）落点条件=" + bp.condition + " → 强制放行");
                        bp.condition = EBuildCondition.Ok;
                    }
                    else if (Log.DebugThrottledDue("placement.keep-condition"))
                    {
                        Log.Debug("[Placement] 宿主 " + host + "（" + kind + "）落点条件=" + bp.condition + "（保留）");
                    }
                }
                if (bp.condition != EBuildCondition.Ok) allOk = false;
            }

            if (allOk)
            {
                __result = true;
                try { __instance.actionBuild.model.cursorState = 0; } catch { }
            }
        }

        /// <summary>只强制忽略「吸附/碰撞」类误判；物品不足、超出范围等必须保留原版语义。</summary>
        private static bool CanForce(EBuildCondition condition)
        {
            switch (condition)
            {
                case EBuildCondition.Collide:
                case EBuildCondition.NeedAddonStorage:
                case EBuildCondition.NeedGround:
                case EBuildCondition.BlueprintNeedAddonTheCorrectPosition:
                    return true;
                default:
                    return false;
            }
        }
    }
}
