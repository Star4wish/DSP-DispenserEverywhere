# CHANGELOG

## 2.1.0

- **DSPCore 0.3.0 适配**：
  - `manifest.json` 依赖改为 `DSPModding-DSPCore-0.3.0`；`refs/DSPCore.dll` 更新为 DSPCore 0.3.0 发布包（SHA-256 `47654DC8470826BDB4648B1E735C8A4829368491DBDE6490558E075AED3D7C2F`）；csproj / Plugin.cs / manifest 版本统一为 2.1.0。
  - 科技注册迁移到 0.3.0 构建器：`data.CreateTech(new ProtoStableId(key, 2099), ResearchCost.Hash(300000, 四色矩阵各 12 点))` + `.Name/.Description/.Page(TechPage.Upgrade)/.Position/.Configure`；`mod.Data` / `mod.DataFinalFixes` 的回调选项改为 `options => options.Purpose = ...`，运行时 ID 通过 `data.TryGetTech` 回填。
  - 本地化改为 `mod.Localization.SetDefaultLanguage("zh-CN")` + `mod.Localization.SetText(key, language, value)`；配置分区改为 `.ShowInSettings()`；条件补丁改为 `mod.Patch("game-hooks", apply, configure: options => options.Description = ...)`。
  - DSPCore 0.3.0 不再公开 `CorePlanetSystem` / PlanetSystem 注册：每星球状态改为 MOD 自管（`ConditionalWeakTable<PlanetFactory, DispenserPlanetSystem>` 懒创建，`PlanetFactory.Import/Free` 钩子维护）；隐藏映射改用 `mod.Save.Register(Load, Save, options => options.LoadOrder = CoreLoadOrder.Preload)` 写入 `.dspcore` 侧车（格式版本 1，按星球 ID 记录 host→hidden）；读档后仍从原版连接自愈重建。旧 v2.0.0 的星球系统隐藏映射块不再读取，但不影响重建。
- **修复日志刷屏**：取放/预判钩子不再逐 tick 写调试日志，改为开启 `Verbose` 时每秒最多输出一条汇总（含调用次数与末次样本）；放置/蓝图的落点条件检查等每帧日志改为限流调试日志（同一类别每 2 秒最多一条），并去掉未受开关保护的无条件 `Info` 日志。
- **综合飞控系统（科技 2099）图标调整**：改用原版「配送范围」最高等级（科技 4005）的无人机图标（`Icons/Tech/4005`，`IconTag=psfw5`），替换此前沿用的紫色矩阵图标。已在隔离环境实测 `2099` 与 `4005` 的 `IconPath`、`IconTag` 与 `iconSprite`（80×80，`4005`）完全一致。

## 2.0.0

- **DSPCore 0.2.0 原生重构（破坏性架构版本，不考虑 v1 旧存档兼容）**：
  - 插件入口改为 `[BepInDependency(DSPCorePlugin.PluginGuid)]` + `DspCore.Bind(this)`；`manifest.json` 新增必需依赖 `DSPModding-DSPCore-0.2.0`。
  - **配置**：`ModConfig` 全面改用 DSPCore `OptionsSection(...).ForSettingsPage()` 与 `OptionEntry<T>`；保留原 Section/Key/默认值，同时出现在游戏「设置 → 模组设置」页。
  - **综合飞控系统**：删除等待 `LDBTool.Finshed`、直接扩写 `LDB.techs.dataArray`、同步 `dataIndices`、反射私有字段与 `Plugin.Update` 轮询；改用 `mod.Data(data => data.CreateTech("flight-control-system", ...))` + `.AsUpgrade()` + `.Matrix(...)` + `.Position(...)` + `.Configure(...)`。ID 由 DSPCore 稳定 ID 分配（首选 2099），页面显式投射为升级页，名称/描述/结论经 DSPCore 本地化 Key（zh-CN/en-US）注册与翻译，图标沿用原版紫糖 ItemProto 数据。
  - **补丁平台**：新增 `DSPCore.Patches` 登记入口 `mod.Patch(Plugin.Guid + ":game-hooks", ...)`；保留的 Harmony 钩子只负责调用模组的 DSPCore 原生运行时组件。
  - **生命周期与状态**：新增 `DispenserPlanetSystem : CorePlanetSystem`，每星球独立持有虚拟仓储绑定、`DispenserLinker`（原静态预建造→实体映射改为实例状态）、隐藏配送器注册表/待处理队列；删除 `HiddenDispensers`、`VirtualStorages` 两个全局静态注册表类，原 `DispenserLinker` 重写为实例化实现。隐藏队列由 `DSPCore.Lifecycle.OnUpdate` 驱动的 `TickAll` 每帧排空（实机确认 DSPCore 0.2.0 的 `CorePlanetSystem.Update` 只覆盖串行 `FactorySystem.GameTick`，并行工厂更新路径不触发；`Update` 仍保留为幂等兼容入口）。
  - **存档**：隐藏映射通过 `CorePlanetSystem.Export/Import` 写入 DSPCore `.dspcore` 侧车（格式版本 1）；`Init/IntoOtherSave/Free` 维护状态，`PlanetFactory.Import` 后从原版连接自愈重建；无需旧版自定义段。
  - **读档时序**：`PlanetFactory.Import` 前后置通知所属星球系统；系统 `Init` 也执行重建，兼容 DSPCore 在 `.dspcore` Postload 创建系统的加载路径。
  - **DispenserComponent 钩子**：仅 Precalc/充能这类没有 `PlanetFactory` 参数的回调使用 `ConditionalWeakTable` 弱索引找到所属星球系统；条目随系统清理，不再跨星球/跨存档常驻。
  - **DevHarness**：命令通道改由 `DSPCore.Lifecycle.OnUpdate/OnDestroyed` 驱动，全部对隐藏配送器/Linker 的调用改走当前工厂的 `DispenserPlanetSystem`。
- 版本号升至 **2.0.0**（csproj / manifest / Plugin 常量 / 文档一致）；Release 构建 0 警告 0 错误。本版本不依赖 CommonAPI、LDBTool（仅保留 BepInEx 5.4.17 自带 Harmony 与 DSPCore）。新增 `tools/verify-dspcore.ps1` 离线校验（10 项全通过）。
- **隔离实机冒烟通过**（仅 `BepInEx 5.4.17 + DSPCore 0.2.0 + 本模组 2.0.0`，迁移版 MechDawn 仅作自动开新档/读档驱动，无 CommonAPI/LDBTool；原游戏环境/存档已还原、测试档已清理）：
  - 科技：DSPCore 原生应用 `2099` 于 index 359；运行期中文名称/描述/结论、升级页、紫糖 `i-matrix` 图标、四矩阵各 12 点/Hash 300000、功能 34 值 10、`+1000% 配送运输机速度` 文案全部正确。
  - 运行时：新档成功挂载每星球系统；执行顺序中首轮发现 DSPCore 0.2.0 `CorePlanetSystem.Update` 在并行工厂 Tick 下不触发，已改为 `Lifecycle.OnUpdate` 帧级排空。最终挂载制造台后自动建立虚拟仓储、实体配送器与隐藏产物配送器（`bindings=1 hidden=1 pending=0`；隐藏实体 `modelId/colliderId/mmblockId=0`、Supply/仅伊卡洛斯、filter=1101、运输机 10 台 auto、充电功率=energyMax）。
  - 功能：`PickFromStorage` 50→40→0 精确；`InsertIntoStorage` 5→4（cap=2×2），带 inc 6→4 且 `remainInc=2`；`guess` 需求筛选 0→1001；`inspect` 仅打开装配器窗口；拆除实体配送器后隐藏实体消失、虚拟仓储回收且宿主 `storageId=0`。
  - 存档：保存生成 `DE_DSPCORE_SMOKE.dsv` 与 13,518 B `.dspcore`（记录隐藏映射 1 条）；重启自动读档后 DSPCore 将提示交给星球系统，`Init` 对账 `1/1` 并从原版连接重建 `bindings=1 hidden=1`，隐藏实体保持不可见、筛选 1101、重新取货 7 件成功。
  - 日志：本模组/DSPCore 相关告警、错误、应用异常均为 0。实机证据归档于工作区 `_analysis/dispenser-dspcore-smoke/evidence/`（非发布包内容）。
  - 最终交付 DLL（139,776 B，SHA-256 `D421E5E8FE8852879347545C75456E20727772A410B6DAE0D312398D8637807B`）在隔离环境复跑通过：新档挂载/隐藏创建/取放/猜测/检视/保存，以及重启读档 `Init 重建：绑定 1，实体配送器 1，隐藏配送器 1，侧车提示匹配 1/1` 后再次取货成功；最终产物两轮日志本模组告警/错误/异常均为 0。

## 1.3.0

- **新增升级页科技「综合飞控系统」**（紫色四糖科技，科技 ID **2099**）：
  - 位于升级页「配送范围」一行的右侧空位，使用原版紫色矩阵图标；无需前置科技，研究队列可直接排队；
  - 升级消耗：**蓝糖 1000 + 红糖 1000 + 黄糖 1000 + 紫糖 1000**（`HashNeeded=300000`，四种矩阵各 `ItemPoints=12`，按原版 `哈希 × 点数 / 3600` 对应实际消耗各 1000 个）；
  - 升级效果：**配送无人机（游戏内名「配送运输机」）飞行速度提升 1000%**。走原版科技功能 34：`logisticCourierSpeedScale += 10.0`，与运输船引擎既有速度升级按原版规则加法叠加；对所有物流配送器（含本 MOD 的隐藏产物配送器）均生效；
  - 科技描述：围绕新一代飞控核心突破算力与响应瓶颈，融合实时风场补偿、高精度导航、自适应姿态控制、高速巡航轨迹预测与集群避障算法；解锁结论为「飞控系统升级完成：配送无人机进入高速巡航时代。」；
  - 兼容性：新档初始化、旧档读档（原版会给缺失科技自动补 `TechState`）、研究完成结算与存档/读档均走原版链路。
  - 实机验证（DSP 0.10.35.29151，TESTMD 旧档，未保存原档）：升级页节点/提示/四格消耗/描述正确；哈希 299999/300000 时仍锁定且速度不变，补第 300000 点后解锁并弹出研究成果；实际配送速度 `62.4 → 122.4 m/s`（倍率 `10.4 → 20.4`，含原存档既有 +940% 升级，本科技净增 +10.0 倍率）；临时测试档保存→读档后仍为已解锁且加速保持。
- 版本 1.3.0。

## 1.2.2

- **粒子对撞机（2310）配送器位置调整（用户反馈）**：v1.2.1 把配送器放在顶部最大圆盘上不够美观；改为放在**左侧中部圆盘中心**：
  - 放置参数：`heightDelta = -6.00m`（顶部圆盘下方约 3m、到中部圆盘高度），局部偏移 `localOffset = (+3.60, 0, 0)`（模型左侧圆盘中心），朝向不变；
  - 旧存档里的对撞机配送器（含隐藏产物配送器）读档时自动迁移到新位置（实测宿主 21：dispenser 22/隐藏 27 从 `(-110.08,-49.15,175.88)` → `(-104.83,-50.59,171.49)`）；
  - 其他三类宿主（3009/2714/2308）参数不变。
- **Thunderstore 依赖修正**：`manifest.json` 的 BepInEx 依赖由不存在的 `xiaoye97-BepInExPack-5.4.17` 改为实际包名 `xiaoye97-BepInEx-5.4.17`（Thunderstore 上传不再报 “No matching package found”）；DLL 与功能不变。
- 版本 1.2.2。

## 1.2.1

- **修复四类宿主的配送器模型位置/朝向（第 12 轮，用户截图反馈）**：
  - 战场分析基站（3009）/ 无人机采矿基站（2714）：配送器**降低 3.75m** 到主平台顶面，并**旋转 90°**，使两侧卡扣落在顶面短边；
  - 精炼厂（2308）：配送器**降低 0.60m** 并**旋转 90°**，卡扣扣住顶面短边；
  - 微型粒子对撞机（2310）：配送器从天线顶部下移 **3.00m** 到**最大（顶部）圆盘的中心点**；
  - 新增 `HostKinds` 按建筑 protoId 的放置覆盖表，默认只影响上述四类，其他建筑位置/朝向不变；
  - **旧存档迁移**：读档/链接修复时检测已存在的配送器（含隐藏产物配送器），若位置/朝向不符合新规则则自动迁移并更新渲染（实测 TESTMD 中精炼厂/对撞机上的旧配送器自动修正）；
  - 新增开发命令 `modelcfg <protoId> <heightDelta> <yawDelta> [x y z]`（联调位置/朝向）；蓝图复制/粘贴、`attach`、UI 放置共用同一套覆盖表。
- 版本 1.2.1。

## 1.2.0

- **隐藏产物配送器（双配送器方案 A2，第 11 轮实现）**：给装配器族宿主上的实体配送器自动附加一台**隐藏的产物配送器**：
  - 真实 dispenser 实体、共享宿主虚拟仓储；创建/读档时跳过显示组件 → 无模型/无碰撞体/不占小地图/不可点击；
  - 默认 `storageMode = Supply`（向其他配送器配送）+ `playerMode = Supply`（仅向伊卡洛斯配送）；
  - 产物筛选随宿主配方**事件驱动**同步（不做每秒轮询）：无 MultipleDelivery 只写主产物；检测到 MultipleDelivery 时主产物进原版格、副产物按顺序进 5 个侧格（最多 6 个）；UI 选配方 / 粘贴建筑设置 / 蓝图粘贴 / 读档时更新；
  - 运输机免费补满到预制体上限 + `courierAutoReplenish`；充电功率拉满（`SetPCState` Postfix：`energyPerTick = energyMax`），初始 energy = 0；
  - 拆除实体配送器或宿主时同步删除隐藏配送器；蓝图复制自动排除隐藏实体、粘贴后自动补建；读档后按「共享虚拟仓储但宿主 addon 槽不指向它」纯连接判定重建注册表（无需自定义存档段）；
  - 新增配置 `[Behavior] EnableHiddenProductDispenser`（默认 `true`）；新增调试命令 `hdisp info|add|sync|remove|all`。
- 实机验证（TESTMD）：主/副产物配送到需求配送器（40+20 精确入库）、真实 UI 配方回调同步、读档后仍隐藏且筛选正确、拆除/重建同步、蓝图复制排除隐藏+粘贴自动补建、12 宿主压测物品守恒 1200/1200 无异常。
- 已知边界：多人联机暂不考虑；真实鼠标「覆盖粘贴」分支建议人工复测；开发命令台在游戏内读档后直接 attach 会触发原版 `BuildTool.NotifyBuilt` 空引用（测试通道限制，正常 UI 建造不受影响）。
- 版本 1.2.0。

## 1.1.1

- **蓝图复制/粘贴真实链路验证 + 追加兜底（第 9 轮）**：用真实 `BuildTool_BlueprintCopy.GenerateBlueprintData`
  与 `BuildTool_BlueprintPaste` 的预览→条件→预建造→实体化管线，在实机完成「复制 → 粘贴」回归：
  制造台 + 配送器的配方、虚拟仓储、连接全部随蓝图正确复制；重复粘贴、贴完后再复制也都正常。
  - 修复/增强：`PatchBlueprint.CheckBuildConditions` 新增「蓝图内宿主预览几何兜底」——当蓝图缺少
    「配送器 → 宿主」引用（外部/旧版蓝图、只复制配送器等）时，按 `宿主顶面 = 配送器位置` 在本次粘贴的
    预览池里找宿主并补连接。实测：清空宿主引用后粘贴仍能正确挂接并建出虚拟仓储。
  - 「只复制配送器 → 粘贴到已有生产建筑」的追加场景实测通过（预览找到已有宿主、贴出后自动补虚拟仓储并连接）。
  - 新增开发命令 `bpcopy` / `bppaste` / `bpstrip` / `bpinfo`（真实蓝图管线测试用，仅开发期）。
  - 已知测试边界：真实鼠标框选/点击 UI、以及「覆盖粘贴到已有建筑」的 cover/replace 覆盖分支未在自动管线中复现
    （直连管线无法完全模拟鼠标光标碰撞体状态），留待真实 UI 手测。
- 版本 1.1.1。

## 1.1.0

- **液体建筑支持（撤销 X1 限制）**：依据用户研究结论——原版配送无人机可配送液体物品；反编译核对 `StorageComponent.AddItem` 不排斥
  `ItemProto.IsFluid` 物品、装配器 tick 对 `served/produced` 的处理与配方类型无关。因此：
  - `HostKinds.Classify` 不再按配方类型排除 Refine / Particle，凡 `assemblerId > 0` 均可挂载；
  - 蓝图/命中判定改用 `desc.isAssembler`（含液体建筑）；
  - 智能猜测候选不再跳过液体物品；
  - 移除 `HostKinds.IsSolidAssembler`。
  精炼厂（2308）/ 微型粒子对撞机（2310）与固体建筑走同一取放链路；分馏塔为独立分馏组件（`isAssembler=False`），不需要/不支持挂配送器，不在支持范围。
- **MultipleDelivery 六格智能猜测**：检测到 MultipleDelivery（GUID `org.ProfessorCat305.MultipleDelivery`）正确加载时，
  点击智能猜测把配方所需的**全部**原料（需求模式）/产物（供给模式）一次写入 6 个筛选格：
  原版 `dispenser.filter`（第 1 格）+ MD 侧表 `int[5]`（第 2~6 格）；写入前清空侧格、写入后 `RefreshDispenserTraffic` 重建配对。
  MD 未加载/绑定失败/配送器不在侧表时安全回退单格循环。新增 `Core/MultipleDeliveryBridge.cs` 与 `mdinfo` 调试命令。
- 版本 1.1.0。**本轮按用户要求未启动游戏、未部署到游戏**；离线 `dotnet build` 0 错 0 警，实机复验待用户允许。

## 1.0.1

- **修复：放置配送器后左键打不开生产建筑界面（即使拆除配送器也一样）**
  根因：虚拟仓储让宿主 `entityPool.storageId > 0`，原版 `UIGame.OnPlayerInspecteeChange` 因此打开储物仓窗口；
  且 `inspectAssemblerId` 等状态残留会导致原版不再重开生产建筑窗口。
  修复：检视面板执行期间把虚拟宿主的 `storageId` 临时视为 0、执行完恢复；并对装配器族宿主做「窗口未开则强制打开」兜底。
  配置项 `[Compat] FixInspectWindow`（默认 true）。
- **智能猜测扩展：按宿主配方猜物品**
  挂在装配器族上的配送器点击「智能猜测」时：需求模式（或其默认）→ 取配方**所需原料**（跳过液体）；
  供给模式 → 取配方**产物**；多个候选可重复点击循环。修复原版只依赖宿主仓储 contents 而在虚拟仓储上猜不出的问题。
  同时放开原版「仅 `filter==0` 时才猜」的限制（已设置筛选时点击也能重猜/换料），并跳过建造瞬间的原版自动猜测（保持筛选为空）。
  配置项 `[Behavior] EnableRecipeGuess`（默认 true）。
- 新增调试命令 `inspect <objId>`（模拟左键检视并报告窗口状态）、`guess <dispenserEntityId>`、`guessbtn <dispenserEntityId>`（走真实 UI 方法）。
- 版本 1.0.1。

## 1.0.0

- **压力测试通过**：6 台 / 12 台制造台各挂供给配送器 + 需求配送器，20 个配送器、18 个虚拟仓储、100 实体；
  物品守恒实测 **1800 = 600 + 1200**（多需求仓多对多配对下零丢失、零复制），全程日志无异常；
  新增 `stress` / `stresscheck`（守恒判定：储物 + 未取产物 + 在途/暂存 == 累计注入，且无在途）。
- **卸载还原验证通过**：带 MOD 建造的存档（20 配送器 + 18 虚拟仓储）在**移除 MOD 后**可正常载入、无任何异常、
  实体/组件可读（IcarusII 通道确认）；恢复 MOD 后同一存档 20 条连接全部自动重建，恢复后再投 20 件精确入库（1800→1820）。
- 版本 1.0.0，发布包与图标/清单定稿。

## 0.3.0

- **蓝图复制/粘贴支持**（配送器骑建筑随蓝图一起复制/粘贴）：
  - 复制侧：原版 `BlueprintBuilding` 对 `addonType==Storage` 建筑已记录 `slot0 → 宿主`，MOD 建造保持该连接可被复制；
  - 粘贴侧放行：`BuildTool_BlueprintPaste.CheckBuildConditions` 后置对白名单宿主（装配器族 / 熔炉族 / 化工厂 / 基站 / 大矿机）
    清除 `NeedAddonStorage` / `BlueprintNeedAddonTheCorrectPosition` 等误判，并补 `inputObjId/inputFromSlot=13/inputToSlot=0`；
    蓝图只含配送器时按图纸坐标在现有实体/预建造里查找宿主；
  - 基站宿主旁路：`CreatePrebuilds` 前缀把 `input` 引用临时转成 `inputObjId`，跳过原版对「配送器→基站」的二次拒绝，后置恢复；
  - 新增 **DispenserLinker 建造成对修复器**：任意建造顺序（配送器先建 / 宿主先建）都会在实体化后补齐虚拟仓储与连接，
    并清理「预建造 id 回收复用」造成的陈旧映射；
- 实机验收：`pbpair` 装配器两种顺序、基站两种顺序全部 PASS；蓝图补丁逻辑单测 normal/battle/asEntity PASS；
  蓝图式成对建造 + 普通放置混合存档读档后两条连接与虚拟仓储全部恢复。
- 版本 0.3.0。

## 0.2.0

- 大型采矿机（2316）取货：产物从 `StationComponent.storage[]`（站内真实库存）批量取货，
  与 `PickFrom` 的 station 分支同语义（含增产剂 inc）；实测站内 200 件 → 储物仓精确收到 200 件。
- 大型采矿机放置：`isVeinCollector + isStation` 建筑可挂载配送器（默认开启，塔顶落点）。
- 开发命令台改为默认关闭（`[Dev] EnableDevConsole`），发布态不会轮询 devcmd.txt。
- 版本号 0.2.0；新增 Thunderstore 打包脚本 `pack.ps1` 与 256×256 图标。
- IcarusII `game_get_entity` 独立通道交叉验证通过。

## 0.1.0

- 首个开发版本：放置放行（制造台族 / 熔炉族 / 化工厂 / 战场分析基站）、虚拟仓储宿主解析、
  装配器族取货 / 投料改道、供需容量预判、拆建清理、开发命令通道。
- 实机验收（DSP 0.10.35.29151 + MultipleDelivery 1.1.3）：放置 / 连接 / 取货 / 投料 / 端到端物流 /
  拆建清理 / 存档读档全部通过；编译 0 错 0 警。
