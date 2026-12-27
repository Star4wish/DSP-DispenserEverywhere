using DSPCore;

namespace DispenserEverywhere
{
    /// <summary>DSPCore 本地化表：科技/描述使用稳定 Key，游戏内由 DSPCore 在 Preload 阶段翻译。</summary>
    internal static class Localization
    {
        internal const string ModTitleKey = "dispenser-everywhere.title";
        internal const string TechNameKey = "dispenser-everywhere.tech.flight-control.name";
        internal const string TechDescKey = "dispenser-everywhere.tech.flight-control.desc";
        internal const string TechConclusionKey = "dispenser-everywhere.tech.flight-control.conclusion";

        internal const string TechNameZh = "综合飞控系统";
        internal const string TechDescriptionZh =
            "综合飞控系统迎来全面突破：新一代飞控核心打破传统算力与响应瓶颈，融合实时风场补偿、高精度导航与自适应姿态控制，重构高速巡航下的轨迹预测与集群避障算法。\n配送无人机飞行速度提升1000%，取货与投送更加迅捷高效。";
        internal const string TechConclusionZh = "飞控系统升级完成：配送无人机进入高速巡航时代。";

        internal const string TechNameEn = "Integrated Flight Control";
        internal const string TechDescriptionEn =
            "A breakthrough in integrated flight control: the next-generation flight core overcomes compute and response bottlenecks with real-time wind compensation, high-precision navigation, adaptive attitude control, high-speed trajectory prediction and swarm collision avoidance.\nDelivery drone speed is increased by 1000%, making pickup and delivery much faster and more efficient.";
        internal const string TechConclusionEn = "Flight control upgrade complete: delivery drones enter the high-speed cruise era.";

        internal static void Register(ModContext mod)
        {
            mod.Localization.SetDefaultLanguage("zh-CN");
            mod.Localization.SetText(ModTitleKey, "zh-CN", "配送器全建筑挂载");
            mod.Localization.SetText(ModTitleKey, "en-US", "Dispenser Everywhere");

            mod.Localization.SetText(TechNameKey, "zh-CN", TechNameZh);
            mod.Localization.SetText(TechNameKey, "en-US", TechNameEn);
            mod.Localization.SetText(TechDescKey, "zh-CN", TechDescriptionZh);
            mod.Localization.SetText(TechDescKey, "en-US", TechDescriptionEn);
            mod.Localization.SetText(TechConclusionKey, "zh-CN", TechConclusionZh);
            mod.Localization.SetText(TechConclusionKey, "en-US", TechConclusionEn);
        }
    }
}
