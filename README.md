# 配送器全建筑挂载（Dispenser Everywhere）

让原版 **物流配送器（2107）** 可以安装在 **制造台 / 熔炉 / 化工厂 / 精炼厂 / 粒子对撞机 / 战场分析基站** 上，让 **大型采矿机** 可被配送机取货，并与 **MultipleDelivery（六格配送器）** 兼容。

> 当前版本：**v2.1.0（DSPCore 0.3.0 原生版）**。模组使用 DSPCore 0.3.0 的绑定、配置、内容注册、补丁平台、本地化、存档与生命周期接口；不再依赖 CommonAPI 或 LDBTool，**不保证兼容 v1 旧存档**（请使用新档验证）。玩法范围与 v1.3.0 对齐：全建筑挂载、液体建筑、六格智能猜测、隐藏产物配送器、蓝图、综合飞控系统。

## 依赖

| 依赖 | 说明 |
|---|---|
| BepInEx 5.4.17 | Thunderstore `xiaoye97-BepInEx-5.4.17` |
| **DSPCore 0.3.0** | Thunderstore `DSPModding-DSPCore-0.3.0`，**必需**；本模组不再需要 CommonAPI、LDBTool、DSPModSave 或 BuildBarTool |

其他模组若仍需要旧前置可继续安装；本模组自身不引用也不等待它们。

## 支持范围

| 宿主 | 取货（供给） | 投料（需求） | 说明 |
|---|---|---|---|
| 制造台 Mk.I~III / 重组式制造台 | ✅ | ✅ | 装配器族，固体 I/O |
| 电弧 / 位面 / 负熵熔炉 | ✅ | ✅ | 同上 |
| 化工厂 / 量子化工厂 | ✅ | ✅ | 固体/液体原料均可 |
| 原油精炼厂 / 微型粒子对撞机 | ✅ | ✅ | 与固体建筑走同一 `served[] / produced[]` 链路；配送无人机可配送液体物品 |
| 战场分析基站（3009） | ✅ | ✅ | 自带真实仓储，放置放行即可 |
| 大型采矿机（2316） | ✅ | — | 从 `StationComponent.storage[]` 批量取货，保留增产点数语义；默认开关为关闭（`AllowBigMiner=false`），需在配置中启用 |
| 储物仓 / 大储物仓 | ✅ | ✅ | 原版行为不变，不走虚拟仓储改道 |

分馏塔（2314）是独立分馏组件而非装配器，不挂配送器，不在支持范围。

## 隐藏产物配送器（自动）

给装配器族（制造台 / 熔炉 / 化工厂 / 精炼厂 / 对撞机）挂上实体配送器后，本 MOD 自动在同一宿主上附加一台**隐藏的产物配送器**：

- 产物筛选**随宿主配方自动同步**：原版单格 = 主产物；检测到 MultipleDelivery 时，副产物按顺序写入 5 个侧格（合计最多 6 个）；
- 默认状态：**向其他配送器配送** + **仅向伊卡洛斯配送**（只供货、不收玩家物品），在物流网络中像普通配送器一样参与配对；
- 运输机免费补满到上限，充电功率拉满（满功率快速充满），不需要玩家手动配置；
- 不可见、不可点击，不占小地图；拆除实体配送器或宿主时同步删除；蓝图复制不包含它、粘贴后自动补建；读档后保持隐藏与筛选；
- 配置项 `[Behavior] EnableHiddenProductDispenser` 可关闭自动补建；已有隐藏产物配送器仍会随宿主同步筛选，拆除时清理；
- 隐藏映射保存在 DSPCore 的 `.dspcore` 侧车（`mod.Save` 存档块，按星球记录 host→hidden）中；若侧车缺失，加载时会从原版「同虚拟仓储 + 无 addon 连接」的关系自愈重建；
- 多人联机（Nebula 等）暂未适配，联机请关闭该功能。

## 综合飞控系统（升级页四糖科技）

在科技树 **升级** 页面提供四色矩阵科技「综合飞控系统」：

- **DSPCore 稳定键**：`star4wish.dsp.dispensereverywhere:flight-control-system`，首选 ID 2099；实际编号由 DSPCore 分配（若被占用自动改用安全空闲编号并仍投射到升级页）；
- **前置**：无前置科技，可直接加入研究队列；
- **研究消耗**：蓝糖 ×1000、红糖 ×1000、黄糖 ×1000、紫糖 ×1000（四种矩阵各 12 点、`HashNeeded=300000`，按原版公式 `300000 × 12 / 3600 = 1000`）；
- **升级效果**：**配送无人机（游戏内名「配送运输机」）飞行速度提升 1000%**。走原版科技功能 34：`logisticCourierSpeedScale += 10.0`，与原版「运输船引擎」系列的配送运输机速度升级按原版规则加法叠加，对全部配送器（含隐藏产物配送器）生效；
- **图标**：使用原版「配送范围」最高等级（科技 4005）的无人机图标（`Icons/Tech/4005`，`IconTag=psfw5`）；
- 名称、描述、结论使用 DSPCore 本地化 Key（`Localization.cs` 注册 zh-CN / en-US），由 DSPCore 在 Preload 阶段翻译；
- 科技通过 `mod.Data(data => data.CreateTech(new ProtoStableId(key, 2099), ResearchCost.Hash(...))...)` 声明（`.Name / .Description / .Page(TechPage.Upgrade) / .Position / .Configure`），运行时 ID 由 `mod.DataFinalFixes` 回填；DSPCore 统一追加 LDB、重建索引/依赖/图标缓存并持久化稳定 ID，**不等待 LDBTool、不直接改写 `LDB.techs.dataArray`、不反射私有字段**。

> 速度加成计入原版保存的速度倍率；卸载 MOD 后已获得的原版科技效果是否保留取决于原版对未知/缺失科技的处理。

## 安装

1. 安装 **BepInEx 5.4.17**；
2. 安装 **DSPCore 0.3.0**（把 DSPCore 包的 `patchers` 与 `plugins` 合并到 BepInEx，保持目录结构）；
3. 把本模组的 `DSP-DispenserEverywhere.dll` 放进 `BepInEx/plugins/DSP-DispenserEverywhere/`（Thunderstore 包已按此结构打包）；
4. 启动游戏，使用**新存档**；需要保留进度时请同时复制 `.dsv` 与同名 `.dspcore`。

## 用法

1. 正常建造制造台 / 熔炉 / 化工厂 / 精炼厂 / 对撞机 / 基站 / 大型采矿机；
2. 手持物流配送器，**直接对准建筑本体**点击放置（预览会自动吸附到宿主顶面/适配点）；
3. 后续配置与官方配送器一致：筛选物品、玩家配送 / 仓储供需模式、补运输机；对装配器族宿主点击「智能猜测」可按宿主配方猜原料/产物（已设筛选后可再次点击循环；检测到 MultipleDelivery 时一次写入 6 格）。

## DSPCore 原生架构

| 能力 | DSPCore 0.3.0 适配后的实现 |
|---|---|
| 绑定与依赖 | `[BepInDependency(DSPCorePlugin.PluginGuid)]` + `DspCore.Bind(this)`，全部入口挂在 `ModContext` |
| 配置 | `mod.OptionsSection("General" / "Placement" / "Behavior" / "Compat" / "Dev").ShowInSettings()` + `BindBool/BindFloat/BindString`；自动写入独立 `.cfg` 并显示在原版「设置 → 模组设置」页 |
| 科技内容 | `mod.Data(...)` → `CreateTech(new ProtoStableId(key, 2099), ResearchCost.Hash(300000, 四色矩阵各 12 点))` → `Name / Description / Page(TechPage.Upgrade) / Position / Configure`；`mod.DataFinalFixes` 中通过 `data.TryGetTech` 回填运行时 ID；实际 LDB 追加与缓存重建由 DSPCore 完成 |
| 本地化 | `mod.Localization.SetDefaultLanguage` + `mod.Localization.SetText(key, language, value)`，覆盖 zh-CN / en-US；DSPCore 负责注入原版翻译表与回退 |
| 条件补丁 | `mod.Patch("game-hooks", apply, configure: options => options.Description = "...")` 由 DSPCore 条件补丁平台登记；玩法所需的 Harmony 钩子（放置、IO、蓝图、隐藏显示、UI 修复）保留在 `Patches/` |
| 每星球状态 | `DispenserPlanetSystem` 由 MOD 自管：`ConditionalWeakTable<PlanetFactory, ...>` 按工厂懒创建；绑定登记、虚拟仓储、建造成对修复、隐藏配送器注册/队列/Tick、拆除清理均归每颗星球的实例所有（DSPCore 0.3.0 不再公开 `CorePlanetSystem` / PlanetSystem 注册） |
| 存档 | 隐藏映射由 `mod.Save.Register(Load, Save, options => options.LoadOrder = CoreLoadOrder.Preload)` 写入 DSPCore `.dspcore` 侧车（格式版本 1，按星球 ID 存 host→hidden）；`PlanetFactory.Import` 前后重置运行时状态并从原版连接自愈重建 |
| 生命周期 | 隐藏产物队列通过 `DSPCore.Lifecycle.OnUpdate` 每帧统一排空；`PlanetFactory.Import/Free` 钩子维护工厂级系统与读档重建；开发命令台同样经 `Lifecycle.OnUpdate / OnDestroyed` 接入 |
| 弱引用索引 | 仅 `DispenserComponent` 无工厂参数的 Precalc/充能钩子通过 `ConditionalWeakTable` 定位所属星球系统，条目由系统维护并在释放时移除；不再有 `planetId -> dispatcher` 的全局静态注册表 |

### 玩法实现要点（保留）

- **放置放行**：`BuildTool_Addon.UpdateRaycast / DeterminePreviews / CheckBuildConditions` 后置把白名单宿主设为附加物目标，并使用 `HostKinds.GetPlacement` 的按 proto 位置/朝向覆盖（3009/2714 降至主平台并 +90°、2308 降 0.60m +90°、2310 左侧中部圆盘）。
- **空转门与虚拟仓储**：没有 `storageId` 的装配器族/大矿机由所属星球系统 `EnsureVirtualStorage` 建 1 格永远为空的原版 `StorageComponent`，使原版 `ConnectToDispenser`、tick、原生存档连接正常；真正取放由 `HostInventory` 转译到宿主真实库存。
- **取货/投料**：`PlanetFactory.PickFromStorage / InsertIntoStorage` 及 `DispenserComponent.PickFromStoragePrecalc / InsertIntoStoragePrecalc` 四钩子按实体/仓储绑定改道到 `produced[]`（供给）、`served[] / incServed[]`（需求，缓冲上限与 `AssemblerComponent.UpdateNeeds()` 一致）、大矿机 `StationComponent.TakeItem`。液体物品不排除。
- **建造成对修复与蓝图**：蓝图补丁放行配送器预览/预建造；每星球系统的 `DispenserLinker` 按预建造映射/顶面几何在任意实体化顺序下补虚拟仓储与双向连接；预建造 id 复用会清理陈旧映射。
- **拆除清理**：拆实体配送器先同步删除隐藏产物配送器，再在无人使用时回收虚拟仓储并归零 `host.storageId`；拆宿主前先断开指向仓储的配送器并清除隐藏产物。
- **可选项联动**：MultipleDelivery 通过 BepInEx 插件表 + 反射桥接（可选），六格写入与右侧刷新沿用其公开 `SetDispenserFilter` / `RefreshDispenserTraffic`；未被安装时安全回退单格。
- **兼容修复**：`UIGame.OnPlayerInspecteeChange` 期间临时隐藏虚拟仓储的 `storageId` 防止生产建筑被当作储物仓；对装配器族做窗口兜底。`DispenserComponent.GuessFilter` 对装配器宿主按配方候选猜物品并跳过建造时自动猜测。

源码目录：`Core/`（宿主规则、库存、星球系统、Linker、MultipleDelivery 桥、科技、本地化、配置）、`Patches/`（Harmony 钩子适配）、`Dev/DevHarness.cs`（仅开发自测命令台，默认关闭）。`refs/DSPCore.dll` 是构建用作者侧引用（不随包发布）。

## 配置（`BepInEx/config/star4wish.dsp.dispensereverywhere.cfg`，同时显示于「模组设置」）

| Section / 键 | 默认 | 说明 |
|---|---|---|
| `General / Enabled` | `true` | 总开关；关闭后各钩子运行时短路 |
| `General / Verbose` | `false` | 详细调试日志 |
| `Placement / ModifyPlacement` | `true` | 允许把配送器放在白名单宿主上 |
| `Placement / ForcePlacementOk` | `true` | 忽略白名单宿主落点的碰撞/贴地误判，保留物品不足/超距等原版校验 |
| `Placement / AllowAssembler` | `true` | 允许全部装配器族（含精炼厂/对撞机） |
| `Placement / AllowBattleBase` | `true` | 允许战场分析基站 |
| `Placement / AllowBigMiner` | `false` | 允许大型采矿机（实验性；README 以往误标 true，v2 按代码实际默认值列出） |
| `Placement / ExtraTopOffset` | `0` | 顶面落点高度微调（米） |
| `Behavior / EnableSupply` | `true` | 允许从宿主取货 |
| `Behavior / EnableDemand` | `true` | 允许向宿主投料 |
| `Behavior / EnableRecipeGuess` | `true` | 按宿主配方智能猜测（含 MultipleDelivery 六格） |
| `Behavior / EnableHiddenProductDispenser` | `true` | 自动附加隐藏产物配送器（多人联机暂不支持） |
| `Compat / AllowBlueprint` | `true` | 支持配送器与宿主的蓝图复制/粘贴及任意建造顺序修复 |
| `Compat / FixInspectWindow` | `true` | 修复装了配送器后左键无法打开生产建筑窗口 |
| `Dev / EnableDevConsole` | `false` | 开发期 `devcmd.txt` 命令台（启动时读取开关；发布游玩保持关闭） |
| `Dev / DevCommandDir` | `""`（空 = 插件目录） | 开发命令目录 |

## 已知限制

- **v2.0.0 不保证兼容 v1 旧存档**：v1 的隐藏映射是运行时从旧连接扫描重建的；v2 改由 `.dspcore` 侧车 + 原版连接自愈，使用前建议新档或完整备份。迁移不负责清理旧版残留的 `.dspcore`/自定义数据。
- **v2.1.0 存档格式说明**：隐藏映射由 `mod.Save` 单一存档块保存（按星球 ID）；v2.0.0 遗留的星球系统隐藏映射块不会被读取，但隐藏产物配送器会从原版「同虚拟仓储 + 无 addon 连接」关系自动重建，无需手动处理。
- 隐藏产物配送器仅支持单人；多人联机（Nebula 等）暂未适配，联机请关闭 `EnableHiddenProductDispenser`。
- 大型采矿机落点取塔顶，可用 `ExtraTopOffset` 微调；默认未开启 `AllowBigMiner`。
- 分馏塔为独立分馏组件，不在支持范围。
- 真实鼠标「覆盖粘贴到已有建筑」的 cover/replace 分支依赖鼠标碰撞体状态，自动化验证覆盖了直连蓝图管线与预建造顺序，但不完全等价人工 UI 操作。
- 综合飞控系统速度加成与原版/其他 MOD 的倍率按原版加法叠加，不是独立乘区；若其他 MOD 直接改写 `logisticCourierSpeedScale`，以各自实现为准。
- 保留的 Harmony 钩子面向原版游戏内部方法签名（基线 DSP 0.10.35.29151）；游戏大版本更新后需同步适配。DSPCore 未提供放置、库存改道、实体显示跳过等玩法级 API，因此这些钩子仍由模组实现，但生命周期、配置、内容、科技、补丁登记与持久化均由 DSPCore 托管。

## 验证

- **离线校验**：`pwsh -NoProfile -File .\tools\verify-dspcore.ps1`。脚本会执行 Release 构建并检查：`refs/DSPCore.dll` 与 DSPCore 0.3.0 发布包 DLL SHA-256 `47654DC8...D3D7C2F` 一致、成品仅引用 DSPCore 且不引用 CommonAPI/LDBTool/DSPModSave/RecipeSlots、BepInEx 5.4.17.0 / 0Harmony 2.5.5.0 基线、manifest 必需依赖 `DSPModding-DSPCore-0.3.0` 与三处版本一致、源码无旧库/旧配置/已变更 API、关键 DSPCore 接入点存在、旧静态注册表已删除。
- **v2.0.0（DSPCore 0.2.0）隔离实机冒烟记录（历史证据）**：临时备份原游戏 `plugins/patchers/config` 与存档目录，使用只含 `BepInEx 5.4.17 + DSPCore 0.2.0 + 本模组 2.0.0` 的干净环境（另加此前已验证的 DSPCore 原生版 MechDawn 仅作为无人值守开新档/自动读档驱动，无 CommonAPI/LDBTool），测试后已完整还原环境并删除测试存档。实测：
  - DSPCore 日志 `Applied Data proto 2099 ... to TechProto at index 359`；运行期 `techinfo 2099`：`nameTr=综合飞控系统`、中文描述/结论、`page=1`、图标 `IconPath=Icons/Tech/4005`、`IconTag=psfw5`、`iconSprite=4005 (80×80)`（与原版 4005「配送范围」为同一精灵）、四色矩阵 `[6001,6002,6003,6004]` 点数 `[12,12,12,12]`、Hash 300000、`functions=[34] values=[10]`、解锁文案 `+1000% 配送运输机速度`；
  - 新档星球 103 挂载 DSPCore 星球系统；生成制造台（2303）并挂配送器后：`bindings=1 hidden=1 pendingEnsure=0 pendingSync=0`，虚拟仓储 1 格为空；隐藏实体 `modelId=0/colliderId=0/mmblockId=0`、`storageMode=Supply/playerMode=Supply`、`filter=1101`、运输机 10 台且 `autoReplenish=True`、`energyPerTick=27000000=energyMax`；
  - `produced=50 → PickFromStorage(10)=10 → produced=40 → PickFromStorage(100)=40`；`InsertIntoStorage(5)=4 → served=4`（cap=requireCounts×bufferMul=2×2）；带增产点数插入 5 得 `inserted=4, remainInc=2`；`guess` 把需求筛选从 0 设为 1001；`inspect` 返回 `assembler=True storage=False`；
  - 拆除实体配送器：隐藏实体同步删除、`state 1` 的 `storageId=0`、`bindings=0 hidden=0`，日志确认虚拟仓储回收；
  - 存档生成 `DE_DSPCORE_SMOKE.dsv`（2,807,497 B）与 `.dspcore`（13,518 B），保存时日志记录隐藏映射 1 条；重启自动读档后 `.dspcore` 提示 1 条并被星球系统 `Init` 校验匹配 `1/1`，重建 `bindings=1 hidden=1`，隐藏实体三个显示 ID 仍为 0、筛选/模式保持，再次 `PickFromStorage` 取 7 件成功；
  - 两次实机日志中，本模组日志告警/错误 0 条、本模组 DSPCore 声明告警/错误 0 条、应用异常 0 条。
- **v2.1.0 交付物**：`bin/Release/DSP-DispenserEverywhere.dll`（构建后记录于最终报告），Release 构建 0 警告 0 错误；离线校验 10 项全部通过；适配 DSPCore 0.3.0 发布包（`05741a4`）。

## 更新日志

见 [CHANGELOG.md](CHANGELOG.md)。
