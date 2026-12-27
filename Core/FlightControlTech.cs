using System;
using DSPCore;

namespace DispenserEverywhere.Core
{
    /// <summary>
    /// 「综合飞控系统」——升级页的紫色四糖科技，改用 DSPCore 流式内容管线声明：
    ///   * mod.Data(data =&gt; data.CreateTech(...)) 自动分配稳定 ID（首选 2099）、重建 LDB 索引/依赖缓存；
    ///   * ProtoStableId(key, preferredId) + .Page(TechPage.Upgrade) 显式投射到升级页；
    ///   * .Name / .Description + mod.Localization.SetText 使用本地化 Key，由 DSPCore 写入游戏翻译；
    ///   * ResearchCost.Hash(300000, 四种矩阵各 12 点) → 每色消耗 300000×12/3600 = 1000；
    ///   * Configure 仅补充 DSPCore 0.3.0 构建器未公开的字段（SID、等级、功能 34、原版配送范围图标）；
    ///   * 不再等待 LDBTool、不再直接增删 LDB.techs.dataArray、不再反射私有字段。
    /// </summary>
    internal static class FlightControlTech
    {
        internal const string StableKey = "flight-control-system";
        internal const string QualifiedKey = Plugin.Guid + ":" + StableKey;
        internal const int PreferredId = 2099;

        internal const int MatrixBlue = 6001;
        internal const int MatrixRed = 6002;
        internal const int MatrixYellow = 6003;
        internal const int MatrixPurple = 6004;
        internal const string IconPath = "Icons/Tech/4005";
        internal const string IconTag = "psfw5";
        internal const int MatrixPointsEach = 12;
        internal const long HashNeeded = 300000;
        internal const int DroneSpeedFunction = 34;
        internal const double DroneSpeedBonus = 10.0; // +1000%：logisticCourierSpeedScale += 10.0
        internal const float TechPositionX = 29f;
        internal const float TechPositionY = -35f;

        internal static int RegisteredId { get; private set; }
        internal static bool Registered { get { return RegisteredId != 0; } }
        internal static string LastStatus { get; private set; } = "尚未声明";

        internal static TechProto Proto { get; private set; }

        /// <summary>在插件 Awake 中调用一次；实际提交由 DSPCore 的 Data 阶段统一调度。</summary>
        internal static void Register(ModContext mod)
        {
            RegisteredId = 0;
            Proto = null;
            try
            {
                mod.Data(data =>
                {
                    var stableId = new ProtoStableId(StableKey, PreferredId);
                    var cost = ResearchCost.Hash(
                        HashNeeded,
                        new ItemAmount(MatrixBlue, MatrixPointsEach),
                        new ItemAmount(MatrixRed, MatrixPointsEach),
                        new ItemAmount(MatrixYellow, MatrixPointsEach),
                        new ItemAmount(MatrixPurple, MatrixPointsEach));
                    var builder = data.CreateTech(stableId, cost);
                    builder
                        .Name(Localization.TechNameKey)
                        .Description(Localization.TechDescKey, Localization.TechConclusionKey)
                        .Page(TechPage.Upgrade)
                        .Position(TechPositionX, TechPositionY)
                        .Configure(proto =>
                        {
                            proto.SID = "flightControlSystem";
                            proto.sid = proto.SID;
                            proto.Level = 1;
                            proto.MaxLevel = 1;
                            proto.LevelCoef1 = 0;
                            proto.LevelCoef2 = 0;
                            proto.Published = true;
                            proto.IsHiddenTech = false;
                            proto.IsObsolete = false;
                            proto.IsLabTech = true;
                            proto.PreTechsMax = false;
                            proto.UnlockFunctions = new[] { DroneSpeedFunction };
                            proto.UnlockValues = new[] { DroneSpeedBonus };
                            // 沿用原版「配送范围」最高等级（4005）的无人机图标；原版科技在 Preload 时按 IconPath 从全局 Resources 加载。
                            proto.IconPath = IconPath;
                            proto.IconTag = IconTag;
                        });
                    Proto = builder.Proto;
                }, options => options.Purpose = "综合飞控系统（升级页科技）");
                LastStatus = "已声明到 DSPCore Data 管线，等待 DataFinalFixes 回填运行时 ID";
                Log.Info("[Tech] " + LastStatus + "，Key=" + QualifiedKey + "，首选 ID=" + PreferredId);
                mod.DataFinalFixes(data =>
                {
                    if (!data.TryGetTech(StableKey, out var registered))
                    {
                        LastStatus = "DataFinalFixes 未找到已注册科技";
                        Log.Warn("[Tech] " + LastStatus + "，Key=" + QualifiedKey);
                        return;
                    }
                    Proto = registered;
                    RegisteredId = registered.ID;
                    LastStatus = "已由 DSPCore 注册并应用，运行时 ID=" + registered.ID;
                    Log.Info("[Tech] " + LastStatus + "，「" + registered.name + "」page=" + registered.page
                             + " level=" + registered.Level + "/" + registered.MaxLevel
                             + " items=" + string.Join(",", registered.Items)
                             + " points=" + string.Join(",", registered.ItemPoints)
                             + " hash=" + registered.HashNeeded
                             + " costEach=" + CostPerMatrix
                             + " func=" + string.Join(",", registered.UnlockFunctions)
                             + " value=" + string.Join(",", registered.UnlockValues)
                             + " icon=" + (registered.iconSprite != null ? registered.iconSprite.name : "null"));
                }, options => options.Purpose = "综合飞控系统注册结果回填（稳定 ID → 运行时 ID）");
            }
            catch (Exception ex)
            {
                LastStatus = "声明异常：" + ex.GetType().Name + ": " + ex.Message;
                Log.Error("[Tech] 综合飞控系统声明异常：" + ex);
            }
        }

        /// <summary>UI 显示口径：GetHashNeeded(curLevel) × ItemPoints / 3600，每格 1000。</summary>
        internal static long CostPerMatrix { get { return HashNeeded * MatrixPointsEach / 3600; } }
    }
}
