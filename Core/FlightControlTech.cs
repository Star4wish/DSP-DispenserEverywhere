using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace DispenserEverywhere.Core
{
    /// <summary>
    /// 「综合飞控系统」——升级页（page 1）的紫色四糖科技。
    ///
    /// 设计：
    ///   - 科技 ID 取较小的空闲值 2099（升级页要求 >= 2000；现有原版/模组科技为 2101–6106，2000–2100 段空闲）。
    ///     刻意避开 2000–2099 中末位为 1 的编号（例如 2001）：原版目标提示 CheckUpgradeTech 会把 ID>2000 且 ID%10==1
    ///     的已解锁科技当成“已升级过的分支科技”；2099 不触发该规则，也远离 12000 的科技 ID 上限。
    ///   - 放在升级页「配送范围」一行的右侧空位 (29, -35)，无前置科技，解锁矩阵后即可研究；
    ///   - 图标复用紫色矩阵（物品 6004）的图标；
    ///   - 消耗：蓝/红/黄/紫矩阵各 1000 个。原版公式：消耗数量 = HashNeeded × ItemPoints / 3600，
    ///     取 300000 × 12 / 3600 = 1000（与现有 3404 级紫色升级同一耗材公式）；
    ///   - 效果：原版科技功能 34（配送运输机/配送无人机速度），UnlockValues=+10.0 → 速度倍率 +1000%。
    ///     原版 UnlockTechFunction(34) 执行 `logisticCourierSpeedScale += value`，
    ///     实际配送速度 = logisticCourierSpeed × logisticCourierSpeedScale，对所有配送器（含隐藏配送器）生效。
    ///
    /// 注入时机：等 LDBTool 完成数据合并（若已安装）且 LDB.techs 可用后，把 TechProto 追加进 dataArray，
    /// 同步 ProtoSet 的 dataIndices，再调用 Preload/Preload2；这样科技树 UI 建节点、实验室研究、
    /// 新档初始化与旧档 Import（原版会给缺失的科技补 TechState）都能走原版链路。
    /// </summary>
    internal static class FlightControlTech
    {
        internal const int PreferredId = 2099;
        private const int MinId = 2002;
        private const int MaxId = 2099; // 仅在 2002–2099 低段内选空闲值，绝不使用高段/接近上限的 ID

        internal const string TechName = "综合飞控系统";
        internal const string TechDescription =
            "综合飞控系统迎来全面突破：新一代飞控核心打破传统算力与响应瓶颈，融合实时风场补偿、高精度导航与自适应姿态控制，重构高速巡航下的轨迹预测与集群避障算法。\n配送无人机飞行速度提升1000%，取货与投送更加迅捷高效。";
        internal const string TechConclusion = "飞控系统升级完成：配送无人机进入高速巡航时代。";

        internal const int MatrixBlue = 6001;
        internal const int MatrixRed = 6002;
        internal const int MatrixYellow = 6003;
        internal const int MatrixPurple = 6004;
        internal const int MatrixPointsEach = 12;
        internal const long HashNeeded = 300000;
        internal const int DroneSpeedFunction = 34;
        internal const double DroneSpeedBonus = 10.0; // +1000%：logisticCourierSpeedScale += 10.0
        internal const float TechPositionX = 29f;
        internal const float TechPositionY = -35f;

        internal static int RegisteredId { get; private set; }
        internal static bool Registered => RegisteredId != 0;
        internal static string LastStatus { get; private set; } = "尚未尝试";

        private static bool _waitingLogged;
        private static float _nextAttemptTime;

        /// <summary>由 Plugin.Update 每帧调用；未就绪时低频重试，成功后立即返回。</summary>
        internal static void EnsureRegistered()
        {
            if (Registered) return;
            if (Time.unscaledTime < _nextAttemptTime) return;
            _nextAttemptTime = Time.unscaledTime + 0.25f;
            try
            {
                TryRegister();
            }
            catch (Exception ex)
            {
                LastStatus = "注册异常：" + ex.GetType().Name + ": " + ex.Message;
                Log.Error("[Tech] 综合飞控系统注册异常：" + ex);
            }
        }

        private static bool IsLdbToolFinished()
        {
            // LDBTool 的 PostAdd 阶段会重排/合并 LDB 数据；若它已安装，必须等它完成后再追加。
            Type ldbTool = null;
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                ldbTool = assemblies[i].GetType("xiaoye97.LDBTool", false);
                if (ldbTool != null) break;
            }
            if (ldbTool == null) return true;
            var finishedField = ldbTool.GetField("Finshed", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (finishedField == null || finishedField.FieldType != typeof(bool)) return true;
            return (bool)finishedField.GetValue(null);
        }

        private static bool TryRegister()
        {
            if (!IsLdbToolFinished())
            {
                if (!_waitingLogged)
                {
                    _waitingLogged = true;
                    LastStatus = "等待 LDBTool 完成数据合并";
                }
                return false;
            }

            var set = LDB.techs;
            if (set == null || set.dataArray == null || set.dataArray.Length == 0)
            {
                LastStatus = "等待 LDB.techs 加载";
                return false;
            }

            int id = PickId(set);
            if (id == 0)
            {
                LastStatus = "没有可用的升级页科技 ID";
                Log.Error("[Tech] 综合飞控系统注册失败：2002–2099 没有空闲科技 ID");
                return false;
            }

            var purple = LDB.items.Select(MatrixPurple);
            var proto = new TechProto
            {
                ID = id,
                Name = TechName,
                SID = "flightControlSystem",
                Desc = TechDescription,
                Conclusion = TechConclusion,
                Published = true,
                IsHiddenTech = false,
                IsObsolete = false,
                IsLabTech = true,
                Level = 1,
                MaxLevel = 1,
                LevelCoef1 = 0,
                LevelCoef2 = 0,
                HashNeeded = HashNeeded,
                PreItem = new int[0],
                PreTechs = new int[0],
                PreTechsImplicit = new int[0],
                PreTechsMax = false,
                Items = new[] { MatrixBlue, MatrixRed, MatrixYellow, MatrixPurple },
                ItemPoints = new[] { 12, 12, 12, 12 },
                PropertyOverrideItems = new int[0],
                PropertyItemCounts = new int[0],
                UnlockRecipes = new int[0],
                UnlockFunctions = new[] { DroneSpeedFunction },
                UnlockValues = new[] { DroneSpeedBonus },
                AddItems = new int[0],
                AddItemCounts = new int[0],
                Position = new Vector2(TechPositionX, TechPositionY),
                IconPath = purple != null ? purple.IconPath : string.Empty,
                IconTag = purple != null ? purple.IconTag : string.Empty,
            };

            var old = set.dataArray;
            int newIndex = old.Length;
            var next = new TechProto[old.Length + 1];
            Array.Copy(old, next, old.Length);
            next[newIndex] = proto;
            set.dataArray = next;

            var indicesField = typeof(ProtoSet<TechProto>).GetField("dataIndices", BindingFlags.Instance | BindingFlags.NonPublic);
            var indices = indicesField != null ? indicesField.GetValue(set) as Dictionary<int, int> : null;
            if (indices == null)
            {
                // 极端兜底：重建索引；随后重新 Preload 现有科技，避免 OnAfterDeserialize 把已翻译的 name 覆盖成原始键。
                set.OnAfterDeserialize();
                for (int i = 0; i < next.Length; i++)
                {
                    try { next[i].Preload(); } catch { }
                }
            }
            else
            {
                indices[proto.ID] = newIndex;
            }
            proto.sid = proto.SID;

            proto.Preload();
            proto.Preload2();

            // 图标：直接复用紫色矩阵的 Sprite（48/80px 均可被科技节点正常显示）；防止资源路径差异导致为空。
            if (purple != null && purple.iconSprite != null)
            {
                var iconField = typeof(TechProto).GetField("_iconSprite", BindingFlags.Instance | BindingFlags.NonPublic);
                if (iconField != null) iconField.SetValue(proto, purple.iconSprite);
            }

            RegisteredId = id;
            LastStatus = "已注册";
            Log.Info("[Tech] 已注册科技 #" + id + "「" + proto.name + "」page=" + proto.page
                + " level=" + proto.Level + "/" + proto.MaxLevel + " items=" + string.Join(",", proto.Items)
                + " points=" + string.Join(",", proto.ItemPoints) + " hash=" + proto.HashNeeded
                + " costEach=" + CostPerMatrix + " func=" + proto.UnlockFunctions[0] + " value=" + proto.UnlockValues[0]
                + " position=" + proto.Position.ToString("F1") + " icon=" + (proto.iconSprite != null ? proto.iconSprite.name : "null")
                + " nameTr=" + proto.name + " descTrLen=" + (proto.description != null ? proto.description.Length : 0));
            return true;
        }

        private static int PickId(TechProtoSet set)
        {
            if (set.Select(PreferredId) == null) return PreferredId;
            for (int id = MaxId; id >= MinId; id--)
            {
                if (id % 10 == 1) continue; // 原版 CheckUpgradeTech 的分支科技判定规则，避开
                if (set.Select(id) == null)
                {
                    Log.Warn("[Tech] 科技 ID " + PreferredId + " 已被其他 MOD 占用，改用空闲 ID " + id);
                    return id;
                }
            }
            return 0;
        }

        /// <summary>UI 显示口径：GetHashNeeded(curLevel) × ItemPoints / 3600，每格 1000。</summary>
        internal static long CostPerMatrix => HashNeeded * MatrixPointsEach / 3600;
    }
}
