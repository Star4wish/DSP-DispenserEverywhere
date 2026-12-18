using DSPCore;

namespace DispenserEverywhere
{
    /// <summary>
    /// 模组配置：全部由 DSPCore Options 托管（独立 .cfg + 原版「模组设置」页），
    /// 不再使用 BepInEx ConfigEntry 手写绑定。字段保持原 Section/Key 与默认值。
    /// </summary>
    internal static class ModConfig
    {
        internal static OptionEntry<bool> Enabled;
        internal static OptionEntry<bool> Verbose;
        internal static OptionEntry<bool> ModifyPlacement;
        internal static OptionEntry<bool> ForcePlacementOk;
        internal static OptionEntry<bool> AllowAssembler;
        internal static OptionEntry<bool> AllowBattleBase;
        internal static OptionEntry<bool> AllowBigMiner;
        internal static OptionEntry<bool> EnableSupply;
        internal static OptionEntry<bool> EnableDemand;
        internal static OptionEntry<bool> AllowBlueprint;
        internal static OptionEntry<bool> FixInspectWindow;
        internal static OptionEntry<bool> EnableRecipeGuess;
        internal static OptionEntry<bool> EnableHiddenProductDispenser;
        internal static OptionEntry<float> ExtraTopOffset;
        internal static OptionEntry<bool> EnableDevConsole;
        internal static OptionEntry<string> DevDir;

        internal static void Init(ModContext mod)
        {
            var general = mod.OptionsSection("General").ForSettingsPage();
            Enabled = general.BindBool("Enabled", true, "总开关。关闭后所有补丁立即失效（不影响已建存档）。");
            Verbose = general.BindBool("Verbose", false, "详细日志（调试用）。");

            var placement = mod.OptionsSection("Placement").ForSettingsPage();
            ModifyPlacement = placement.BindBool("ModifyPlacement", true, "允许把配送器放置在白名单建筑上。");
            ForcePlacementOk = placement.BindBool("ForcePlacementOk", true, "忽略附加物落点判定中的碰撞/贴地错误（仅对白名单宿主生效）。");
            AllowAssembler = placement.BindBool("AllowAssembler", true, "允许所有装配器族建筑（制造台 / 熔炉 / 化工厂 / 精炼厂 / 对撞机，含液体建筑）。");
            AllowBattleBase = placement.BindBool("AllowBattleBase", true, "允许战场分析基站（它自带真实仓储）。");
            AllowBigMiner = placement.BindBool("AllowBigMiner", false, "允许放置在大型采矿机上（实验）。");
            ExtraTopOffset = placement.BindFloat("ExtraTopOffset", 0f, "放置高度微调（米）。若配送器悬空/下沉，调这个。");

            var behavior = mod.OptionsSection("Behavior").ForSettingsPage();
            EnableSupply = behavior.BindBool("EnableSupply", true, "允许配送机从宿主取货（产物侧）。");
            EnableDemand = behavior.BindBool("EnableDemand", true, "允许配送机向宿主投料（原料侧）。");
            EnableRecipeGuess = behavior.BindBool("EnableRecipeGuess", true, "智能猜测：按宿主配方猜物品（需求=原料 / 供给=产物；检测到 MultipleDelivery 时一次写入 6 个筛选格）。");
            EnableHiddenProductDispenser = behavior.BindBool("EnableHiddenProductDispenser", true,
                "为装配器族宿主自动附加一台隐藏的「产物配送器」：产物筛选随配方自动同步（主产物进原版格，检测到 MultipleDelivery 时副产物依次进侧格）；默认只向其他配送器/伊卡洛斯供货，拆除实体配送器或宿主时同步删除。");

            var compat = mod.OptionsSection("Compat").ForSettingsPage();
            AllowBlueprint = compat.BindBool("AllowBlueprint", true, "允许蓝图复制/粘贴中的配送器骑建筑（含任意建造顺序修复）。");
            FixInspectWindow = compat.BindBool("FixInspectWindow", true, "修复放置配送器后左键无法打开生产建筑窗口的问题（虚拟仓储被当成储物仓）。");

            var dev = mod.OptionsSection("Dev").ForSettingsPage();
            EnableDevConsole = dev.BindBool("EnableDevConsole", false, "开发期命令通道（devcmd.txt 轮询）。仅开发自测用，发布态保持 false。");
            DevDir = dev.BindString("DevCommandDir", "", "开发命令目录（留空=插件目录）。devcmd.txt 每秒轮询一次。");
        }
    }
}
