# 配送器全建筑挂载（Dispenser Everywhere）

让原版 **物流配送器（2107）** 可以安装在 **制造台 / 熔炉 / 化工厂 / 战场分析基站** 顶面，
让 **大型采矿机** 可被配送机取货，并与 **MultipleDelivery（六格配送器）** 兼容。

> 当前版本：**v1.2.2**（粒子对撞机配送器改放左侧中部圆盘中心；v1.2.1 修正四类宿主模型位置/朝向；v1.2.0 新增隐藏产物配送器）。开发进度与设计见工作区
> `开发文档/配送器-全建筑挂载-开发文档.md`。

## 支持范围

| 宿主 | 取货（供给） | 投料（需求） | 说明 |
|---|---|---|---|
| 制造台 Mk.I~III / 重组式制造台 | ✅ | ✅ | 装配器族，固体 I/O |
| 电弧 / 位面 / 负熵熔炉 | ✅ | ✅ | 同上 |
| 化工厂 / 量子化工厂 | ✅ | ✅ | 固体/液体原料均可（v1.1.0 起液体同样支持） |
| 战场分析基站 | ✅ | ✅ | 自带真实仓储，放置放行即可 |
| 大型采矿机（2316） | ✅ | — | 从站内 `storage[]` 批量取货，实测 200 件精确转移 |
| 储物仓 / 大储物仓 | ✅ | ✅ | 原版行为不变 |
| 原油精炼厂 / 微型粒子对撞机 | ✅ | ✅ | v1.1.0 起支持：原版配送无人机可配送液体物品（分馏塔为独立分馏组件，不挂配送器，不在支持范围） |

## 隐藏产物配送器（v1.2.0，自动）

给装配器族（制造台 / 熔炉 / 化工厂 / 精炼厂 / 对撞机）挂上实体配送器后，本 MOD 会自动在同一宿主上附加一台**隐藏的产物配送器**：

- 产物筛选**随宿主配方自动同步**：原版单格 = 主产物；检测到 MultipleDelivery 时，副产物按顺序写入 5 个侧格（合计最多 6 个）；
- 默认状态：**向其他配送器配送** + **仅向伊卡洛斯配送**（只供货、不收玩家物品），在物流网络中像普通配送器一样参与配对，玩家靠近时也可向伊卡洛斯配送；
- 运输机免费补满到上限，充电功率拉满（上电后快速充满），不需要玩家手动配置；
- 不可见、不可点击，不占小地图；拆除实体配送器或宿主时自动同步删除；蓝图复制不包含它、粘贴后自动补建；读档后保持隐藏与筛选；
- 配置项 `[Behavior] EnableHiddenProductDispenser` 可关闭该功能（关闭后不再自动补建，已有隐藏配送器在拆除时清理）。

> 注意：该功能目前**不支持多人联机（Nebula 等）**，联机请先关闭；旧存档首次加载时会为已有的实体配送器自动补建隐藏配送器。

## 安装

1. 安装 **BepInEx 5.4.17**（Thunderstore 的 `xiaoye97-BepInExPack`）；
2. 把 `DSP-DispenserEverywhere.dll` 放进 `BepInEx/plugins/DSP-DispenserEverywhere/`；
3. 启动游戏。与 **MultipleDelivery（六格配送器）** 可同时安装。

## 用法

1. 正常建造制造台 / 熔炉 / 化工厂 / 基站 / 大型采矿机；
2. 手持物流配送器，**直接对准建筑本体**点击放置（预览会自动吸附到宿主顶面）；
3. 后续配置与官方配送器完全一致（筛选物品、玩家配送 / 仓储供需模式、补运输机）。

## 实现要点

- 建造时给没有 `storageId` 的宿主补一个**真实注册的虚拟仓储**（1 格、永远为空），
  使原版 `ApplyEntityInput` / `ConnectToDispenser` / 存档 Import 全部原样工作；
- 配送器真正的取放通过 Harmony Prefix 转译到装配器的 `produced[]`（产物）与 `served[]`（原料），
  输入缓冲上限与 `AssemblerComponent.UpdateNeeds()` 完全一致；大型采矿机走 `StationComponent.TakeItem`；
- 不修改 `DispenserComponent` 的字段与存档格式，也不 patch `InternalTick` / `OnRematchPairs` /
  `RefreshDispenserTraffic`，因此与 MultipleDelivery 共存；
- 虚拟仓储不存物品：卸载 MOD 只会留下一个空仓储，不复制、不吞物品。

## 配置（`BepInEx/config/star4wish.dsp.dispensereverywhere.cfg`）

| 键 | 默认 | 说明 |
|---|---|---|
| `[General] Enabled` | `true` | 总开关 |
| `[Placement] AllowAssembler` | `true` | 制造台族 / 熔炉族 / 化工厂 |
| `[Placement] AllowBattleBase` | `true` | 战场分析基站 |
| `[Placement] AllowBigMiner` | `true` | 大型采矿机 |
| `[Placement] ExtraTopOffset` | `0` | 放置高度微调（米） |
| `[Behavior] EnableSupply` | `true` | 允许从宿主取货 |
| `[Behavior] EnableRecipeGuess` | `true` | 智能猜测按宿主配方猜物品（需求=原料 / 供给=产物；检测到 MultipleDelivery 时一次写入 6 个筛选格） |
| `[Behavior] EnableHiddenProductDispenser` | `true` | 自动附加隐藏产物配送器（产物随配方自动外送，默认向其他配送器 + 仅向伊卡洛斯；多人联机暂不支持） |
| `[Compat] FixInspectWindow` | `true` | 修复放置配送器后左键打不开生产建筑窗口的问题 |
| `[Behavior] EnableDemand` | `true` | 允许向宿主投料 |
| `[Dev] EnableDevConsole` | `false` | 开发期命令台（正式游玩请保持关闭） |

## 已知限制

- 大型采矿机落点取塔顶，可用 `ExtraTopOffset` 微调。
- 已知：蓝图「仅基站 + 配送器」的组合已支持（v0.3.0），但极端重叠蓝图仍按原版规则处理。
- 液体建筑（精炼厂/对撞机）已由 v1.1.0 支持；分馏塔为独立分馏组件，不需要/不支持挂配送器。若你的存档来自更早版本，建议在游戏内新放一台配送器确认液体的取放链路。
- 隐藏产物配送器：仅支持单人；多人联机（Nebula 等）暂未适配，联机请关闭 `EnableHiddenProductDispenser`。
- 隐藏产物配送器使用真实实体实现：旧存档加载时会为已有实体配送器自动补建（实体数 +1/宿主，属正常现象）；隐藏实体不显示、不可点，仅参与物流。
- 真实鼠标「覆盖粘贴到已有建筑」分支在自动化验证中未复现（原版 cover/replace 由鼠标碰撞体状态驱动），如遇到问题欢迎反馈。

## 更新日志

见 [CHANGELOG.md](CHANGELOG.md)。
