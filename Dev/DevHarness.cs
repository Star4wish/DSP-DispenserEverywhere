using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DispenserEverywhere.Core;
using DSPCore;
using HarmonyLib;
using UnityEngine;

namespace DispenserEverywhere.Dev
{
    /// <summary>
    /// 开发期命令通道（无人值守调试用）：每秒轮询 devcmd.txt，按行执行，结果写日志 + devout.txt。
    ///
    /// 支持的常用命令（完整列表见 help）：
    ///   player / near [r] / find &lt;关键字&gt;
    ///   spawn &lt;itemId&gt; [dist] [recipeId]
    ///   recipe &lt;entityId&gt; &lt;recipeId&gt;
    ///   attach &lt;hostEntityId&gt; [dispenserItemId]
    ///   state &lt;entityId&gt;
    ///   picktest &lt;hostEntityId&gt; &lt;itemId&gt; &lt;count&gt;
    ///   inserttest &lt;hostEntityId&gt; &lt;itemId&gt; &lt;count&gt; [inc]
    ///   setproduced &lt;hostEntityId&gt; &lt;itemId&gt; &lt;count&gt;
    ///   setserved &lt;hostEntityId&gt; &lt;itemId&gt; &lt;count&gt;
    ///   del &lt;entityId&gt; / deliveron / hostkinds
    /// </summary>
    internal static class DevHarness
    {
        private const float PollIntervalSeconds = 1f;

        private static string _dir;
        private static string _cmdPath;
        private static string _outPath;
        private static float _nextPoll;
        private static string _lastSignature;
        private static BlueprintData _bpCopied;

        internal static void Init(ModContext mod)
        {
            try
            {
                _dir = ModConfig.DevDir.Value;
                if (string.IsNullOrEmpty(_dir))
                {
                    _dir = mod != null ? mod.RootPath : null;
                }
                if (string.IsNullOrEmpty(_dir)) return;

                Directory.CreateDirectory(_dir);
                _cmdPath = Path.Combine(_dir, "devcmd.txt");
                _outPath = Path.Combine(_dir, "devout.txt");
                if (!File.Exists(_cmdPath))
                {
                    File.WriteAllText(_cmdPath, "# DispenserEverywhere 开发命令（每秒轮询）\n");
                }
                Log.Info("[Dev] 命令通道就绪：" + _cmdPath);
            }
            catch (Exception ex)
            {
                Log.Warn("[Dev] 命令通道初始化失败：" + ex.Message);
            }
        }

        internal static void Shutdown()
        {
            _cmdPath = null;
        }

        internal static void Tick()
        {
            if (_cmdPath == null) return;
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + PollIntervalSeconds;

            string text;
            try
            {
                if (!File.Exists(_cmdPath)) return;
                using (var fs = new FileStream(_cmdPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(fs, Encoding.UTF8))
                {
                    text = reader.ReadToEnd();
                }
            }
            catch
            {
                return;
            }

            if (string.IsNullOrEmpty(text)) return;
            string signature = text.Length + "|" + text.GetHashCode();
            if (signature == _lastSignature) return;
            _lastSignature = signature;

            var sb = new StringBuilder();
            try
            {
                sb.AppendLine("== " + DateTime.Now.ToString("HH:mm:ss") + " 执行 devcmd ==");
                var lines = text.Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    string result;
                    try { result = Execute(line); }
                    catch (Exception ex) { result = "EXCEPTION: " + ex; }
                    sb.AppendLine("> " + line);
                    sb.AppendLine(result);
                    Log.Info("[Dev] > " + line);
                    Log.Info("[Dev] " + result.Replace("\n", "\n[Dev] "));
                }
            }
            finally
            {
                try { File.AppendAllText(_outPath, sb.ToString(), Encoding.UTF8); } catch { }
            }
        }

        private static PlanetFactory Factory(out PlanetData planet)
        {
            planet = GameMain.mainPlayer != null ? GameMain.mainPlayer.planetData : null;
            return planet != null ? planet.factory : null;
        }

        private static DispenserPlanetSystem Runtime(PlanetFactory factory)
        {
            return DispenserPlanetSystem.TryGet(factory, out var system) ? system : null;
        }

        private static string Execute(string line)
        {
            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            string cmd = parts[0].ToLowerInvariant();
            switch (cmd)
            {
                case "help": return Help();
                case "player": return CmdPlayer();
                case "near": return CmdNear(parts);
                case "find": return CmdFind(parts);
                case "spawn": return CmdSpawn(parts);
                case "recipe": return CmdRecipe(parts);
                case "hdisp": return CmdHiddenDispenser(parts);
                case "modelcfg": return CmdModelCfg(parts);
                case "tpto": return CmdTpTo(parts);
                case "savegame": return CmdSaveGame(parts);
                case "loadgame": return CmdLoadGame(parts);
                case "uirecipe": return CmdUiRecipe(parts);
                case "attach": return CmdAttach(parts);
                case "state": return CmdState(parts);
                case "picktest": return CmdPickTest(parts);
                case "inserttest": return CmdInsertTest(parts);
                case "setproduced": return CmdSetProduced(parts);
                case "setserved": return CmdSetServed(parts);
                case "del": return CmdDelete(parts);
                case "deliveron": return CmdDeliverOn();
                case "give": return CmdGive(parts);
                case "asmtypes": return CmdAsmTypes();
                case "simplace": return CmdSimPlace(parts);
                case "prefab": return CmdPrefab(parts);
                case "patched": return CmdPatched();
                case "raytest": return CmdRayTest(parts);
                case "setenergy": return CmdSetEnergy(parts);
                case "setcouriers": return CmdSetCouriers(parts);
                case "e2e": return CmdE2E(parts);
                case "e2echeck": return CmdE2ECheck();
                case "setstation": return CmdSetStation(parts);
                case "setmined": return CmdSetMined(parts);
                case "station": return CmdStation(parts);
                case "pbpair": return CmdPbPair(parts);
                case "linkfix": return CmdLinkFix(parts);
                case "bptest": return CmdBpTest(parts);
                case "stress": return CmdStress(parts);
                case "stresscheck": return CmdStressCheck();
                case "inspect": return CmdInspect(parts);
                case "guess": return CmdGuess(parts);
                case "guessbtn": return CmdGuessButton(parts);
                case "mdinfo": return CmdMdInfo(parts);
                case "recipes": return CmdRecipes(parts);
                case "recipeinfo": return CmdRecipeInfo(parts);
                case "bpcopy": return CmdBpCopy(parts);
                case "bppaste": return CmdBpPaste(parts);
                case "bpinfo": return _bpCopied == null ? "无已复制蓝图" : DescribeBlueprint(_bpCopied);
                case "bpstrip": return CmdBpStrip();
                case "hostkinds": return "Assembler 允许=" + ModConfig.AllowAssembler.Value
                                         + " BattleBase 允许=" + ModConfig.AllowBattleBase.Value
                                         + " BigMiner 允许=" + ModConfig.AllowBigMiner.Value
                                         + " Supply=" + ModConfig.EnableSupply.Value
                                         + " Demand=" + ModConfig.EnableDemand.Value;
                case "setdisp": return CmdSetDispenser(parts);
                case "disps": return CmdDispensers();
                case "refresh": return CmdRefresh();
                case "planetsys": return CmdPlanetSystem();
                case "techlist": return CmdTechList(parts);
                case "techinfo": return CmdTechInfo(parts);
                case "techstate": return CmdTechState(parts);
                case "techui": return CmdTechUi(parts);
                case "techqueue": return CmdTechQueue(parts);
                case "techhash": return CmdTechHash(parts);
                default: return "未知命令：" + cmd + "（输入 help 查看）";
            }
        }

        private static string Help()
        {
            return "player | near [r] | find <关键字> | spawn <itemId> [dist] [recipeId] | recipe <entity> <recipeId>\n"
                 + "attach <hostEntityId> [dispenser=2107] | state <entityId> | picktest <host> <item> <count>\n"
                 + "inserttest <host> <item> <count> [inc] | setproduced <host> <item> <count> | setserved <host> <item> <count>\n"
                 + "del <entityId> | deliveron | hostkinds | give <itemId> <count> | asmtypes\n"
                 + "setdisp <dispenserEntityId> <filter> <storageMode 0/1/2> [autoReplenish] | disps | refresh\n"
                 + "setenergy <dispenserEntityId> <amount> | setcouriers <dispenserEntityId> <count> | prefab <itemId> | patched | raytest <host>\n"
                 + "pbpair <hostItemId> [hd|dh] [dispenser=2107] ← 模拟蓝图粘贴的双预建造 + 建造顺序；linkfix <dispenserEntityId>\n"
                 + "bptest [normal|battle|asEntity] ← 蓝图补丁逻辑单测\n"
                 + "stress <hosts=6> [producedEach=100] [filterItem=1101] | stresscheck ← 多配送器压测\n"
                 + "inspect <objId>（模拟左键检视，报告窗口）| guess <dispenserEntityId> | guessbtn <dispenserEntityId>\n"
                 + "mdinfo [dispenserEntityId]（MultipleDelivery 桥接与 6 格筛选状态）\n"
                 + "recipes [type] [limit]（按配方类型列 id）| recipeinfo <recipeId>\n"
                 + "planetsys ← 查看当前星球的 DSPCore PlanetSystem 绑定/隐藏/队列状态\n"
                 + "e2e [produced]  ← 一键端到端（制造台供给 → 储物仓需求）；e2echeck 查看结果\n"
                 + "simplace <hostEntityId> [dispenser=2107]  ← 模拟鼠标放置（走 BuildTool_Addon 全流程，验证放置补丁）";
        }

        private static string CmdPlanetSystem()
        {
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂（可能还在主菜单或尚未进入游戏）";
            if (!DispenserPlanetSystem.TryGet(f, out var system)) return "DSPCore PlanetSystem 尚未挂载到当前工厂";
            return "planet=" + planet.id + " factoryIndex=" + f.index
                 + " bindings=" + system.BindingCount + " hidden=" + system.HiddenCount
                 + " pendingEnsure=" + system.PendingEnsureCount + " pendingSync=" + system.PendingSyncCount
                 + " importing=" + system.IsImporting + " busy=" + system.IsBusy
                 + " linkerMappings=" + system.Linker.MappingCount;
        }

        // ───────────────────────── 科技诊断（只读） ─────────────────────────

        private static string CmdTechList(string[] parts)
        {
            int pageFilter = parts.Length > 1 ? int.Parse(parts[1]) : -1;
            var sb = new StringBuilder();
            var arr = LDB.techs != null ? LDB.techs.dataArray : null;
            if (arr == null) return "LDB.techs 未加载";
            sb.AppendLine("tech count=" + arr.Length);
            for (int i = 0; i < arr.Length; i++)
            {
                var t = arr[i];
                if (t == null) { sb.AppendLine("[" + i + "] null"); continue; }
                if (pageFilter >= 0 && t.page != pageFilter) continue;
                sb.AppendLine("[" + i + "] id=" + t.ID + " page=" + t.page + " lv=" + t.Level + "/" + t.MaxLevel
                    + " pos=" + t.Position.ToString("F1") + " pub=" + t.Published + " lab=" + t.IsLabTech
                    + " name=" + t.Name + " nameTr=" + t.name
                    + " items=" + JoinInts(t.Items) + " pts=" + JoinInts(t.ItemPoints) + " hash=" + t.HashNeeded
                    + " fn=" + JoinInts(t.UnlockFunctions) + " val=" + JoinDoubles(t.UnlockValues)
                    + " pre=" + JoinInts(t.PreTechs) + " imp=" + JoinInts(t.PreTechsImplicit)
                    + " recipes=" + JoinInts(t.UnlockRecipes) + " icon=" + t.IconPath + " tag=" + t.IconTag);
            }
            return sb.ToString();
        }

        private static string CmdTechInfo(string[] parts)
        {
            if (parts.Length < 2) return "用法：techinfo <techId>";
            int id = int.Parse(parts[1]);
            var t = LDB.techs.Select(id);
            if (t == null) return "科技不存在：" + id;
            var state = GameMain.history != null && GameMain.history.techStates.ContainsKey(id)
                ? GameMain.history.techStates[id] : default(TechState);
            var sb = new StringBuilder();
            sb.AppendLine("id=" + t.ID + " name=" + t.Name + " nameTr=" + t.name + " sid=" + t.SID + " sidTr=" + t.sid);
            sb.AppendLine("desc=" + t.Desc);
            sb.AppendLine("descTr=" + t.description);
            sb.AppendLine("conclusion=" + t.Conclusion);
            sb.AppendLine("pub=" + t.Published + " lab=" + t.IsLabTech + " hidden=" + t.IsHiddenTech + " obsolete=" + t.IsObsolete + " page=" + t.page);
            sb.AppendLine("level=" + t.Level + " max=" + t.MaxLevel + " coef=" + t.LevelCoef1 + "," + t.LevelCoef2 + " hash=" + t.HashNeeded);
            sb.AppendLine("position=" + t.Position.ToString("F3") + " iconPath=" + t.IconPath + " iconTag=" + t.IconTag
                + " iconTagString=" + t.iconTagString + " iconNameTagString=" + t.iconNameTagString);
            var sprite = t.iconSprite;
            sb.AppendLine("iconSprite=" + (sprite != null ? sprite.name + " rect=" + sprite.rect.ToString() : "null"));
            sb.AppendLine("items=" + JoinInts(t.Items) + " points=" + JoinInts(t.ItemPoints));
            sb.AppendLine("pre=" + JoinInts(t.PreTechs) + " implicit=" + JoinInts(t.PreTechsImplicit) + " preMax=" + t.PreTechsMax
                + " preItem=" + JoinInts(t.PreItem));
            sb.AppendLine("unlockRecipes=" + JoinInts(t.UnlockRecipes) + " addItems=" + JoinInts(t.AddItems) + " addCounts=" + JoinInts(t.AddItemCounts));
            sb.AppendLine("functions=" + JoinInts(t.UnlockFunctions) + " values=" + JoinDoubles(t.UnlockValues));
            sb.AppendLine("propertyOverrideItems=" + JoinInts(t.PropertyOverrideItems) + " counts=" + JoinInts(t.PropertyItemCounts));
            sb.AppendLine("unlockText=" + t.UnlockFunctionText(new StringBuilder()).Replace("\r\n", " | ").Replace("\n", " | "));
            sb.AppendLine("preTechArray=" + ArrayIds(t.preTechArray) + " postTechArray=" + ArrayIds(t.postTechArray)
                + " itemArray=" + ArrayIds(t.itemArray) + " unlockRecipeArray=" + ArrayIds(t.unlockRecipeArray));
            sb.AppendLine("state: unlocked=" + state.unlocked + " cur=" + state.curLevel + "/" + state.maxLevel
                + " hash=" + state.hashUploaded + "/" + state.hashNeeded + " uPointPerHash=" + state.uPointPerHash);
            return sb.ToString();
        }

        private static string CmdTechState(string[] parts)
        {
            var h = GameMain.history;
            if (h == null) return "无 history";
            var sb = new StringBuilder();
            sb.AppendLine("history diff=" + (h != null) + " techStates=" + (h.techStates != null ? h.techStates.Count : -1)
                + " currentTech=" + h.currentTech + " techQueue=" + JoinInts(h.techQueue));
            sb.AppendLine("logisticCourierSpeed=" + h.logisticCourierSpeed.ToString("R")
                + " scale=" + h.logisticCourierSpeedScale.ToString("R")
                + " modified=" + h.logisticCourierSpeedModified.ToString("R")
                + " carries=" + h.logisticCourierCarries + " maxAngle=" + h.dispenserDeliveryMaxAngle);
            if (parts.Length > 1)
            {
                int id = int.Parse(parts[1]);
                sb.AppendLine("tech " + id + ": " + CmdTechInfo(parts).Replace("\n", "\n  "));
            }
            return sb.ToString();
        }

        private static string CmdTechUi(string[] parts)
        {
            var ui = UIRoot.instance != null ? UIRoot.instance.uiGame : null;
            if (ui == null || ui.techTree == null) return "UIGame/techTree 未就绪";
            var tree = ui.techTree;
            if (!tree.active) ui.OpenTechTree();
            int id = parts.Length > 1 ? int.Parse(parts[1]) : FlightControlTech.RegisteredId;
            if (id > 2000) tree.SelectTech(id);
            var sb = new StringBuilder();
            sb.AppendLine("active=" + tree.active + " page=" + tree.page + " nodes=" + tree.nodes.Count
                + " selected=" + (tree.selected != null ? tree.selected.techProto.ID.ToString() : "null")
                + " graph1=" + tree.graphGroup1.anchoredPosition.ToString("F1"));
            if (id > 0 && tree.nodes.TryGetValue(id, out var node))
            {
                var icon = node.techIcon != null ? node.techIcon.sprite : null;
                sb.AppendLine("node id=" + node.techProto.ID + " title=" + node.titleText.text + " title2=" + node.titleText2.text
                    + " desc=" + node.techDescText.text.Replace("\n", " | ")
                    + " unlock=" + node.unlockText.text + " icon=" + (icon != null ? icon.name : "null")
                    + " panelPos=" + node.panelRect.anchoredPosition.ToString("F1"));
            }
            else
            {
                sb.AppendLine("node " + id + " NOT FOUND in tree.nodes");
            }
            return sb.ToString();
        }

        private static string CmdTechQueue(string[] parts)
        {
            var h = GameMain.history;
            if (h == null) return "无 history";
            int id = parts.Length > 1 ? int.Parse(parts[1]) : FlightControlTech.RegisteredId;
            bool can = h.CanEnqueueTech(id);
            bool pre = h.PreTechUnlocked(id);
            if (can) h.EnqueueTech(id);
            return "tech=" + id + " registered=" + (LDB.techs.Select(id) != null) + " preUnlocked=" + pre
                + " canEnqueue=" + can + " currentTech=" + h.currentTech + " techQueue=" + JoinInts(h.techQueue)
                + " state=" + DescribeTechState(h, id);
        }

        private static string CmdTechHash(string[] parts)
        {
            var h = GameMain.history;
            if (h == null) return "无 history";
            long amount = parts.Length > 1 ? long.Parse(parts[1]) : 0;
            int id = h.currentTech;
            if (amount > 0) h.AddTechHash(amount);
            return "currentTech=" + id + " added=" + amount + " nowCurrent=" + h.currentTech
                + " state=" + DescribeTechState(h, id)
                + " courierSpeed=" + h.logisticCourierSpeedModified.ToString("R")
                + " scale=" + h.logisticCourierSpeedScale.ToString("R");
        }

        private static string DescribeTechState(GameHistoryData h, int id)
        {
            if (!h.techStates.TryGetValue(id, out var s)) return "missing";
            return "unlocked=" + s.unlocked + " cur=" + s.curLevel + "/" + s.maxLevel + " hash=" + s.hashUploaded + "/" + s.hashNeeded;
        }

        private static string JoinDoubles(double[] a)
        {
            if (a == null) return "null";
            var parts = new string[a.Length];
            for (int i = 0; i < a.Length; i++) parts[i] = a[i].ToString("R");
            return string.Join(",", parts);
        }

        private static string ArrayIds<T>(T[] a) where T : Proto
        {
            if (a == null) return "null";
            var parts = new string[a.Length];
            for (int i = 0; i < a.Length; i++) parts[i] = a[i] != null ? a[i].ID.ToString() : "null";
            return "[" + string.Join(",", parts) + "]";
        }

        private static string CmdPlayer()
        {
            var p = GameMain.mainPlayer;
            if (p == null) return "无玩家";
            PlanetData planet;
            var f = Factory(out planet);
            return "player pos=" + p.position.ToString("F2") + " forward=" + p.forward.ToString("F2")
                 + " planet=" + (planet != null ? planet.id : -1)
                 + " radius=" + (planet != null ? planet.realRadius : 0f).ToString("F2")
                 + " factory=" + (f != null);
        }

        private static string CmdNear(string[] parts)
        {
            float r = 30f;
            if (parts.Length > 1) float.TryParse(parts[1], out r);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            var p = GameMain.mainPlayer.position.normalized;
            var sb = new StringBuilder();
            int n = 0;
            var pool = f.entityPool;
            for (int i = 1; i < f.entityCursor && i < pool.Length; i++)
            {
                if (pool[i].id != i) continue;
                float d = Vector3.Distance(pool[i].pos, GameMain.mainPlayer.position);
                if (d > r) continue;
                if (n++ >= 60) { sb.AppendLine("..."); break; }
                sb.AppendLine("  e" + i + " proto=" + pool[i].protoId + " d=" + d.ToString("F1")
                              + " storage=" + pool[i].storageId + " asm=" + pool[i].assemblerId
                              + " miner=" + pool[i].minerId + " station=" + pool[i].stationId
                              + " disp=" + pool[i].dispenserId + " bb=" + pool[i].battleBaseId
                              + " kind=" + HostKinds.Classify(f, i));
            }
            return "near r=" + r + " count=" + n + "\n" + sb;
        }

        private static string CmdFind(string[] parts)
        {
            if (parts.Length < 2) return "用法：find <关键字>";
            string kw = parts[1];
            var sb = new StringBuilder();
            int n = 0;
            foreach (var proto in LDB.items.dataArray)
            {
                if (proto == null) continue;
                string name = proto.name ?? proto.Name;
                if (string.IsNullOrEmpty(name) || name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (n++ >= 40) { sb.AppendLine("..."); break; }
                sb.AppendLine("  " + proto.ID + " " + name + " isEntity=" + proto.IsEntity + " canBuild=" + proto.CanBuild);
            }
            return "find '" + kw + "' 命中 " + n + "\n" + sb;
        }

        private static string CmdSpawn(string[] parts)
        {
            if (parts.Length < 2) return "用法：spawn <itemId> [dist] [recipeId]";
            int itemId = int.Parse(parts[1]);
            float dist = 14f;
            if (parts.Length > 2) float.TryParse(parts[2], out dist);
            int recipeId = parts.Length > 3 ? int.Parse(parts[3]) : 0;

            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            var item = LDB.items.Select(itemId);
            if (item == null) return "未知物品 " + itemId;

            var p = GameMain.mainPlayer.position;
            var up = p.normalized;
            var fwd = Vector3.ProjectOnPlane(GameMain.mainPlayer.forward, up).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.Cross(up, Vector3.right).normalized;
            var spot = (p + fwd * dist).normalized * (planet.realRadius + 0.2f);
            var rot = Quaternion.LookRotation(fwd, up);

            var ed = default(EntityData);
            ed.protoId = (short)itemId;
            ed.modelIndex = (short)item.ModelIndex;
            ed.pos = spot;
            ed.rot = rot;
            ed.alt = spot.magnitude;
            ed.localized = true;

            int eid = f.AddEntityDataWithComponents(ed, 0);
            if (eid <= 0) return "生成失败";
            var e = f.entityPool[eid];
            if (recipeId > 0 && e.assemblerId > 0)
            {
                f.factorySystem.assemblerPool[e.assemblerId].SetRecipe(recipeId, f.entitySignPool);
            }
            return "已生成 entity=" + eid + " proto=" + itemId + " pos=" + spot.ToString("F2")
                 + " asm=" + e.assemblerId + " storage=" + e.storageId + " recipe=" + recipeId;
        }

        private static string CmdRecipe(string[] parts)
        {
            if (parts.Length < 3) return "用法：recipe <entityId> <recipeId>";
            int eid = int.Parse(parts[1]);
            int recipeId = int.Parse(parts[2]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (eid <= 0 || eid >= f.entityPool.Length) return "实体非法";
            int asmId = f.entityPool[eid].assemblerId;
            if (asmId <= 0) return "实体 " + eid + " 不是装配器";
            f.factorySystem.assemblerPool[asmId].SetRecipe(recipeId, f.entitySignPool);
            try
            {
                var runtime = Runtime(f);
                if (runtime != null) { runtime.OnRecipeChanged(f, eid); runtime.ForceSync(f, eid); }
            }
            catch { }
            return "实体 " + eid + " 装配器 " + asmId + " 配方设为 " + recipeId;
        }

        private static string CmdUiRecipe(string[] parts)
        {
            if (parts.Length < 3) return "用法：uirecipe <hostEntityId> <recipeId>";
            int host = int.Parse(parts[1]);
            int recipeId = int.Parse(parts[2]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (host <= 0 || host >= f.entityPool.Length || f.entityPool[host].id != host) return "实体非法";
            int asmId = f.entityPool[host].assemblerId;
            if (asmId <= 0) return "不是装配器";
            var window = UIRoot.instance != null && UIRoot.instance.uiGame != null ? UIRoot.instance.uiGame.assemblerWindow : null;
            if (window == null) return "找不到装配器窗口";
            var recipe = LDB.recipes.Select(recipeId);
            var method = AccessTools.Method(typeof(UIAssemblerWindow), "OnRecipePickerReturn");
            if (method == null) return "找不到 OnRecipePickerReturn";
            bool wasActive = window.active;
            try
            {
                window.factory = f;
                window.factorySystem = f.factorySystem;
                window.assemblerId = asmId;
                if (!wasActive) window._Open();
                method.Invoke(window, new object[] { recipe });
            }
            catch (Exception ex)
            {
                return "uirecipe 异常：" + ex;
            }
            finally
            {
                if (!wasActive) window._Close();
            }
            StartSyncForHost(f, host);
            var runtime = Runtime(f);
            return "已通过真实 UI 回调设置配方 " + recipeId + "\n" + (runtime != null ? runtime.DebugInfo(f, host) : "星球系统未就绪");
        }

        private static void StartSyncForHost(PlanetFactory f, int host)
        {
            try
            {
                var runtime = Runtime(f);
                if (runtime != null)
                {
                    runtime.OnRecipeChanged(f, host);
                    runtime.ForceSync(f, host);
                }
            }
            catch { }
        }

        private static string CmdSaveGame(string[] parts)
        {
            if (parts.Length < 2) return "用法：savegame <name>";
            try
            {
                bool ok = GameSave.SaveCurrentGame(parts[1]);
                return "SaveCurrentGame(" + parts[1] + ") => " + ok;
            }
            catch (Exception ex)
            {
                return "savegame 异常：" + ex;
            }
        }

        private static string CmdLoadGame(string[] parts)
        {
            if (parts.Length < 2) return "用法：loadgame <name>";
            try
            {
                bool ok = GameSave.LoadCurrentGame(parts[1]);
                return "LoadCurrentGame(" + parts[1] + ") => " + ok;
            }
            catch (Exception ex)
            {
                return "loadgame 异常：" + ex;
            }
        }

        private static string CmdTpTo(string[] parts)
        {
            if (parts.Length < 2) return "用法：tpto <entityId> [distance=12]";
            int id = int.Parse(parts[1]);
            float dist = parts.Length > 2 ? float.Parse(parts[2]) : 12f;
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (id <= 0 || id >= f.entityPool.Length || f.entityPool[id].id != id) return "实体非法";
            var e = f.entityPool[id];
            var up = e.pos.normalized;
            var right = Vector3.Cross(up, Vector3.right).normalized;
            if (right.sqrMagnitude < 0.01f) right = Vector3.Cross(up, Vector3.forward).normalized;
            var pos = e.pos + up * dist + right * (dist * 0.35f);
            var player = GameMain.mainPlayer;
            try
            {
                player.transform.position = pos;
                player.transform.rotation = Quaternion.LookRotation((e.pos - pos).normalized, up);
            }
            catch (Exception ex)
            {
                return "tpto 异常：" + ex;
            }
            return "player 移动到 " + pos.ToString("F2") + "，看向 entity " + id;
        }

        private static string CmdModelCfg(string[] parts)
        {
            if (parts.Length < 2) return "用法：modelcfg <protoId> <heightDelta> <yawDelta> [localX localY localZ] | modelcfg list | modelcfg reset";
            string sub = parts[1].ToLowerInvariant();
            if (sub == "list") return HostKinds.DumpPlacementOverrides();
            if (sub == "reset")
            {
                HostKinds.ResetPlacementOverrides();
                return "已恢复内置覆盖\n" + HostKinds.DumpPlacementOverrides();
            }
            if (parts.Length < 4) return "用法：modelcfg <protoId> <heightDelta> <yawDelta> [localX localY localZ]";
            int proto = int.Parse(parts[1]);
            float h = float.Parse(parts[2]);
            float yaw = float.Parse(parts[3]);
            Vector3 off = Vector3.zero;
            if (parts.Length >= 7)
            {
                off = new Vector3(float.Parse(parts[4]), float.Parse(parts[5]), float.Parse(parts[6]));
            }
            HostKinds.SetPlacementOverride(proto, h, yaw, off);
            return "已设置\n" + HostKinds.DumpPlacementOverrides();
        }

        private static string CmdHiddenDispenser(string[] parts)
        {
            string sub = parts.Length > 1 ? parts[1].ToLowerInvariant() : "info";
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            var runtime = Runtime(f);
            if (runtime == null) return "该星球的 DSPCore 星球系统尚未就绪";
            if (sub == "all") return runtime.DumpAll(f);
            if (parts.Length < 3) return "用法：hdisp info|add|remove|sync <hostEntityId> | hdisp all";
            if (!int.TryParse(parts[2], out int host)) return "宿主实体非法";
            switch (sub)
            {
                case "info":
                    return runtime.DebugInfo(f, host);
                case "add":
                {
                    int eid = runtime.ForceEnsure(f, host);
                    return eid > 0
                        ? ("已确保隐藏配送器 entity=" + eid + "\n" + runtime.DebugInfo(f, host))
                        : ("未能创建/找到隐藏配送器（宿主需为装配器族且已有实体配送器）\n" + runtime.DebugInfo(f, host));
                }
                case "sync":
                {
                    int eid = runtime.ForceSync(f, host);
                    return eid > 0
                        ? ("已同步\n" + runtime.DebugInfo(f, host))
                        : "该宿主没有隐藏配送器（已排队补建，下一帧处理）";
                }
                case "remove":
                    return runtime.RemoveForHost(f, host) ? "已删除该宿主的隐藏配送器" : "该宿主没有隐藏配送器";
                default:
                    return "未知子命令：" + sub;
            }
        }

        private static string CmdAttach(string[] parts)
        {
            if (parts.Length < 2) return "用法：attach <hostEntityId> [dispenserItemId=2107]";
            int host = int.Parse(parts[1]);
            int itemId = parts.Length > 2 ? int.Parse(parts[2]) : 2107;

            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (host <= 0 || host >= f.entityPool.Length || f.entityPool[host].id != host) return "宿主非法";

            var item = LDB.items.Select(itemId);
            if (item == null) return "未知配送器物品 " + itemId;

            var kind = HostKinds.Classify(f, host);
            var placement = HostKinds.GetPlacement(f, host, ModConfig.ExtraTopOffset.Value);
            var top = placement.Position;
            var rot = placement.Rotation;

            var pb = default(PrebuildData);
            pb.protoId = (short)itemId;
            pb.modelIndex = (short)item.ModelIndex;
            pb.pos = top;
            pb.rot = rot;
            pb.InitParametersArray(0);

            int pbId = f.AddPrebuildDataWithComponents(pb);
            if (pbId <= 0) return "预建造失败";
            f.WriteObjectConn(-pbId, 0, isOutput: false, host, 13);
            f.BuildFinally(GameMain.mainPlayer, pbId, autoRefresh: true, flattenTerrain: false);

            int found = 0;
            for (int i = 1; i < f.entityCursor && i < f.entityPool.Length; i++)
            {
                if (f.entityPool[i].id != i || f.entityPool[i].protoId != itemId) continue;
                if ((f.entityPool[i].pos - top).sqrMagnitude > 0.05f) continue;
                found = i;
                break;
            }
            if (found == 0) return "已建预建造 " + pbId + "，但没找到生成的配送器实体";
            var d = f.transport.dispenserPool[f.entityPool[found].dispenserId];
            return "已挂载 dispenser entity=" + found + " dispenserId=" + (d != null ? d.id : 0)
                 + " host=" + host + " kind=" + kind + " hostStorage=" + f.entityPool[host].storageId
                 + " dispenser.storage=" + (d != null && d.storage != null ? d.storage.id.ToString() : "null")
                 + " storage.entity=" + (d != null && d.storage != null ? d.storage.entityId.ToString() : "-");
        }

        private static string CmdState(string[] parts)
        {
            if (parts.Length < 2) return "用法：state <entityId>";
            int eid = int.Parse(parts[1]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (eid <= 0 || eid >= f.entityPool.Length) return "实体非法";
            var e = f.entityPool[eid];
            if (e.id != eid) return "实体 " + eid + " 不存在";

            var sb = new StringBuilder();
            sb.AppendLine("entity " + eid + " proto=" + e.protoId + " model=" + e.modelIndex
                          + " pos=" + e.pos.ToString("F2") + " rot=" + e.rot.eulerAngles.ToString("F1"));
            sb.AppendLine("  ids: storage=" + e.storageId + " assembler=" + e.assemblerId + " miner=" + e.minerId
                          + " station=" + e.stationId + " dispenser=" + e.dispenserId + " battleBase=" + e.battleBaseId
                          + " tank=" + e.tankId + " pc=" + e.powerConId);
            sb.AppendLine("  hostKind=" + HostKinds.Classify(f, eid));

            if (e.storageId > 0 && f.factoryStorage?.storagePool != null && e.storageId < f.factoryStorage.storagePool.Length)
            {
                var sc = f.factoryStorage.storagePool[e.storageId];
                if (sc != null)
                {
                    sb.AppendLine("  storage id=" + sc.id + " entity=" + sc.entityId + " size=" + sc.size
                                  + " bottom=" + sc.bottom + " top=" + sc.top
                                  + " bottomStorage=" + (sc.bottomStorage != null ? sc.bottomStorage.id.ToString() : "null")
                                  + " topStorage=" + (sc.topStorage != null ? sc.topStorage.id.ToString() : "null"));
                    for (int i = 0; i < sc.size; i++)
                    {
                        sb.AppendLine("    grid[" + i + "] item=" + sc.grids[i].itemId + " count=" + sc.grids[i].count
                                      + " stack=" + sc.grids[i].stackSize);
                    }
                }
            }

            if (e.assemblerId > 0 && f.factorySystem?.assemblerPool != null)
            {
                var asm = f.factorySystem.assemblerPool[e.assemblerId];
                sb.AppendLine("  assembler id=" + asm.id + " recipe=" + asm.recipeId + " type=" + asm.recipeType
                              + " speed=" + asm.speed + " speedOverride=" + asm.speedOverride
                              + " time=" + asm.time + " bufferMul=" + HostInventory.InputBufferMultiplier(asm));
                if (asm.recipeExecuteData != null)
                {
                    sb.AppendLine("    requires=" + JoinInts(asm.recipeExecuteData.requires)
                                  + " counts=" + JoinInts(asm.recipeExecuteData.requireCounts));
                    sb.AppendLine("    products=" + JoinInts(asm.recipeExecuteData.products)
                                  + " counts=" + JoinInts(asm.recipeExecuteData.productCounts));
                }
                sb.AppendLine("    served=" + JoinInts(asm.served) + " incServed=" + JoinInts(asm.incServed)
                              + " produced=" + JoinInts(asm.produced));
            }

            if (e.dispenserId > 0 && f.transport?.dispenserPool != null)
            {
                var d = f.transport.dispenserPool[e.dispenserId];
                if (d != null)
                {
                    sb.AppendLine("  dispenser id=" + d.id + " storageId=" + d.storageId
                                  + " storage=" + (d.storage != null ? d.storage.id.ToString() : "null")
                                  + " storageEntity=" + (d.storage != null ? d.storage.entityId.ToString() : "-")
                                  + " filter=" + d.filter + " energy=" + d.energy + "/" + d.energyMax
                                  + " playerMode=" + d.playerMode + " storageMode=" + d.storageMode
                                  + " idleCourier=" + d.idleCourierCount + " workCourier=" + d.workCourierCount
                                  + " autoReplenish=" + d.courierAutoReplenish
                                  + " pairCount=" + d.pairCount + " playerPairCount=" + d.playerPairCount
                                  + " holdup=" + d.holdupItemCount
                                  + " playerOrdered=" + d.playerOrdered + " storageOrdered=" + d.storageOrdered);
                }
            }
            return sb.ToString();
        }

        private static string JoinInts(int[] arr)
        {
            if (arr == null) return "null";
            var sb = new StringBuilder("[");
            for (int i = 0; i < arr.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(arr[i]);
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string CmdPickTest(string[] parts)
        {
            if (parts.Length < 4) return "用法：picktest <host> <itemId> <count>";
            int host = int.Parse(parts[1]);
            int itemId = int.Parse(parts[2]);
            int count = int.Parse(parts[3]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            int taken = f.PickFromStorage(host, itemId, count, out int inc);
            return "PickFromStorage(host=" + host + ", item=" + itemId + ", want=" + count + ") -> " + taken
                 + " inc=" + inc + " hostKind=" + HostKinds.Classify(f, host)
                 + " hostStorage=" + f.entityPool[host].storageId;
        }

        private static string CmdInsertTest(string[] parts)
        {
            if (parts.Length < 4) return "用法：inserttest <host> <itemId> <count> [inc]";
            int host = int.Parse(parts[1]);
            int itemId = int.Parse(parts[2]);
            int count = int.Parse(parts[3]);
            int inc = parts.Length > 4 ? int.Parse(parts[4]) : 0;
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            int inserted = f.InsertIntoStorage(host, itemId, count, inc, out int remainInc, useBan: false);
            return "InsertIntoStorage(host=" + host + ", item=" + itemId + ", want=" + count + ") -> " + inserted
                 + " remainInc=" + remainInc + " hostKind=" + HostKinds.Classify(f, host)
                 + " hostStorage=" + f.entityPool[host].storageId;
        }

        private static string CmdSetProduced(string[] parts)
        {
            if (parts.Length < 4) return "用法：setproduced <host> <itemId> <count>";
            int host = int.Parse(parts[1]);
            int itemId = int.Parse(parts[2]);
            int count = int.Parse(parts[3]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            int asmId = f.entityPool[host].assemblerId;
            if (asmId <= 0) return "不是装配器";
            var asm = f.factorySystem.assemblerPool[asmId];
            if (asm.recipeExecuteData == null) return "装配器没有配方";
            var products = asm.recipeExecuteData.products;
            for (int i = 0; i < products.Length && i < asm.produced.Length; i++)
            {
                if (products[i] != itemId) continue;
                asm.produced[i] = count;
                f.factorySystem.assemblerPool[asmId] = asm;
                return "装配器 " + asmId + " produced[" + i + "] = " + count;
            }
            return "配方产物里没有 " + itemId;
        }

        private static string CmdSetServed(string[] parts)
        {
            if (parts.Length < 4) return "用法：setserved <host> <itemId> <count>";
            int host = int.Parse(parts[1]);
            int itemId = int.Parse(parts[2]);
            int count = int.Parse(parts[3]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            int asmId = f.entityPool[host].assemblerId;
            if (asmId <= 0) return "不是装配器";
            var asm = f.factorySystem.assemblerPool[asmId];
            if (asm.recipeExecuteData == null) return "装配器没有配方";
            var requires = asm.recipeExecuteData.requires;
            for (int i = 0; i < requires.Length && i < asm.served.Length; i++)
            {
                if (requires[i] != itemId) continue;
                asm.served[i] = count;
                f.factorySystem.assemblerPool[asmId] = asm;
                return "装配器 " + asmId + " served[" + i + "] = " + count;
            }
            return "配方原料里没有 " + itemId;
        }

        private static string CmdDelete(string[] parts)
        {
            if (parts.Length < 2) return "用法：del <entityId>";
            int eid = int.Parse(parts[1]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            f.RemoveEntityWithComponents(eid, returnItems: true);
            return "已删除 entity " + eid + "（当前实体游标 " + f.entityCursor + "）";
        }

        private static string CmdGive(string[] parts)
        {
            if (parts.Length < 3) return "用法：give <itemId> <count>";
            int itemId = int.Parse(parts[1]);
            int count = int.Parse(parts[2]);
            var p = GameMain.mainPlayer;
            if (p?.package == null) return "无背包";
            int added = p.package.AddItemStacked(itemId, count, 0, out int remainInc);
            return "give item=" + itemId + " count=" + count + " added=" + added + " remainInc=" + remainInc;
        }

        private static string CmdAsmTypes()
        {
            var sb = new StringBuilder();
            sb.AppendLine("装配器族 / 采集 / 基站 预制体类型（运行期实测）：");
            foreach (var proto in LDB.items.dataArray)
            {
                if (proto == null) continue;
                var desc = proto.prefabDesc;
                if (desc == null) continue;
                if (!desc.isAssembler && !desc.isBattleBase && !desc.isVeinCollector && !(desc.isStation && desc.minerType != EMinerType.None)) continue;
                sb.AppendLine("  " + proto.ID + " " + proto.name
                              + " isAssembler=" + desc.isAssembler
                              + " recipeType=" + desc.assemblerRecipeType + "(" + (byte)desc.assemblerRecipeType + ")"
                              + " isStorage=" + desc.isStorage
                              + " isBattleBase=" + desc.isBattleBase
                              + " isVeinCollector=" + desc.isVeinCollector
                              + " isDispenser=" + desc.isDispenser);
            }
            return sb.ToString();
        }

        private static string CmdPatched()
        {
            var sb = new StringBuilder();
            AppendPatches(sb, typeof(BuildTool_Addon), "UpdateRaycast");
            AppendPatches(sb, typeof(BuildTool_Addon), "DeterminePreviews");
            AppendPatches(sb, typeof(BuildTool_Addon), "CheckBuildConditions");
            AppendPatches(sb, typeof(PlanetFactory), "PickFromStorage");
            AppendPatches(sb, typeof(PlanetFactory), "InsertIntoStorage");
            AppendPatches(sb, typeof(DispenserComponent), "PickFromStoragePrecalc");
            AppendPatches(sb, typeof(DispenserComponent), "InsertIntoStoragePrecalc");
            AppendPatches(sb, typeof(PlanetTransport), "NewDispenserComponent");
            AppendPatches(sb, typeof(PlanetTransport), "ConnectToDispenser");
            AppendPatches(sb, typeof(PlanetFactory), "AddEntityDataWithComponents");
            AppendPatches(sb, typeof(PlanetFactory), "AddPrebuildDataWithComponents");
            AppendPatches(sb, typeof(BuildTool_BlueprintPaste), "CheckBuildConditions");
            AppendPatches(sb, typeof(BuildTool_BlueprintPaste), "CreatePrebuilds");
            AppendPatches(sb, typeof(UIGame), "OnPlayerInspecteeChange");
            AppendPatches(sb, typeof(DispenserComponent), "GuessFilter");
            AppendPatches(sb, typeof(UIDispenserWindow), "OnGuessFilterButtonClick");
            AppendPatches(sb, typeof(UIControlPanelDispenserInspector), "OnGuessFilterButtonClick");
            return sb.ToString();
        }

        private static void AppendPatches(StringBuilder sb, Type type, string methodName)
        {
            var method = AccessTools.Method(type, methodName);
            if (method == null)
            {
                sb.AppendLine("  " + type.Name + "." + methodName + " => 方法未找到");
                return;
            }
            var info = Harmony.GetPatchInfo(method);
            if (info == null)
            {
                sb.AppendLine("  " + type.Name + "." + methodName + " => 无 Harmony 补丁");
                return;
            }
            sb.AppendLine("  " + type.Name + "." + methodName + " => prefix=" + info.Prefixes.Count
                          + " postfix=" + info.Postfixes.Count + " transpiler=" + info.Transpilers.Count);
        }

        private static string CmdRayTest(string[] parts)
        {
            if (parts.Length < 2) return "用法：raytest <hostEntityId>";
            int host = int.Parse(parts[1]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (host <= 0 || host >= f.entityPool.Length || f.entityPool[host].id != host) return "宿主非法";
            var player = GameMain.mainPlayer;
            var tool = player?.controller?.actionBuild?.addonTool;
            if (tool == null) return "addonTool 未就绪";

            var e = f.entityPool[host];
            var up = e.pos.normalized;
            var ray = new Ray(e.pos + up * 8f, -up);
            player.controller.cmd.target = e.pos;
            try { f.planet.physics.UpdateCollidersForCursor(); } catch { }
            tool.mouseRay = ray;
            int found = HostKinds.FindTargetEntity(tool);

            // 独立诊断：看这条射线到底命中了哪些层
            var sb = new StringBuilder();
            sb.AppendLine("ray origin=" + ray.origin.ToString("F2") + " dir=" + ray.direction.ToString("F2")
                          + " => FindTargetEntity=" + found + " (host=" + host + ")");
            int all = Physics.RaycastNonAlloc(ray, RayHits, 800f, ~0, QueryTriggerInteraction.Collide);
            sb.AppendLine("  RaycastAll 命中 " + all + " 个：");
            for (int i = 0; i < all && i < RayHits.Length; i++)
            {
                var hit = RayHits[i];
                bool hasData = planet.physics.GetColliderData(hit.collider, out var cd);
                sb.AppendLine("    layer=" + hit.collider.gameObject.layer + " name=" + hit.collider.name
                              + " d=" + hit.distance.ToString("F2") + " isTrigger=" + hit.collider.isTrigger
                              + " hasData=" + hasData
                              + (hasData ? (" objType=" + cd.objType + " objId=" + cd.objId + " isForBuild=" + cd.isForBuild) : ""));
            }
            return sb.ToString();
        }

        private static readonly RaycastHit[] RayHits = new RaycastHit[64];

        private static int _e2eHost;
        private static int _e2eStore;
        private static int _e2eD1;
        private static int _e2eD2;

        private static string CmdSetEnergy(string[] parts)
        {
            if (parts.Length < 3) return "用法：setenergy <dispenserEntityId> <amount>";
            int eid = int.Parse(parts[1]);
            long amount = long.Parse(parts[2]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (eid <= 0 || eid >= f.entityPool.Length) return "实体非法";
            int dispId = f.entityPool[eid].dispenserId;
            if (dispId <= 0) return "不是配送器";
            var d = f.transport.dispenserPool[dispId];
            d.energy = amount;
            return "配送器 " + dispId + " energy=" + d.energy + "/" + d.energyMax;
        }

        private static string CmdSetCouriers(string[] parts)
        {
            if (parts.Length < 3) return "用法：setcouriers <dispenserEntityId> <idleCount>";
            int eid = int.Parse(parts[1]);
            int count = int.Parse(parts[2]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (eid <= 0 || eid >= f.entityPool.Length) return "实体非法";
            int dispId = f.entityPool[eid].dispenserId;
            if (dispId <= 0) return "不是配送器";
            var d = f.transport.dispenserPool[dispId];
            d.idleCourierCount = count;
            return "配送器 " + dispId + " idleCourier=" + d.idleCourierCount
                 + " maxCourier=" + (d.workCourierDatas != null ? d.workCourierDatas.Length : 0);
        }

        private static int ExtractInt(string text, string marker, int occurrence)
        {
            int idx = -1;
            for (int k = 0; k <= occurrence; k++)
            {
                idx = text.IndexOf(marker, idx + 1, StringComparison.Ordinal);
                if (idx < 0) return 0;
            }
            idx += marker.Length;
            int end = idx;
            while (end < text.Length && char.IsDigit(text[end])) end++;
            if (end == idx) return 0;
            return int.Parse(text.Substring(idx, end - idx));
        }

        private static int ExtractLastEntity(string text)
        {
            int idx = text.LastIndexOf("entity=", StringComparison.Ordinal);
            if (idx < 0) return 0;
            idx += "entity=".Length;
            int end = idx;
            while (end < text.Length && char.IsDigit(text[end])) end++;
            if (end == idx) return 0;
            return int.Parse(text.Substring(idx, end - idx));
        }

        /// <summary>端到端：新造制造台 + 挂配送器(供给) + 储物仓 + 挂配送器(需求) + 配对 + 注入电与产物。</summary>
        private static string CmdE2E(string[] parts)
        {
            int produced = parts.Length > 1 ? int.Parse(parts[1]) : 300;
            var sb = new StringBuilder();
            try
            {
                string r = CmdSpawn(new[] { "spawn", "2303", "12", "1" });
                sb.AppendLine("[宿主] " + r.Replace("\n", " | "));
                int host = ExtractInt(r, "entity=", 0);
                if (host <= 0) return sb + "\nE2E FAIL: 宿主生成失败";

                CmdGive(new[] { "give", "2107", "20" });

                r = CmdSimPlace(new[] { "simplace", host.ToString() });
                sb.AppendLine("[放置] " + r.Replace("\n", " | "));
                int d1 = ExtractInt(r, "entity=", 0);
                if (d1 <= 0) return sb + "\nE2E FAIL: 放置失败";

                r = CmdSpawn(new[] { "spawn", "2102", "20", "0" });
                sb.AppendLine("[储物仓] " + r.Replace("\n", " | "));
                int store = ExtractInt(r, "entity=", 0);
                if (store <= 0) return sb + "\nE2E FAIL: 储物仓生成失败";

                r = CmdAttach(new[] { "attach", store.ToString() });
                sb.AppendLine("[储物仓挂配送器] " + r.Replace("\n", " | "));
                int d2 = ExtractInt(r, "entity=", 0);
                if (d2 <= 0) return sb + "\nE2E FAIL: 储物仓挂载失败";

                sb.AppendLine("[设供给] " + CmdSetDispenser(new[] { "setdisp", d1.ToString(), "1101", "1", "1" }));
                sb.AppendLine("[设需求] " + CmdSetDispenser(new[] { "setdisp", d2.ToString(), "1101", "2", "1" }));
                sb.AppendLine("[给电] " + CmdSetEnergy(new[] { "setenergy", d1.ToString(), "25000000" }));
                sb.AppendLine("[给电] " + CmdSetEnergy(new[] { "setenergy", d2.ToString(), "25000000" }));
                sb.AppendLine("[给运输机] " + CmdSetCouriers(new[] { "setcouriers", d1.ToString(), "10" }));
                sb.AppendLine("[给运输机] " + CmdSetCouriers(new[] { "setcouriers", d2.ToString(), "10" }));
                sb.AppendLine("[产物] " + CmdSetProduced(new[] { "setproduced", host.ToString(), "1101", produced.ToString() }));
                sb.AppendLine("[配对] " + CmdRefresh());

                _e2eHost = host;
                _e2eStore = store;
                _e2eD1 = d1;
                _e2eD2 = d2;
                sb.AppendLine("E2E SETUP OK host=" + host + " store=" + store + " D1=" + d1 + " D2=" + d2);
            }
            catch (Exception ex)
            {
                sb.AppendLine("E2E EXCEPTION: " + ex);
            }
            return sb.ToString();
        }

        private static string CmdE2ECheck()
        {
            if (_e2eHost <= 0) return "尚未执行 e2e";
            var sb = new StringBuilder();
            sb.AppendLine("[配送器] " + CmdDispensers().Replace("\n", "\n  "));
            sb.AppendLine("[宿主] " + CmdState(new[] { "state", _e2eHost.ToString() }).Replace("\n", "\n  "));
            sb.AppendLine("[储物仓] " + CmdState(new[] { "state", _e2eStore.ToString() }).Replace("\n", "\n  "));
            sb.AppendLine("[供给端] " + CmdState(new[] { "state", _e2eD1.ToString() }).Replace("\n", "\n  "));
            sb.AppendLine("[需求端] " + CmdState(new[] { "state", _e2eD2.ToString() }).Replace("\n", "\n  "));
            return sb.ToString();
        }

        private static string CmdPrefab(string[] parts)
        {
            if (parts.Length < 2) return "用法：prefab <itemId>";
            int itemId = int.Parse(parts[1]);
            var item = LDB.items.Select(itemId);
            if (item == null) return "未知物品 " + itemId;
            var d = item.prefabDesc;
            if (d == null) return "无 PrefabDesc";
            var sb = new StringBuilder();
            sb.AppendLine("item " + itemId + " " + item.name + " model=" + item.ModelIndex
                          + " isEntity=" + item.IsEntity + " canBuild=" + item.CanBuild);
            sb.AppendLine("  isDispenser=" + d.isDispenser + " isStorage=" + d.isStorage
                          + " addonType=" + d.addonType + " storageCol=" + d.storageCol + " storageRow=" + d.storageRow
                          + " isAssembler=" + d.isAssembler + " recipeType=" + d.assemblerRecipeType
                          + " isBattleBase=" + d.isBattleBase + " isVeinCollector=" + d.isVeinCollector
                          + " isStation=" + d.isStation + " minerType=" + d.minerType);
            sb.AppendLine("  dispenserMaxCourierCount=" + d.dispenserMaxCourierCount
                          + " dispenserMaxEnergyAcc=" + d.dispenserMaxEnergyAcc
                          + " workEnergyPerTick=" + d.workEnergyPerTick);
            sb.AppendLine("  colliders=" + (d.colliders == null ? 0 : d.colliders.Length)
                          + " addonAreaPoses=" + (d.addonAreaPoses == null ? 0 : d.addonAreaPoses.Length));
            if (d.colliders != null)
            {
                for (int i = 0; i < d.colliders.Length; i++)
                {
                    sb.AppendLine("    collider[" + i + "] pos=" + d.colliders[i].pos.ToString("F2")
                                  + " ext=" + d.colliders[i].ext.ToString("F2"));
                }
            }
            sb.AppendLine("  buildCollider pos=" + d.buildCollider.pos.ToString("F2") + " ext=" + d.buildCollider.ext.ToString("F2")
                          + " topOffset=" + HostKinds.TopOffset(d).ToString("F2"));
            return sb.ToString();
        }

        private static string CmdSimPlace(string[] parts)
        {
            if (parts.Length < 2) return "用法：simplace <hostEntityId> [dispenserItemId=2107]";
            int host = int.Parse(parts[1]);
            int itemId = parts.Length > 2 ? int.Parse(parts[2]) : 2107;

            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (host <= 0 || host >= f.entityPool.Length || f.entityPool[host].id != host) return "宿主非法";

            var player = GameMain.mainPlayer;
            var controller = player != null ? player.controller : null;
            var buildAction = controller?.actionBuild;
            var tool = buildAction?.addonTool;
            if (tool == null) return "addonTool 未就绪";

            bool wasActive = buildAction.active;
            bool toolWasActive = tool.active;
            try
            {
                if (!wasActive)
                {
                    buildAction.Open();
                    buildAction.SetToolsFactoryReferences();
                }
                if (!toolWasActive)
                {
                    tool._Open();
                }
                // _GameTick 里才初始化 tmpPackage / tmpInhandId 等建造判定所需状态。
                // 它按真实鼠标射线跑一帧（不会落下建筑，因为 _buildConfirm 不在按下态）。
                tool._GameTick(GameMain.gameTick);

                controller.cmd.refId = itemId;
                if (!tool.UpdateHandItem()) return "UpdateHandItem 失败：refId=" + controller.cmd.refId;

                var e = f.entityPool[host];
                var up = e.pos.normalized;
                // DSP 的建筑碰撞体按光标区域惰性创建（NearColliderLogic.UpdateCursorNear）。
                // 真实游玩时 cmd.target 由鼠标射线每帧设置；模拟时必须手动指定并刷新一次。
                controller.cmd.target = e.pos;
                try { f.planet.physics.UpdateCollidersForCursor(); } catch { }
                tool.mouseRay = new Ray(e.pos + up * 8f, -up);
                tool.buildPreviews.Clear();
                tool.UpdateRaycast();
                int castId = tool.castObjectId;
                tool.DeterminePreviews();
                int previewCount = tool.buildPreviews.Count;
                string condAfterSet = previewCount > 0 ? tool.buildPreviews[0].condition.ToString() : "n/a";
                bool ok = tool.CheckBuildConditions();
                string detail = "castObjectId=" + castId + " previews=" + previewCount
                                + " condBeforeCheck=" + condAfterSet
                                + " condAfterCheck=" + (previewCount > 0 ? tool.buildPreviews[0].condition.ToString() : "n/a")
                                + " checkResult=" + ok;

                if (!ok || tool.buildPreviews.Count == 0) return "SIMPLACE FAIL：" + detail;

                var bp0 = tool.buildPreviews[0];
                tool.CreatePrebuilds();
                int preId = bp0.objId;
                if (preId >= 0) return "SIMPLACE FAIL：CreatePrebuilds 未生成预建造（可能是物品不足）：" + detail;

                var top = bp0.lpos;
                f.BuildFinally(player, -preId, autoRefresh: true, flattenTerrain: false);

                int found = 0;
                for (int i = 1; i < f.entityCursor && i < f.entityPool.Length; i++)
                {
                    if (f.entityPool[i].id != i || f.entityPool[i].protoId != itemId) continue;
                    if ((f.entityPool[i].pos - top).sqrMagnitude > 0.5f) continue;
                    found = i;
                    break;
                }
                if (found == 0) return "SIMPLACE FAIL：已放置但未找到实体：" + detail;

                var d = f.transport.dispenserPool[f.entityPool[found].dispenserId];
                return "SIMPLACE OK：" + detail + "\n  entity=" + found
                     + " dispenserId=" + (d != null ? d.id : 0)
                     + " hostStorage=" + f.entityPool[host].storageId
                     + " dispenser.storage=" + (d != null && d.storage != null ? d.storage.id.ToString() : "null")
                     + " previewLpos=" + top.ToString("F2") + " hostPos=" + e.pos.ToString("F2");
            }
            finally
            {
                if (!toolWasActive)
                {
                    try { tool._Close(); } catch { }
                }
                if (!wasActive)
                {
                    try { buildAction.CloseWithoutResetAxes(); } catch { }
                }
            }
        }

        private static string CmdSetDispenser(string[] parts)
        {
            if (parts.Length < 4) return "用法：setdisp <dispenserEntityId> <filter> <storageMode 0/1/2> [autoReplenish 0/1]";
            int eid = int.Parse(parts[1]);
            int filter = int.Parse(parts[2]);
            int mode = int.Parse(parts[3]);
            bool auto = parts.Length > 4 && int.Parse(parts[4]) != 0;
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (eid <= 0 || eid >= f.entityPool.Length) return "实体非法";
            int dispId = f.entityPool[eid].dispenserId;
            if (dispId <= 0) return "实体 " + eid + " 不是配送器";
            var d = f.transport.dispenserPool[dispId];
            if (d == null) return "配送器组件缺失";
            if (filter > 0) f.transport.SetDispenserFilter(dispId, filter);
            else d.filter = filter;
            d.storageMode = (EStorageDeliveryMode)mode;
            d.courierAutoReplenish = auto;
            return "配送器 " + dispId + " filter=" + d.filter + " storageMode=" + d.storageMode
                 + " autoReplenish=" + d.courierAutoReplenish;
        }

        private static string CmdDispensers()
        {
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            var sb = new StringBuilder();
            int n = 0;
            for (int i = 1; i < f.transport.dispenserCursor && i < f.transport.dispenserPool.Length; i++)
            {
                var d = f.transport.dispenserPool[i];
                if (d == null || d.id != i) continue;
                n++;
                sb.AppendLine("  disp" + i + " entity=" + d.entityId + " hostEntity="
                              + (d.storage != null && d.storage.bottomStorage != null ? d.storage.bottomStorage.entityId : -1)
                              + " storage=" + (d.storage != null ? d.storage.id : 0)
                              + " filter=" + d.filter + " storageMode=" + d.storageMode
                              + " playerMode=" + d.playerMode + " auto=" + d.courierAutoReplenish
                              + " idle=" + d.idleCourierCount + " work=" + d.workCourierCount
                              + " pairs=" + d.pairCount + "/" + d.playerPairCount
                              + " energy=" + d.energy);
            }
            return "配送器共 " + n + "\n" + sb;
        }

        private static string CmdRefresh()
        {
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            f.transport.DeterminePlayerDeliveryEnabled(f);
            f.transport.RefreshDispenserTraffic(0);
            return "已刷新配送器配对（playerDeliveryEnabled=" + f.transport.playerDeliveryEnabled + "）";
        }

        private static string CmdSetStation(string[] parts)
        {
            if (parts.Length < 4) return "用法：setstation <hostEntityId> <itemId> <count>";
            int eid = int.Parse(parts[1]);
            int itemId = int.Parse(parts[2]);
            int count = int.Parse(parts[3]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (eid <= 0 || eid >= f.entityPool.Length) return "实体非法";
            int stationId = f.entityPool[eid].stationId;
            if (stationId <= 0) return "实体 " + eid + " 没有物流站组件";
            var station = f.transport.stationPool[stationId];
            if (station?.storage == null) return "站组件缺失";
            int max = count < 3000 ? 3000 : count;
            station.storage[0] = new StationStore(itemId, count, 0, 0, 0, max, ELogisticStorage.None, ELogisticStorage.None);
            return "站 " + stationId + " storage[0] 设为 item=" + itemId + " count=" + count + " max=" + max;
        }

        private static string CmdSetMined(string[] parts)
        {
            if (parts.Length < 4) return "用法：setmined <hostEntityId> <itemId> <count>";
            int eid = int.Parse(parts[1]);
            int itemId = int.Parse(parts[2]);
            int count = int.Parse(parts[3]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (eid <= 0 || eid >= f.entityPool.Length) return "实体非法";
            int minerId = f.entityPool[eid].minerId;
            if (minerId <= 0) return "实体 " + eid + " 没有采矿机组件";
            var miner = f.factorySystem.minerPool[minerId];
            miner.productId = itemId;
            miner.productCount = count;
            f.factorySystem.minerPool[minerId] = miner;
            return "采矿机 " + minerId + " 暂存 item=" + itemId + " count=" + count;
        }

        private static string CmdStation(string[] parts)
        {
            if (parts.Length < 2) return "用法：station <hostEntityId>";
            int eid = int.Parse(parts[1]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (eid <= 0 || eid >= f.entityPool.Length) return "实体非法";
            int stationId = f.entityPool[eid].stationId;
            if (stationId <= 0) return "实体 " + eid + " 没有物流站组件";
            var station = f.transport.stationPool[stationId];
            var sb = new StringBuilder();
            sb.AppendLine("station id=" + station.id + " entity=" + station.entityId
                          + " isStellar=" + station.isStellar + " storageLen=" + station.storage.Length
                          + " idleShip=" + station.idleShipCount + " workShip=" + station.workShipCount);
            for (int i = 0; i < station.storage.Length; i++)
            {
                var st = station.storage[i];
                if (st.itemId == 0 && st.count == 0) continue;
                sb.AppendLine("  storage[" + i + "] item=" + st.itemId + " count=" + st.count + " inc=" + st.inc
                              + " max=" + st.max + " localLogic=" + st.localLogic);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 模拟蓝图粘贴的建造顺序：宿主预建造 + 配送器预建造 + 双向连接，
        /// 然后按指定顺序实体化（hd=宿主先、dh=配送器先），验证 DispenserLinker 的成对修复。
        /// </summary>
        private static string CmdPbPair(string[] parts)
        {
            if (parts.Length < 2) return "用法：pbpair <hostItemId> [order hd|dh] [dispenserItemId=2107]";
            int hostItemId = int.Parse(parts[1]);
            string order = parts.Length > 2 ? parts[2].ToLowerInvariant() : "hd";
            int dispItemId = parts.Length > 3 ? int.Parse(parts[3]) : 2107;

            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            var player = GameMain.mainPlayer;
            var hostItem = LDB.items.Select(hostItemId);
            var dispItem = LDB.items.Select(dispItemId);
            if (hostItem == null) return "未知宿主物品 " + hostItemId;
            if (dispItem == null) return "未知配送器物品 " + dispItemId;
            var hostPrefab = LDB.models.Select(hostItem.ModelIndex)?.prefabDesc ?? hostItem.prefabDesc;
            if (hostPrefab == null) return "宿主无 PrefabDesc";

            var p = player.position;
            var up = p.normalized;
            var fwd = Vector3.ProjectOnPlane(player.forward, up).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.Cross(up, Vector3.right).normalized;
            var spot = (p + fwd * 12f).normalized * (planet.realRadius + 0.2f);
            var rot = Quaternion.LookRotation(fwd, up);

            var hp = default(PrebuildData);
            hp.protoId = (short)hostItemId;
            hp.modelIndex = (short)hostItem.ModelIndex;
            hp.pos = spot;
            hp.rot = rot;
            hp.InitParametersArray(0);
            int hpb = f.AddPrebuildDataWithComponents(hp);
            if (hpb <= 0) return "宿主预建造失败";

            var hostPlacement = HostKinds.GetPlacementForPreview(hostItemId, spot, rot, hostPrefab, ModConfig.ExtraTopOffset.Value);
            var top = hostPlacement.Position;
            var dp = default(PrebuildData);
            dp.protoId = (short)dispItemId;
            dp.modelIndex = (short)dispItem.ModelIndex;
            dp.pos = top;
            dp.rot = rot;
            dp.InitParametersArray(0);
            int dpb = f.AddPrebuildDataWithComponents(dp);
            if (dpb <= 0)
            {
                f.RemovePrebuildWithComponents(hpb);
                return "配送器预建造失败";
            }

            f.WriteObjectConn(-dpb, 0, isOutput: false, -hpb, PlanetFactory.kAddonSlot);

            var sb = new StringBuilder();
            sb.AppendLine("prebuild host=" + hpb + " dispenser=" + dpb + " order=" + order
                          + " top=" + top.ToString("F2") + " spot=" + spot.ToString("F2"));
            if (order == "dh")
            {
                f.BuildFinally(player, dpb, autoRefresh: true, flattenTerrain: false);
                sb.AppendLine("→ 配送器先实体化");
                FindBuilt(f, dispItemId, top, out int dispE1);
                sb.AppendLine("  中间态 dispenserEntity=" + dispE1 + " linked=" + IsDispenserLinked(f, dispE1));
                f.BuildFinally(player, hpb, autoRefresh: true, flattenTerrain: false);
                sb.AppendLine("→ 宿主后实体化");
            }
            else
            {
                f.BuildFinally(player, hpb, autoRefresh: true, flattenTerrain: false);
                sb.AppendLine("→ 宿主先实体化");
                f.BuildFinally(player, dpb, autoRefresh: true, flattenTerrain: false);
                sb.AppendLine("→ 配送器后实体化");
            }

            FindBuilt(f, hostItemId, spot, out int hostE);
            FindBuilt(f, dispItemId, top, out int dispE);
            var d = dispE > 0 ? f.transport.dispenserPool[f.entityPool[dispE].dispenserId] : null;
            sb.AppendLine("结果 hostEntity=" + hostE + " dispenserEntity=" + dispE
                          + " hostStorage=" + (hostE > 0 ? f.entityPool[hostE].storageId.ToString() : "-")
                          + " dispenser.storage=" + (d != null && d.storage != null ? d.storage.id.ToString() : "null")
                          + " storage.entity=" + (d != null && d.storage != null ? d.storage.entityId.ToString() : "-")
                          + " linked=" + IsDispenserLinked(f, dispE));
            return sb.ToString();
        }

        private static void FindBuilt(PlanetFactory f, int protoId, Vector3 pos, out int entityId)
        {
            entityId = 0;
            for (int i = 1; i < f.entityCursor && i < f.entityPool.Length; i++)
            {
                if (f.entityPool[i].id != i || f.entityPool[i].protoId != protoId) continue;
                if ((f.entityPool[i].pos - pos).sqrMagnitude > 0.5f) continue;
                entityId = i;
                return;
            }
        }

        private static string IsDispenserLinked(PlanetFactory f, int dispenserEntityId)
        {
            if (dispenserEntityId <= 0 || dispenserEntityId >= f.entityPool.Length) return "n/a";
            int did = f.entityPool[dispenserEntityId].dispenserId;
            if (did <= 0) return "n/a";
            var d = f.transport.dispenserPool[did];
            if (d == null) return "n/a";
            return (DispenserLinker.IsLinked(f, d) ? "yes" : "no") + "(storage=" + (d.storage != null ? d.storage.id : 0) + ")";
        }

        private static string CmdLinkFix(string[] parts)
        {
            if (parts.Length < 2) return "用法：linkfix <dispenserEntityId>";
            int eid = int.Parse(parts[1]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (eid <= 0 || eid >= f.entityPool.Length) return "实体非法";
            var runtime = Runtime(f);
            bool ok = runtime != null && runtime.Linker.RepairDispenser(f, eid);
            return "RepairDispenser(" + eid + ") => " + ok + "，linked=" + IsDispenserLinked(f, eid);
        }

        /// <summary>
        /// 蓝图补丁逻辑单测（不依赖 UI）：构造 BuildPreview 池，直接调用 PatchBlueprint 的
        /// CheckBuildConditions 后置 / CreatePrebuilds 前缀+后置，验证：
        ///   normal  —— 蓝图内带装配器宿主：条件放行 + 补 inputObjId；
        ///   battle  —— 蓝图内带基站宿主：条件放行 + CreatePrebuilds 前后 input 交换/恢复；
        ///   asEntity—— 蓝图只含配送器：按坐标找到现有装配器宿主并补 inputObjId。
        /// </summary>
        private static string CmdBpTest(string[] parts)
        {
            string mode = parts.Length > 1 ? parts[1].ToLowerInvariant() : "normal";
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";

            int hostItemId = mode == "battle" ? 3009 : (mode == "miner" ? 2316 : 2303);
            var hostItem = LDB.items.Select(hostItemId);
            var dispItem = LDB.items.Select(2107);
            if (hostItem == null || dispItem == null) return "物品缺失";
            var hostPrefab = LDB.models.Select(hostItem.ModelIndex)?.prefabDesc ?? hostItem.prefabDesc;
            var dispPrefab = LDB.models.Select(dispItem.ModelIndex)?.prefabDesc ?? dispItem.prefabDesc;
            if (hostPrefab == null || dispPrefab == null) return "PrefabDesc 缺失";

            var sb = new StringBuilder();
            var tool = new BuildTool_BlueprintPaste();
            tool.factory = f;
            tool.bpPool = new BuildPreview[8];

            var p = GameMain.mainPlayer.position;
            var up = p.normalized;
            var fwd = Vector3.ProjectOnPlane(GameMain.mainPlayer.forward, up).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.Cross(up, Vector3.right).normalized;
            var spot = (p + fwd * 14f).normalized * (planet.realRadius + 0.2f);
            var rot = Quaternion.LookRotation(fwd, up);

            var hostPreview = new BuildPreview
            {
                desc = hostPrefab,
                item = hostItem,
                objId = -600001,
                lpos = spot,
                lrot = rot,
                bpgpuiModelId = 1,
                condition = EBuildCondition.Ok,
            };
            var dispPreview = new BuildPreview
            {
                desc = dispPrefab,
                item = dispItem,
                lpos = spot,
                lrot = rot,
                bpgpuiModelId = 1,
                condition = EBuildCondition.NeedAddonStorage,
            };

            int spawnedHost = 0;
            try
            {
                if (mode == "asentity")
                {
                    // 只含配送器的蓝图：现场生成一个装配器实体当宿主
                    var ed = default(EntityData);
                    ed.protoId = (short)hostItemId;
                    ed.modelIndex = (short)hostItem.ModelIndex;
                    ed.pos = spot;
                    ed.rot = rot;
                    ed.alt = spot.magnitude;
                    ed.localized = true;
                    spawnedHost = f.AddEntityDataWithComponents(ed, 0);
                    if (spawnedHost <= 0) return "BPTEST asEntity: 宿主实体生成失败";
                    dispPreview.lpos = HostKinds.GetPlacement(f, spawnedHost, ModConfig.ExtraTopOffset.Value).Position;
                    dispPreview.condition = EBuildCondition.NeedAddonStorage;
                    tool.bpPool[0] = dispPreview;
                    tool.bpCursor = 1;
                }
                else
                {
                    hostPreview.lpos = spot;
                    var p2 = HostKinds.GetPlacementForPreview(hostItemId, spot, rot, hostPrefab, ModConfig.ExtraTopOffset.Value);
                    dispPreview.lpos = p2.Position;
                    dispPreview.lrot = p2.Rotation;
                    dispPreview.input = hostPreview;
                    tool.bpPool[0] = hostPreview;
                    tool.bpPool[1] = dispPreview;
                    tool.bpCursor = 2;
                }

                bool ok = false;
                Patches.PatchBlueprint.CheckBuildConditions_Postfix(tool, ref ok);
                sb.AppendLine("mode=" + mode + " → condition=" + dispPreview.condition
                              + " inputObjId=" + dispPreview.inputObjId
                              + " inputFromSlot=" + dispPreview.inputFromSlot
                              + " inputToSlot=" + dispPreview.inputToSlot
                              + " result=" + ok);

                if (mode == "battle")
                {
                    Patches.PatchBlueprint.CreatePrebuilds_Prefix(tool);
                    sb.AppendLine("CreatePrebuilds 前缀后：input=" + (dispPreview.input == null ? "null" : "非空")
                                  + " inputObjId=" + dispPreview.inputObjId);
                    Patches.PatchBlueprint.CreatePrebuilds_Postfix();
                    sb.AppendLine("CreatePrebuilds 后置后：input=" + (dispPreview.input == null ? "null" : "已恢复")
                                  + " (恢复同一对象=" + (ReferenceEquals(dispPreview.input, hostPreview)) + ")");
                }
                if (mode == "asentity")
                {
                    sb.AppendLine("期望宿主=" + spawnedHost + " → " + (dispPreview.inputObjId == spawnedHost
                        ? "PASS 按坐标找到宿主" : "FAIL 未找到宿主"));
                }
            }
            finally
            {
                if (spawnedHost > 0 && spawnedHost < f.entityPool.Length && f.entityPool[spawnedHost].id == spawnedHost)
                {
                    f.RemoveEntityWithComponents(spawnedHost, returnItems: true);
                }
            }
            return sb.ToString();
        }

        // ---------------------------------------------------------------- 压测

        private static readonly List<int> _stressHosts = new List<int>();
        private static readonly List<int> _stressSupplies = new List<int>();
        private static int _stressStorage;
        private static int _stressDemand;
        private static DateTime _stressStart;
        private static int _stressProducedEach;
        private static bool _stressHasBaseline;
        private static long _stressBaselineStore;
        private static long _stressAccumulated;

        private static bool TrySpawnAt(PlanetFactory f, int itemId, Vector3 spot, Quaternion rot, int recipeId, out int eid)
        {
            eid = 0;
            var item = LDB.items.Select(itemId);
            if (item == null) return false;
            var ed = default(EntityData);
            ed.protoId = (short)itemId;
            ed.modelIndex = (short)item.ModelIndex;
            ed.pos = spot;
            ed.rot = rot;
            ed.alt = spot.magnitude;
            ed.localized = true;
            eid = f.AddEntityDataWithComponents(ed, 0);
            if (eid <= 0) return false;
            if (recipeId > 0 && f.entityPool[eid].assemblerId > 0)
            {
                f.factorySystem.assemblerPool[f.entityPool[eid].assemblerId].SetRecipe(recipeId, f.entitySignPool);
            }
            return true;
        }

        private static bool TryAttachAt(PlanetFactory f, int hostId, int itemId, out int dispEntity)
        {
            dispEntity = 0;
            var item = LDB.items.Select(itemId);
            if (item == null) return false;
            var top = HostKinds.GetPlacement(f, hostId, ModConfig.ExtraTopOffset.Value).Position;
            var rot = HostKinds.GetPlacement(f, hostId, ModConfig.ExtraTopOffset.Value).Rotation;
            var pb = default(PrebuildData);
            pb.protoId = (short)itemId;
            pb.modelIndex = (short)item.ModelIndex;
            pb.pos = top;
            pb.rot = rot;
            pb.InitParametersArray(0);
            int pbId = f.AddPrebuildDataWithComponents(pb);
            if (pbId <= 0) return false;
            f.WriteObjectConn(-pbId, 0, isOutput: false, hostId, PlanetFactory.kAddonSlot);
            f.BuildFinally(GameMain.mainPlayer, pbId, autoRefresh: true, flattenTerrain: false);
            for (int i = 1; i < f.entityCursor && i < f.entityPool.Length; i++)
            {
                if (f.entityPool[i].id != i || f.entityPool[i].protoId != itemId) continue;
                if ((f.entityPool[i].pos - top).sqrMagnitude > 0.5f) continue;
                dispEntity = i;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 压测场景：N 台制造台（弧线排布）各挂一个供给配送器（产物 1101），
        /// 远端一座大型储物仓挂需求配送器；所有配送器 10 运输机 + 满电，配对后统计物流吞吐。
        /// </summary>
        private static string CmdStress(string[] parts)
        {
            int n = parts.Length > 1 ? int.Parse(parts[1]) : 6;
            if (n < 1) n = 1;
            if (n > 24) n = 24;
            int producedEach = parts.Length > 2 ? int.Parse(parts[2]) : 100;
            string itemFilter = parts.Length > 3 ? parts[3] : "1101";

            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            var player = GameMain.mainPlayer;
            var p = player.position;
            var up = p.normalized;
            var fwd = Vector3.ProjectOnPlane(player.forward, up).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.Cross(up, Vector3.right).normalized;
            var right = Vector3.Cross(up, fwd).normalized;

            _stressHosts.Clear();
            _stressSupplies.Clear();
            _stressStorage = 0;
            _stressDemand = 0;
            _stressProducedEach = producedEach;
            int filter = int.Parse(itemFilter);
            if (!_stressHasBaseline)
            {
                _stressBaselineStore = SumDemandStoreItems(f, filter);
                _stressAccumulated = 0;
                _stressHasBaseline = true;
            }
            _stressAccumulated += (long)n * producedEach;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var sb = new StringBuilder();

            for (int k = 0; k < n; k++)
            {
                float t = n == 1 ? 0f : (k / (float)(n - 1) - 0.5f) * 1.6f;
                var dir = (fwd + right * t).normalized;
                var spot = (p + dir * (10f + (k % 3) * 2f)).normalized * (planet.realRadius + 0.2f);
                var rot = Quaternion.LookRotation(dir, up);
                if (!TrySpawnAt(f, 2303, spot, rot, 1, out int host)) { sb.AppendLine("host " + k + " 生成失败"); continue; }
                if (!TryAttachAt(f, host, 2107, out int disp)) { sb.AppendLine("host " + host + " 挂载失败"); continue; }
                _stressHosts.Add(host);
                _stressSupplies.Add(disp);
            }

            var storeDir = (fwd - right * 0.2f).normalized;
            var storeSpot = (p + storeDir * 20f).normalized * (planet.realRadius + 0.2f);
            var storeRot = Quaternion.LookRotation(storeDir, up);
            if (TrySpawnAt(f, 2102, storeSpot, storeRot, 0, out _stressStorage))
            {
                TryAttachAt(f, _stressStorage, 2107, out _stressDemand);
            }

            for (int i = 0; i < _stressSupplies.Count; i++)
            {
                int dispEntity = _stressSupplies[i];
                int dispId = f.entityPool[dispEntity].dispenserId;
                if (dispId <= 0) continue;
                f.transport.SetDispenserFilter(dispId, filter);
                var d = f.transport.dispenserPool[dispId];
                if (d == null) continue;
                d.storageMode = EStorageDeliveryMode.Supply;
                d.courierAutoReplenish = true;
                d.idleCourierCount = 10;
                d.energy = 25000000;
                CmdSetProduced(new[] { "setproduced", _stressHosts[i].ToString(), itemFilter, producedEach.ToString() });
            }
            if (_stressDemand > 0)
            {
                int did = f.entityPool[_stressDemand].dispenserId;
                if (did > 0)
                {
                    f.transport.SetDispenserFilter(did, filter);
                    var d = f.transport.dispenserPool[did];
                    if (d != null)
                    {
                        d.storageMode = EStorageDeliveryMode.Demand;
                        d.courierAutoReplenish = true;
                        d.idleCourierCount = 10;
                        d.energy = 25000000;
                    }
                }
            }
            CmdRefresh();
            sw.Stop();
            _stressStart = DateTime.Now;

            sb.AppendLine("STRESS SETUP done in " + sw.ElapsedMilliseconds + " ms");
            sb.AppendLine("  hosts=" + _stressHosts.Count + " supplies=" + _stressSupplies.Count
                          + " storage=" + _stressStorage + " demand=" + _stressDemand);
            int linked = 0;
            for (int i = 0; i < _stressSupplies.Count; i++)
            {
                int did = f.entityPool[_stressSupplies[i]].dispenserId;
                var d = did > 0 ? f.transport.dispenserPool[did] : null;
                if (d != null && DispenserLinker.IsLinked(f, d)) linked++;
            }
            sb.AppendLine("  linked=" + linked + "/" + _stressSupplies.Count
                          + " virtualStorages=" + CountVirtualHosts(f));
            sb.AppendLine("  expectedItems=" + (_stressHosts.Count * producedEach));
            return sb.ToString();
        }

        private static int CountVirtualHosts(PlanetFactory f)
        {
            int n = 0;
            for (int i = 1; i < f.entityCursor && i < f.entityPool.Length; i++)
            {
                if (f.entityPool[i].id != i) continue;
                if (f.entityPool[i].storageId <= 0) continue;
                if (HostKinds.IsVirtual(HostKinds.Classify(f, i))) n++;
            }
            return n;
        }

        private static long SumDemandStoreItems(PlanetFactory f, int filter)
        {
            long total = 0;
            var pool = f.transport?.dispenserPool;
            if (pool == null) return 0;
            for (int i = 1; i < pool.Length; i++)
            {
                var d = pool[i];
                if (d == null || d.id != i) continue;
                if (d.storageMode != EStorageDeliveryMode.Demand) continue;
                var st = d.storage;
                if (st == null) continue;
                for (int g = 0; g < st.size; g++)
                {
                    if (filter != 0 && st.grids[g].itemId != filter) continue;
                    total += st.grids[g].count;
                }
            }
            return total;
        }

        private static long SumProducedLeft(PlanetFactory f, int filter)
        {
            long total = 0;
            var pool = f.transport?.dispenserPool;
            if (pool == null) return 0;
            for (int i = 1; i < pool.Length; i++)
            {
                var d = pool[i];
                if (d == null || d.id != i || d.entityId <= 0) continue;
                if (d.storageMode != EStorageDeliveryMode.Supply) continue;
                if (d.entityId >= f.entityPool.Length) continue;
                int asmId = f.entityPool[d.entityId].assemblerId;
                if (asmId <= 0) continue;
                var asm = f.factorySystem.assemblerPool[asmId];
                if (asm.recipeExecuteData?.products == null || asm.produced == null) continue;
                var products = asm.recipeExecuteData.products;
                for (int p = 0; p < products.Length && p < asm.produced.Length; p++)
                {
                    if (filter != 0 && products[p] != filter) continue;
                    total += asm.produced[p];
                }
            }
            return total;
        }

        private static long SumInFlightItems(PlanetFactory f)
        {
            long total = 0;
            var pool = f.transport?.dispenserPool;
            if (pool == null) return 0;
            for (int i = 1; i < pool.Length; i++)
            {
                var d = pool[i];
                if (d == null || d.id != i) continue;
                if (d.workCourierDatas != null)
                {
                    for (int c = 0; c < d.workCourierCount && c < d.workCourierDatas.Length; c++)
                    {
                        total += d.workCourierDatas[c].itemCount;
                    }
                }
                if (d.holdupPackage != null)
                {
                    for (int h = 0; h < d.holdupItemCount && h < d.holdupPackage.Length; h++)
                    {
                        total += d.holdupPackage[h].count;
                    }
                }
            }
            return total;
        }

        private static string CmdStressCheck()
        {
            if (_stressStart == default(DateTime)) return "尚未执行 stress";
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            int filter = 1101;
            long storeTotal = SumDemandStoreItems(f, filter);
            long producedLeft = SumProducedLeft(f, filter);
            long inFlight = SumInFlightItems(f);
            int linked = 0, work = 0, idle = 0;
            for (int i = 0; i < _stressSupplies.Count; i++)
            {
                int host = _stressHosts[i];
                if (host <= 0 || host >= f.entityPool.Length || f.entityPool[host].id != host) continue;
                int did = _stressSupplies[i] < f.entityPool.Length ? f.entityPool[_stressSupplies[i]].dispenserId : 0;
                var d = did > 0 ? f.transport.dispenserPool[did] : null;
                if (d == null) continue;
                if (DispenserLinker.IsLinked(f, d)) linked++;
                work += d.workCourierCount;
                idle += d.idleCourierCount;
            }
            long delivered = storeTotal - _stressBaselineStore;
            long accounted = delivered + producedLeft + inFlight;
            bool pass = accounted == _stressAccumulated && work == 0;
            var sb = new StringBuilder();
            sb.AppendLine("STRESS CHECK +" + (int)(DateTime.Now - _stressStart).TotalSeconds + "s");
            sb.AppendLine("  基线储物=" + _stressBaselineStore + " 当前储物=" + storeTotal
                          + " 实收=" + delivered + " / 累计注入=" + _stressAccumulated);
            sb.AppendLine("  producedLeft=" + producedLeft + " inFlightOrHoldup=" + inFlight
                          + " 守恒=" + accounted + "/" + _stressAccumulated);
            sb.AppendLine("  linked=" + linked + "/" + _stressSupplies.Count
                          + " workCouriers=" + work + " idleCouriers=" + idle
                          + " entityCursor=" + f.entityCursor + " storageCursor=" + f.factoryStorage.storageCursor
                          + " dispenserCursor=" + f.transport.dispenserCursor
                          + " virtualStorages=" + CountVirtualHosts(f));
            sb.AppendLine("  判定=" + (pass ? "PASS（物品守恒且无在途）" : "PENDING（在途/尚未收敛）"));
            return sb.ToString();
        }

        private static string CmdInspect(string[] parts)
        {
            if (parts.Length < 2) return "用法：inspect <entityId>";
            int objId = int.Parse(parts[1]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            if (objId <= 0 || objId >= f.entityPool.Length || f.entityPool[objId].id != objId) return "实体非法";
            var uiGame = UIRoot.instance?.uiGame;
            if (uiGame == null) return "UIGame 未就绪";
            try
            {
                var m = AccessTools.Method(typeof(UIGame), "OnPlayerInspecteeChange");
                if (m == null) return "找不到 OnPlayerInspecteeChange";
                m.Invoke(uiGame, new object[] { EObjectType.None, objId });
            }
            catch (System.Exception ex)
            {
                return "inspect 调用异常：" + (ex.InnerException ?? ex).Message;
            }
            var sb = new StringBuilder();
            sb.AppendLine("inspect entity=" + objId + " kind=" + HostKinds.Classify(f, objId)
                          + " storageId=" + f.entityPool[objId].storageId
                          + " assemblerId=" + f.entityPool[objId].assemblerId);
            var aw = uiGame.assemblerWindow;
            sb.AppendLine("  windows: assembler=" + (aw != null && aw.active)
                          + " storage=" + (uiGame.storageWindow != null && uiGame.storageWindow.active)
                          + " dispenser=" + (uiGame.dispenserWindow != null && uiGame.dispenserWindow.active)
                          + " miner=" + (uiGame.minerWindow != null && uiGame.minerWindow.active)
                          + " station=" + (uiGame.stationWindow != null && uiGame.stationWindow.active)
                          + " lab=" + (uiGame.labWindow != null && uiGame.labWindow.active));
            if (aw != null && aw.active) sb.AppendLine("  assemblerWindow.assemblerId=" + aw.assemblerId);
            return sb.ToString();
        }

        private static DispenserComponent FindDispenserByEntity(PlanetFactory f, int entityId)
        {
            if (f?.entityPool == null || f.transport?.dispenserPool == null) return null;
            if (entityId <= 0 || entityId >= f.entityPool.Length) return null;
            int did = f.entityPool[entityId].dispenserId;
            if (did <= 0 || did >= f.transport.dispenserPool.Length) return null;
            var d = f.transport.dispenserPool[did];
            return d != null && d.id == did ? d : null;
        }

        private static string CmdGuess(string[] parts)
        {
            if (parts.Length < 2) return "用法：guess <dispenserEntityId>";
            int eid = int.Parse(parts[1]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            var d = FindDispenserByEntity(f, eid);
            if (d == null) return "实体 " + eid + " 不是配送器";
            int before = d.filter;
            Patches.PatchGuessFilter.BeginExplicit();
            try { d.GuessFilter(f); }
            finally { Patches.PatchGuessFilter.EndExplicit(); }
            return "guess dispenser=" + d.id + " filter " + before + " → " + d.filter
                 + " mode=" + d.storageMode + " hostKind=" + HostKinds.Classify(f, d.storage != null && d.storage.bottomStorage != null ? d.storage.bottomStorage.entityId : -1);
        }

        /// <summary>模拟点击原生「智能猜测」按钮（走 UI 方法，验证放宽 filter==0 守卫的补丁）。</summary>
        private static string CmdGuessButton(string[] parts)
        {
            if (parts.Length < 2) return "用法：guessbtn <dispenserEntityId>";
            int eid = int.Parse(parts[1]);
            PlanetData planet;
            var f = Factory(out planet);
            if (f == null) return "无工厂";
            var d = FindDispenserByEntity(f, eid);
            if (d == null) return "实体 " + eid + " 不是配送器";
            var w = UIRoot.instance?.uiGame?.dispenserWindow;
            if (w == null) return "配送器窗口未就绪";
            try
            {
                var fld = AccessTools.FieldRefAccess<UIDispenserWindow, int>("_dispenserId");
                fld(w) = d.id;
                w.factory = f;
                w.transport = f.transport;
                var m = AccessTools.Method(typeof(UIDispenserWindow), "OnGuessFilterButtonClick");
                if (m == null) return "找不到 OnGuessFilterButtonClick";
                int before = d.filter;
                m.Invoke(w, new object[] { 0 });
                return "guessbtn dispenser=" + d.id + " filter " + before + " → " + d.filter
                     + " mode=" + d.storageMode;
            }
            catch (System.Exception ex)
            {
                return "guessbtn 异常：" + (ex.InnerException ?? ex).Message;
            }
        }

        private static string CmdMdInfo(string[] parts)
        {
            var sb = new StringBuilder();
            sb.AppendLine("MultipleDelivery pluginLoaded=" + MultipleDeliveryBridge.PluginLoaded
                          + " available=" + MultipleDeliveryBridge.IsAvailable
                          + " guid=" + MultipleDeliveryBridge.PluginGuid);
            PlanetData planet;
            var f = Factory(out planet);
            if (f != null && parts.Length > 1)
            {
                int eid = int.Parse(parts[1]);
                var d = FindDispenserByEntity(f, eid);
                if (d == null) return sb + "实体 " + eid + " 不是配送器";
                var side = MultipleDeliveryBridge.GetSideFilters(f.planet.id, d.id);
                sb.AppendLine("dispenser=" + d.id + " vanillaFilter=" + d.filter + " sideFilters="
                              + (side == null ? "null(不在MD侧表)" : string.Join(",", side)));
            }
            return sb.ToString();
        }

        private static string CmdRecipes(string[] parts)
        {
            int typeFilter = -1;
            int limit = 60;
            if (parts.Length > 1) int.TryParse(parts[1], out typeFilter);
            if (parts.Length > 2) int.TryParse(parts[2], out limit);
            var sb = new StringBuilder();
            int n = 0;
            foreach (var r in LDB.recipes.dataArray)
            {
                if (r == null) continue;
                if (typeFilter >= 0 && (int)r.Type != typeFilter) continue;
                if (n++ >= limit) { sb.AppendLine("..."); break; }
                sb.AppendLine("  recipe " + r.ID + " [" + r.Type + "(" + (byte)r.Type + ")] " + r.name
                              + " | items=" + JoinInts(r.Items) + " -> results=" + JoinInts(r.Results));
            }
            return "recipes type=" + (typeFilter < 0 ? "all" : typeFilter.ToString()) + " count=" + n + "\\n" + sb;
        }

        private static string CmdRecipeInfo(string[] parts)
        {
            if (parts.Length < 2) return "用法：recipeinfo <recipeId>";
            int id = int.Parse(parts[1]);
            var r = LDB.recipes.Select(id);
            if (r == null) return "未知配方 " + id;
            return "recipe " + r.ID + " [" + r.Type + "(" + (byte)r.Type + ")] " + r.name
                 + "\\n  Items=" + JoinInts(r.Items) + " ItemCounts=" + JoinInts(r.ItemCounts)
                 + "\\n  Results=" + JoinInts(r.Results) + " ResultCounts=" + JoinInts(r.ResultCounts)
                 + "\\n  TimeSpend=" + r.TimeSpend + "1";
        }

        private static string CmdBpCopy(string[] parts)
        {
            if (parts.Length < 2) return "用法：bpcopy <hostEntityId> [all|disp]";
            int hostEntityId = int.Parse(parts[1]);
            bool dispOnly = parts.Length > 2 && parts[2].ToLowerInvariant() == "disp";
            PlanetData planet;
            PlanetFactory f = Factory(out planet);
            if (f == null) return "无工厂";
            if (hostEntityId <= 0 || hostEntityId >= f.entityPool.Length || f.entityPool[hostEntityId].id != hostEntityId)
                return "实体非法";
            var ab = GameMain.mainPlayer.controller.actionBuild;
            if (ab == null || ab.blueprintCopyTool == null) return "蓝图复制工具不可用";
            var copyTool = ab.blueprintCopyTool;

            var ids = new List<int>();
            if (!dispOnly) ids.Add(hostEntityId);
            int hostStorageId = f.entityPool[hostEntityId].storageId;
            if (hostStorageId > 0 && f.transport != null && f.transport.dispenserPool != null)
            {
                var pool = f.transport.dispenserPool;
                for (int i = 1; i < f.transport.dispenserCursor && i < pool.Length; i++)
                {
                    var d = pool[i];
                    if (d == null || d.id != i || d.storageId != hostStorageId) continue;
                    int de = d.entityId;
                    if (de > 0 && de < f.entityPool.Length && f.entityPool[de].id == de && !ids.Contains(de)) ids.Add(de);
                }
            }
            if (ids.Count == 0) return "没有可复制的实体（宿主没有配送器时用 all 参数）";

            copyTool.planet = planet;
            copyTool.factory = f;
            copyTool.selectedObjIds.Clear();
            for (int i = 0; i < ids.Count; i++) copyTool.selectedObjIds.Add(ids[i]);
            copyTool.selectReforms = false;
            copyTool.divideLineRad = BlueprintUtils.GetLongitudeRad(f.entityPool[hostEntityId].pos.normalized) - 0.01f;
            copyTool.blueprint = BlueprintData.CreateNew();
            bool ok = copyTool.GenerateBlueprintData();
            if (!ok) return "蓝图生成失败（选择集为空）";
            _bpCopied = copyTool.blueprint;
            NormalizeBlueprintGeometry(_bpCopied);
            var sb = new StringBuilder();
            sb.AppendLine("bpcopy ok ids=" + ids.Count + " [" + JoinInts(ids.ToArray()) + "]");
            sb.Append(DescribeBlueprint(_bpCopied));
            return sb.ToString();
        }

        private static string CmdBpPaste(string[] parts)
        {
            if (_bpCopied == null) return "先执行 bpcopy <hostEntityId>";
            PlanetData planet;
            PlanetFactory f = Factory(out planet);
            if (f == null) return "无工厂";
            var ab = GameMain.mainPlayer.controller.actionBuild;
            if (ab == null || ab.blueprintPasteTool == null) return "蓝图粘贴工具不可用";
            var tool = ab.blueprintPasteTool;
            var player = GameMain.mainPlayer;
            EnsurePasteToolState(tool);

            float dist = 20f;
            if (parts.Length > 1) float.TryParse(parts[1], out dist);
            var p = player.position;
            var up = p.normalized;
            var fwd = Vector3.ProjectOnPlane(player.forward, up).normalized;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.Cross(up, Vector3.right).normalized;
            var ground = planet.aux.Snap(p + fwd * dist, true);

            int targetHost = 0;
            if (parts.Length > 2) int.TryParse(parts[2], out targetHost);
            bool groundFromHost = targetHost > 0 && targetHost < f.entityPool.Length && f.entityPool[targetHost].id == targetHost;
            if (groundFromHost) ground = f.entityPool[targetHost].pos;

            tool.planet = planet;
            tool.factory = f;
            tool.blueprint = _bpCopied;
            tool.cursorValid = true;
            tool.castGroundPosSnapped = ground;
            tool.castGroundPos = ground;
            tool.cursorTarget = ground;
            tool.yaw = 0f;
            tool.anchorType = 0;
            tool.isDragging = false;
            tool.useReforms = false;
            tool.quickPaste = true;
            if (tool.dotsSnapped == null) tool.dotsSnapped = new Vector3[15];
            if (tool.bpGratBoxArr == null) tool.bpGratBoxArr = new BPGratBox[64];
            if (tool.bpGratBoxConditionArr == null) tool.bpGratBoxConditionArr = new IntVector4[64];

            var sb = new StringBuilder();
            sb.AppendLine("bppaste ground=" + ground.ToString("F2")
                          + (groundFromHost ? " (host " + targetHost + " 基座)" : "")
                          + " blueprint=" + _bpCopied.buildings.Length + "b cursorOffset=("
                          + _bpCopied.cursorOffset_x + "," + _bpCopied.cursorOffset_y + ")");
            tool.dotsSnapped[0] = BlueprintUtils.RecalculateCursorPos(ground, 0f, _bpCopied, 0, tool.segment);
            tool.dotsCursor = 1;
            BlueprintUtils.SnapTropic(ab, _bpCopied, tool.dotsSnapped, 1, 0f, tool.segment);
            var ctrl = GameMain.mainPlayer.controller;
            ctrl.cmd.state = 1;
            ctrl.cmd.target = ground;
            ctrl.cmd.test = ground;
            ctrl.cmd.stage = 0;
            tool.controller.cmd.stage = 0;
            tool.DeterminePreviewsPrestage(true);

            int hostPreviewIdx = FindHostPreviewIndex(tool);
            if (hostPreviewIdx >= 0)
            {
                var hp = tool.bpPool[hostPreviewIdx];
                var delta = ground - hp.lpos;
                if (delta.sqrMagnitude > 0.25f)
                {
                    tool.dotsSnapped[0] += delta;
                    tool.DeterminePreviewsPrestage(true);
                    sb.AppendLine("aim adjust delta=" + delta.ToString("F2"));
                }
            }

            int okp = 0, bad = 0;
            for (int i = 0; i < tool.bpCursor && i < tool.bpPool.Length; i++)
            {
                var bp = tool.bpPool[i];
                if (bp == null) continue;
                sb.AppendLine("  preview[" + i + "] item=" + (bp.item != null ? bp.item.ID : 0)
                              + " cond=" + bp.condition + " lpos=" + bp.lpos.ToString("F2")
                              + (bp.input != null ? " inputItem=" + (bp.input.item != null ? bp.input.item.ID : 0) : "")
                              + (bp.inputObjId != 0 ? " inputObjId=" + bp.inputObjId : ""));
                if (bp.condition == EBuildCondition.Ok) okp++; else bad++;
            }
            sb.AppendLine("previews: ok=" + okp + " other=" + bad + " bpCursor=" + tool.bpCursor);

            var existed = new HashSet<int>();
            int beforeCursor = f.entityCursor;
            for (int i = 0; i < beforeCursor && i < f.entityPool.Length; i++)
                if (f.entityPool[i].id == i) existed.Add(i);

            try { tool.UpdateCollidersForCursor(); } catch { }
            try { tool.ActiveColliders(ab.model); } catch (Exception ex) { sb.AppendLine("ActiveColliders ex: " + ex.Message); }
            bool condOk = tool.CheckBuildConditions();
            try { tool.DeactiveColliders(ab.model); } catch { }
            sb.AppendLine("CheckBuildConditions=" + condOk);
            for (int i = 0; i < tool.bpCursor && i < tool.bpPool.Length; i++)
            {
                var bp = tool.bpPool[i];
                if (bp == null) continue;
                sb.AppendLine("  post-cond[" + i + "] item=" + (bp.item != null ? bp.item.ID : 0)
                              + " cond=" + bp.condition + " objId=" + bp.objId
                              + (bp.inputObjId != 0 ? " inputObjId=" + bp.inputObjId : "")
                              + (bp.input != null ? " inputPrev" : ""));
            }
            tool.CreatePrebuilds();

            int built = 0, fail = 0;
            for (int i = 0; i < tool.bpCursor && i < tool.bpPool.Length; i++)
            {
                var bp = tool.bpPool[i];
                if (bp == null || bp.objId >= 0) continue;
                if (bp.condition != EBuildCondition.Ok && bp.condition != EBuildCondition.NotEnoughItem)
                {
                    fail++;
                    continue;
                }
                try
                {
                    f.BuildFinally(player, -bp.objId, autoRefresh: false, flattenTerrain: false);
                    built++;
                }
                catch (Exception ex)
                {
                    fail++;
                    sb.AppendLine("build ex: " + ex.GetType().Name + " " + ex.Message);
                }
            }
            sb.AppendLine("build: built=" + built + " skipped/failed=" + fail);
            try { planet.physics.SetPlanetPhysicsColliderDirty(); } catch { }

            int found = 0;
            for (int i = 0; i < f.entityCursor && i < f.entityPool.Length; i++)
            {
                if (f.entityPool[i].id != i || existed.Contains(i)) continue;
                var e = f.entityPool[i];
                if (e.protoId <= 0) continue;
                found++;
                sb.AppendLine("new entity=" + i + " proto=" + e.protoId + " storage=" + e.storageId
                              + " asm=" + e.assemblerId + " disp=" + e.dispenserId + " pos=" + e.pos.ToString("F2"));
                if (e.dispenserId > 0 && f.transport != null && f.transport.dispenserPool != null)
                {
                    var d = f.transport.dispenserPool[e.dispenserId];
                    if (d != null)
                    {
                        sb.AppendLine("  dispenser id=" + d.id + " storageId=" + d.storageId
                                      + " idle=" + d.idleCourierCount + " filter=" + d.filter
                                      + " mode=" + d.storageMode);
                        if (d.storageId > 0)
                        {
                            for (int j = 0; j < f.entityCursor && j < f.entityPool.Length; j++)
                            {
                                if (f.entityPool[j].id != j || j == i) continue;
                                if (f.entityPool[j].storageId != d.storageId) continue;
                                sb.AppendLine("  possible host entity=" + j + " proto=" + f.entityPool[j].protoId
                                              + " asm=" + f.entityPool[j].assemblerId);
                            }
                            try { f.transport.RefreshDispenserTraffic(d.id); } catch { }
                        }
                    }
                }
            }
            if (found == 0) sb.AppendLine("（未发现新实体：可能被覆盖或条件失败，检查上方预览状态）");
            return sb.ToString();
        }

        private static void EnsurePasteToolState(BuildTool_BlueprintPaste tool)
        {
            try
            {
                var t = typeof(BuildTool_BlueprintPaste);
                var f1 = AccessTools.Field(t, "highlightItems");
                if (f1 != null && f1.GetValue(tool) == null) f1.SetValue(tool, new Dictionary<int, uint>());
                var f2 = AccessTools.Field(t, "reformGridIds");
                if (f2 != null && f2.GetValue(tool) == null) f2.SetValue(tool, new HashSet<int>());
                var f3 = AccessTools.Field(t, "tmpModLevel");
                if (f3 != null && f3.GetValue(tool) == null) f3.SetValue(tool, new Dictionary<int, int>());
            }
            catch (Exception ex)
            {
                Log.Warn("[Dev] 粘贴工具字段初始化失败：" + ex.Message);
            }
        }

        private static int FindHostPreviewIndex(BuildTool_BlueprintPaste tool)
        {
            if (_bpCopied == null || _bpCopied.buildings == null || _bpCopied.buildings.Length == 0) return -1;
            int hostItemId = _bpCopied.buildings[0].itemId;
            for (int i = 0; i < tool.bpCursor && i < tool.bpPool.Length; i++)
            {
                var bp = tool.bpPool[i];
                if (bp == null || bp.item == null) continue;
                if (bp.item.ID == hostItemId && bp.desc != null && !bp.desc.isDispenser) return i;
            }
            return -1;
        }

        /// <summary>测试辅助：把蓝图偏移归一到以第 0 个建筑为原点，并重算 area 宽高/光标偏移，
        /// 使直连粘贴管线与真实 UI 复制产物的一致性更好（真实 UI 的 divideLineRad 由框选过程给出）。</summary>
        private static void NormalizeBlueprintGeometry(BlueprintData bp)
        {
            if (bp == null || bp.buildings == null || bp.buildings.Length == 0) return;
            float dx = bp.buildings[0].localOffset_x;
            float dy = bp.buildings[0].localOffset_y;
            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < bp.buildings.Length; i++)
            {
                var b = bp.buildings[i];
                if (b == null) continue;
                b.localOffset_x -= dx;
                b.localOffset_y -= dy;
                if (b.localOffset_x < minX) minX = b.localOffset_x;
                if (b.localOffset_x > maxX) maxX = b.localOffset_x;
                if (b.localOffset_y < minY) minY = b.localOffset_y;
                if (b.localOffset_y > maxY) maxY = b.localOffset_y;
            }
            if (bp.areas != null && bp.areas.Length > 0)
            {
                int w = Mathf.RoundToInt(maxX - minX) + 1;
                int h = Mathf.RoundToInt(maxY - minY) + 1;
                bp.areas[0].width = w;
                bp.areas[0].height = h;
                bp.dragBoxSize_x = w;
                bp.dragBoxSize_y = h;
                bp.cursorOffset_x = Mathf.RoundToInt(w * 0.5f - 0.01f);
                bp.cursorOffset_y = Mathf.RoundToInt(h * 0.5f - 0.01f);
                bp.cursorTargetArea = 0;
                bp.primaryAreaIdx = 0;
            }
        }

        private static string CmdBpStrip()
        {
            if (_bpCopied == null || _bpCopied.buildings == null) return "无已复制蓝图";
            int n = 0;
            for (int i = 0; i < _bpCopied.buildings.Length; i++)
            {
                var b = _bpCopied.buildings[i];
                if (b == null) continue;
                var item = LDB.items.Select((int)b.itemId);
                if (item != null && item.prefabDesc != null && item.prefabDesc.isDispenser && b.inputObj != null)
                {
                    b.inputObj = null;
                    b.inputFromSlot = 0;
                    b.inputToSlot = 0;
                    n++;
                }
            }
            return "bpstrip：已清空 " + n + " 个配送器的宿主引用（模拟外部/旧蓝图）\n" + DescribeBlueprint(_bpCopied);
        }

        private static string DescribeBlueprint(BlueprintData bp)
        {
            var sb = new StringBuilder();
            if (bp == null) return "blueprint=null\n";
            sb.AppendLine("blueprint: buildings=" + (bp.buildings != null ? bp.buildings.Length : 0)
                          + " areas=" + (bp.areas != null ? bp.areas.Length : 0)
                          + " primaryArea=" + bp.primaryAreaIdx
                          + " dragBox=" + bp.dragBoxSize_x + "x" + bp.dragBoxSize_y);
            if (bp.buildings == null) return sb.ToString();
            for (int i = 0; i < bp.buildings.Length; i++)
            {
                var b = bp.buildings[i];
                if (b == null) continue;
                var item = LDB.items.Select((int)b.itemId);
                string name = item != null ? item.name : "?";
                string link = "";
                if (b.inputObj != null)
                {
                    int idx = b.inputObj.index;
                    link = " inputObj=#" + idx + " fromSlot=" + b.inputFromSlot + " toSlot=" + b.inputToSlot;
                }
                sb.AppendLine("  b" + i + " item=" + b.itemId + "(" + name + ") area=" + b.areaIndex
                              + " off=(" + b.localOffset_x.ToString("F2") + "," + b.localOffset_y.ToString("F2") + "," + b.localOffset_z.ToString("F2") + ")"
                              + " recipe=" + b.recipeId + " filter=" + b.filterId + link);
            }
            return sb.ToString();
        }

        private static string CmdDeliverOn()
        {
            var p = GameMain.mainPlayer;
            if (p?.deliveryPackage == null) return "无配送背包";
            p.deliveryPackage.unlocked = true;
            p.deliveryPackage.enable = true;
            return "玩家配送已开启 unlocked=" + p.deliveryPackage.unlocked + " enable=" + p.deliveryPackage.enable
                 + " 物品格=" + p.deliveryPackage.activeCount;
        }
    }
}
