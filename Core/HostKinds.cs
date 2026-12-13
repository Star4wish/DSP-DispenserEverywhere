using System.Collections.Generic;
using UnityEngine;

namespace DispenserEverywhere.Core
{
    internal enum HostKind
    {
        None = 0,
        RealStorage = 1,   // 原版储物仓：配送器原版路径，无需改造
        BattleBase = 2,    // 战场分析基站：自带真实 StorageComponent，只需放置放行
        Assembler = 3,     // 制造台 / 熔炉 / 化工厂（装配器族，固体 I/O）
        BigMiner = 4,      // 大型采矿机：供给来源
    }

    /// <summary>
    /// 宿主分类与几何。全部按组件/预制体在运行期动态判定，不硬编码物品 ID。
    /// </summary>
    internal static class HostKinds
    {
        internal static readonly HashSet<int> LoggedHosts = new HashSet<int>();

        internal static PrefabDesc Desc(PlanetFactory factory, int entityId)
        {
            if (factory == null || entityId <= 0) return null;
            var pool = factory.entityPool;
            if (pool == null || entityId >= pool.Length) return null;
            return PrefabDescByModelIndexSafe(pool[entityId].modelIndex);
        }

        internal static PrefabDesc PrefabDescByModelIndexSafe(int modelIndex)
        {
            var arr = PlanetFactory.PrefabDescByModelIndex;
            if (arr == null || modelIndex < 0 || modelIndex >= arr.Length) return null;
            return arr[modelIndex];
        }

        internal static HostKind Classify(PlanetFactory factory, int entityId)
        {
            if (factory == null || entityId <= 0) return HostKind.None;
            var pool = factory.entityPool;
            if (pool == null || entityId >= pool.Length) return HostKind.None;
            var e = pool[entityId];
            if (e.id != entityId) return HostKind.None;

            if (e.battleBaseId > 0) return HostKind.BattleBase;

            var desc = Desc(factory, entityId);
            if (desc == null) return HostKind.None;

            if (desc.isStorage && !desc.isDispenser) return HostKind.RealStorage;

            // v1.1.0：原版配送无人机可配送液体物品（StorageComponent 不排斥 fluid item），
            // 因此不再按配方类型排除精炼厂/对撞机等液体装配器建筑，任何装配器族建筑都可挂载。
            if (e.assemblerId > 0) return HostKind.Assembler;
            if (e.minerId > 0 && e.stationId > 0) return HostKind.BigMiner;
            return HostKind.None;
        }


        internal static bool IsVirtual(HostKind kind)
        {
            return kind == HostKind.Assembler || kind == HostKind.BigMiner;
        }

        internal static bool PlacementAllowed(HostKind kind)
        {
            switch (kind)
            {
                case HostKind.Assembler: return ModConfig.AllowAssembler.Value;
                case HostKind.BattleBase: return ModConfig.AllowBattleBase.Value;
                case HostKind.BigMiner: return ModConfig.AllowBigMiner.Value;
                default: return false;
            }
        }

        /// <summary>宿主顶面相对球心的高度增量（与 RefreshDispenserOnStoragePrebuildBuild 里对储物仓的算法一致）。</summary>
        internal static float TopOffset(PrefabDesc desc, float extra = 0f)
        {
            if (desc == null) return extra;
            float top = 0f;
            var colliders = desc.colliders;
            if (colliders != null)
            {
                for (int i = 0; i < colliders.Length; i++)
                {
                    float y = colliders[i].pos.y + colliders[i].ext.y;
                    if (y > top) top = y;
                }
            }
            var bc = desc.buildCollider;
            if (bc.ext != Vector3.zero)
            {
                float y2 = bc.pos.y + bc.ext.y;
                if (y2 > top) top = y2;
            }
            return top + extra;
        }

        internal static Vector3 TopPosition(PlanetFactory factory, int hostEntityId, float extra = 0f)
        {
            var pool = factory.entityPool;
            var e = pool[hostEntityId];
            float top = TopOffset(Desc(factory, hostEntityId), extra);
            return e.pos.normalized * (e.pos.magnitude + top);
        }

        // ------------------------------------------------------------------ 模型位置/朝向微调（v1.2.1）

        internal struct Placement
        {
            public Vector3 Position;
            public Quaternion Rotation;
        }

        private struct PlacementOverride
        {
            public float HeightDelta;
            public float YawDelta;
            public Vector3 LocalOffset;
        }

        private static readonly Dictionary<int, PlacementOverride> PlacementOverrides = new Dictionary<int, PlacementOverride>();

        static HostKinds()
        {
            ResetPlacementOverrides();
        }

        /// <summary>恢复内置的按建筑类型的配送器位置/朝向覆盖（v1.2.1 依据实机截图调整）。</summary>
        internal static void ResetPlacementOverrides()
        {
            PlacementOverrides.Clear();
            // 战场分析基站 / 无人机采矿基站：降到主平台顶面，并旋转 90°，让卡扣扣在顶面短边
            PlacementOverrides[3009] = new PlacementOverride { HeightDelta = -3.75f, YawDelta = 90f, LocalOffset = Vector3.zero };
            PlacementOverrides[2714] = new PlacementOverride { HeightDelta = -3.75f, YawDelta = 90f, LocalOffset = Vector3.zero };
            // 精炼厂：降低少许让卡扣扣住顶面短边，并旋转 90°
            PlacementOverrides[2308] = new PlacementOverride { HeightDelta = -0.60f, YawDelta = 90f, LocalOffset = Vector3.zero };
            // 微型粒子对撞机：放到左侧中部圆盘的中心（用户截图确认；local +X 约为模型左盘方向）
            PlacementOverrides[2310] = new PlacementOverride { HeightDelta = -6.00f, YawDelta = 0f, LocalOffset = new Vector3(3.60f, 0f, 0f) };
        }

        internal static void SetPlacementOverride(int protoId, float heightDelta, float yawDelta, Vector3 localOffset)
        {
            PlacementOverrides[protoId] = new PlacementOverride
            {
                HeightDelta = heightDelta,
                YawDelta = yawDelta,
                LocalOffset = localOffset
            };
        }

        internal static void ClearPlacementOverride(int protoId)
        {
            PlacementOverrides.Remove(protoId);
            ResetPlacementOverrides();
        }

        internal static bool HasPlacementOverride(int protoId)
        {
            return PlacementOverrides.ContainsKey(protoId);
        }

        /// <summary>把已存在的配送器实体挪到当前覆盖表对应的位置/朝向（读档/旧存档迁移用）。</summary>
        internal static bool RepositionDispenserEntity(PlanetFactory factory, int hostEntityId, int dispenserEntityId)
        {
            if (factory == null || factory.entityPool == null) return false;
            if (hostEntityId <= 0 || hostEntityId >= factory.entityPool.Length) return false;
            if (dispenserEntityId <= 0 || dispenserEntityId >= factory.entityPool.Length) return false;
            var host = factory.entityPool[hostEntityId];
            if (!HasPlacementOverride(host.protoId)) return false;

            var placement = GetPlacement(factory, hostEntityId, ModConfig.ExtraTopOffset.Value);
            var e = factory.entityPool[dispenserEntityId];
            if (e.id != dispenserEntityId) return false;
            if ((e.pos - placement.Position).sqrMagnitude < 0.0025f
                && Quaternion.Angle(e.rot, placement.Rotation) < 1.0f)
            {
                return false;
            }

            Vector3 oldPos = e.pos;
            e.pos = placement.Position;
            e.rot = placement.Rotation;
            e.alt = placement.Position.magnitude;
            factory.entityPool[dispenserEntityId] = e;

            if (e.modelId != 0)
            {
                try
                {
                    GameMain.gpuiManager.AlterModel(e.modelIndex, e.modelId, dispenserEntityId,
                                                    placement.Position, placement.Rotation, setBuffer: false);
                }
                catch { }
            }
            Log.Info("[Placement] 配送器 " + dispenserEntityId + " 迁移到宿主 " + hostEntityId
                     + "（proto=" + host.protoId + "）的新位置：" + oldPos.ToString("F2")
                     + " -> " + placement.Position.ToString("F2"));
            return true;
        }

        /// <summary>由仓储反查宿主实体（虚拟仓储/基站自带仓储都支持）。</summary>
        internal static int HostEntityForStorage(PlanetFactory factory, StorageComponent storage)
        {
            if (factory == null || storage == null) return 0;
            StorageComponent baseStorage = storage.bottomStorage != null ? storage.bottomStorage : storage;
            int host = baseStorage.entityId;
            if (host > 0 && host < factory.entityPool.Length && factory.entityPool[host].id == host) return host;
            // 可能传进来的是宿主自己的虚拟仓储（entityId 即宿主）
            if (storage.entityId > 0 && storage.entityId < factory.entityPool.Length
                && factory.entityPool[storage.entityId].id == storage.entityId)
            {
                return storage.entityId;
            }
            return 0;
        }

        internal static string DumpPlacementOverrides()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in PlacementOverrides)
            {
                sb.AppendLine("proto " + kv.Key + " heightDelta=" + kv.Value.HeightDelta.ToString("F2")
                              + " yawDelta=" + kv.Value.YawDelta.ToString("F1")
                              + " localOffset=" + kv.Value.LocalOffset.ToString("F2"));
            }
            if (sb.Length == 0) sb.Append("（无覆盖）");
            return sb.ToString();
        }

        /// <summary>宿主上配送器的最终位置/朝向（默认=顶面中心+宿主朝向；特殊建筑按覆盖表调整）。</summary>
        internal static Placement GetPlacement(PlanetFactory factory, int hostEntityId, float extra = 0f)
        {
            var e = factory.entityPool[hostEntityId];
            var desc = Desc(factory, hostEntityId);
            return BuildPlacement(e.protoId, e.pos, e.rot, desc, extra);
        }

        /// <summary>给「预览/预建造」使用的版本：只有 PrefabDesc + 位置/朝向。</summary>
        internal static Placement GetPlacementForPreview(int protoId, Vector3 pos, Quaternion rot, PrefabDesc desc, float extra = 0f)
        {
            return BuildPlacement(protoId, pos, rot, desc, extra);
        }

        private static Placement BuildPlacement(int protoId, Vector3 pos, Quaternion rot, PrefabDesc desc, float extra)
        {
            Vector3 up = pos.normalized;
            if (PlacementOverrides.TryGetValue(protoId, out var ov))
            {
                // 基础位置：顶面中心（径向）；局部偏移用于把配送器挪到模型上的特定点
                Vector3 basePos = pos.normalized * (pos.magnitude + TopOffset(desc, extra + ov.HeightDelta));
                if (ov.LocalOffset != Vector3.zero)
                {
                    basePos += rot * ov.LocalOffset;
                }
                var resultRot = ov.YawDelta != 0f ? rot * Quaternion.AngleAxis(ov.YawDelta, Vector3.up) : rot;
                return new Placement { Position = basePos, Rotation = resultRot };
            }
            return new Placement
            {
                Position = pos.normalized * (pos.magnitude + TopOffset(desc, extra)),
                Rotation = rot
            };
        }


        /// <summary>用与建造工具相同的物理层查询，找出鼠标射线指向的建筑实体。返回 entityId（预建造返回负数）。
        /// 注意：原版 UpdateRaycast 的地面射线 mask(8720) 只含 Terrain/Water/Platform，
        /// 建筑实体在 BuildingCollider(17) / Prebuild(15) 层，必须单独打。</summary>
        internal static int FindTargetEntity(BuildTool tool)
        {
            if (tool == null || tool.planet == null || tool.planet.physics == null) return 0;

            const int targetLayers = (1 << (int)Layer.BuildingCollider) | (1 << (int)Layer.Prebuild);
            int n = Physics.RaycastNonAlloc(tool.mouseRay, TempHits, 800f, targetLayers, QueryTriggerInteraction.Collide);
            int bestId = 0;
            float bestDist = float.MaxValue;
            var physics = tool.planet.physics;
            for (int i = 0; i < n; i++)
            {
                var hit = TempHits[i];
                if (hit.distance >= bestDist) continue;
                if (!physics.GetColliderData(hit.collider, out var cd) || !cd.isForBuild) continue;
                int id;
                switch (cd.objType)
                {
                    case EObjectType.None:
                        id = cd.objId;
                        break;
                    case EObjectType.Prebuild:
                        id = -cd.objId;
                        break;
                    default:
                        continue;
                }
                if (id == 0) continue;
                bestId = id;
                bestDist = hit.distance;
            }
            return bestId;
        }

        private static readonly RaycastHit[] TempHits = new RaycastHit[32];
    }
}
