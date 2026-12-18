using System;
using System.Collections.Generic;
using System.Reflection;
using DispenserEverywhere.Core;
using HarmonyLib;

namespace DispenserEverywhere.Patches
{
    /// <summary>隐藏产物配送器：跳过显示组件（无模型/碰撞体/小地图/音频），但仍保留逻辑组件并正常 tick。</summary>
    [HarmonyPatch(typeof(PlanetFactory))]
    internal static class PatchHiddenDisplay
    {
        [HarmonyPrefix]
        [HarmonyPatch("CreateEntityDisplayComponents")]
        internal static bool CreateEntityDisplayComponents_Prefix(PlanetFactory __instance, int entityId)
        {
            if (!ModConfig.Enabled.Value) return true;
            if (!DispenserPlanetSystem.TryGet(__instance, out var system)) return true;
            if (system.IsCreatingHidden) return false;
            if (system.IsHiddenEntity(__instance, entityId)) return false;
            return true;
        }
    }

    /// <summary>隐藏配送器充电功率最大：SetPCState 每 tick 把 energyPerTick 重置为电网 requiredEnergy，这里覆写为 energyMax。</summary>
    [HarmonyPatch(typeof(DispenserComponent))]
    internal static class PatchHiddenEnergy
    {
        [HarmonyPostfix]
        [HarmonyPatch("SetPCState")]
        internal static void SetPCState_Postfix(DispenserComponent __instance)
        {
            if (__instance == null || __instance.id <= 0 || __instance.energyMax <= 0) return;
            if (!ModConfig.Enabled.Value) return;
            if (DispenserWeakIndex.IsHidden(__instance)) __instance.energyPerTick = __instance.energyMax;
        }
    }

    /// <summary>UI 选择配方（UIAssemblerWindow.OnRecipePickerReturn）后同步隐藏配送器产物筛选。</summary>
    [HarmonyPatch(typeof(UIAssemblerWindow))]
    internal static class PatchAssemblerRecipeUi
    {
        [HarmonyPostfix]
        [HarmonyPatch("OnRecipePickerReturn")]
        internal static void OnRecipePickerReturn_Postfix(UIAssemblerWindow __instance)
        {
            try
            {
                if (!ModConfig.Enabled.Value || __instance == null) return;
                int asmId = __instance.assemblerId;
                if (asmId <= 0) return;
                var factory = __instance.factory;
                if (factory == null && GameMain.data != null) factory = GameMain.data.localLoadedPlanetFactory;
                if (factory == null || factory.factorySystem == null) return;
                var pool = factory.factorySystem.assemblerPool;
                if (pool == null || asmId >= pool.Length || pool[asmId].id != asmId) return;
                if (DispenserPlanetSystem.TryGet(factory, out var system)) system.OnRecipeChanged(factory, pool[asmId].entityId);
            }
            catch (Exception ex)
            {
                Log.Debug("[HiddenDispenser] UI 配方同步失败：" + ex.Message);
            }
        }
    }

    /// <summary>复制/粘贴建筑设置（含配方）后同步隐藏配送器产物筛选。</summary>
    [HarmonyPatch(typeof(BuildingParameters))]
    internal static class PatchBuildingParametersRecipe
    {
        [HarmonyPostfix]
        [HarmonyPatch("PasteToFactoryObject")]
        internal static void PasteToFactoryObject_Postfix(int objectId, PlanetFactory factory)
        {
            try
            {
                if (!ModConfig.Enabled.Value || factory == null || objectId <= 0) return;
                if (objectId >= factory.entityPool.Length) return;
                if (factory.entityPool[objectId].assemblerId > 0 && DispenserPlanetSystem.TryGet(factory, out var system))
                    system.OnRecipeChanged(factory, objectId);
            }
            catch { }
        }

        [HarmonyPostfix]
        [HarmonyPatch("ApplyPrebuildParametersToEntity")]
        internal static void ApplyPrebuildParametersToEntity_Postfix(int entityId, PlanetFactory factory)
        {
            try
            {
                if (!ModConfig.Enabled.Value || factory == null || entityId <= 0) return;
                if (entityId >= factory.entityPool.Length) return;
                if (factory.entityPool[entityId].assemblerId > 0 && DispenserPlanetSystem.TryGet(factory, out var system))
                    system.OnRecipeChanged(factory, entityId);
            }
            catch { }
        }
    }

    /// <summary>蓝图复制时把隐藏配送器从选择集里排除（蓝图不含隐藏实体）。</summary>
    [HarmonyPatch(typeof(BuildTool_BlueprintCopy))]
    internal static class PatchBlueprintCopyHidden
    {
        private static readonly List<int> TempHidden = new List<int>();

        [HarmonyPrefix]
        [HarmonyPatch("GenerateBlueprintData")]
        internal static void GenerateBlueprintData_Prefix(BuildTool_BlueprintCopy __instance)
        {
            if (!ModConfig.Enabled.Value) return;
            try
            {
                var sel = __instance.selectedObjIds;
                if (sel == null || sel.Count == 0) return;
                var factory = __instance.factory;
                if (factory == null && GameMain.data != null) factory = GameMain.data.localLoadedPlanetFactory;
                if (factory == null || factory.planet == null) return;
                if (!DispenserPlanetSystem.TryGet(factory, out var system)) return;
                TempHidden.Clear();
                system.CollectHiddenEntityIds(TempHidden);
                if (TempHidden.Count == 0) return;
                int removed = 0;
                for (int i = 0; i < TempHidden.Count; i++)
                {
                    if (sel.Remove(TempHidden[i])) removed++;
                }
                if (removed > 0) Log.Info("[HiddenDispenser] 蓝图复制排除隐藏配送器 " + removed + " 台");
            }
            catch (Exception ex)
            {
                Log.Debug("[HiddenDispenser] 蓝图复制排除失败：" + ex.Message);
            }
        }
    }
}
