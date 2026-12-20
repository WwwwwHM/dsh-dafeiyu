using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using Dafeiyu.Stardew.Core;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Util;

namespace Dafeiyu.Stardew;

/// <summary>大肥鱼 · 星露谷小农夫：SMAPI 模组入口。</summary>
public sealed class ModEntry : Mod
{
    internal static ModEntry Instance { get; private set; } = null!;
    private static readonly HashSet<string> WarnedOnce = new();

    private PetEngine _pet = null!;
    private EventLog _log = null!;
    private AutoFarmer _farmer = null!;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _lastControlPoll, _lastPetTick, _lastStateWrite;
    private bool _started;

    internal static void Log(string text, LogLevel level = LogLevel.Info)
    {
        try { Instance?.Monitor.Log(text, level); } catch { }
    }

    internal static void LogOnce(string key, string text, LogLevel level = LogLevel.Info)
    {
        if (WarnedOnce.Add(key)) Log(text, level);
    }

    public override void Entry(IModHelper helper)
    {
        Instance = this;
        AppPaths.EnsureDir();
        _log = new EventLog();
        _log.AttachSink((kind, text, major) => Monitor.Log($"[{kind}] {text}", major ? LogLevel.Info : LogLevel.Debug));
        _pet = new PetEngine();
        _pet.AttachLog(_log);
        _farmer = new AutoFarmer(this, _pet, _log);

        try
        {
            var harmony = new Harmony(ModManifest.UniqueID);
            VirtualInput.Apply(harmony);
            FishTailPatch.Apply(harmony);
            FishingAssistant.Apply(harmony);
            Monitor.Log("Virtual keyboard + fish tail + auto fishing patches applied.", LogLevel.Trace);
        }
        catch (Exception ex)
        {
            Monitor.Log("Harmony patch failed: " + ex, LogLevel.Error);
            _log.Add("error", "虚拟键盘补丁失败：" + ex.Message);
        }

        helper.Events.GameLoop.GameLaunched += OnGameLaunched;
        helper.Events.Content.AssetRequested += OnAssetRequested;
        helper.Events.GameLoop.SaveLoaded += (_, _) => { _farmer.OnSaveLoaded(); WriteState(); MaybeDumpFarmerTextures(); MaybeDumpEventData(); MaybeDumpQuestData(); };
        helper.Events.GameLoop.DayStarted += (_, _) => { _farmer.OnDayStarted(); WriteState(); };
        helper.Events.GameLoop.DayEnding += (_, _) => { _farmer.OnDayEnding(); };
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => { _farmer.OnReturnedToTitle(); WriteState(); };
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.Input.ButtonPressed += OnButtonPressed;

        Monitor.Log($"Dafeiyu.Stardew {ModManifest.Version} loaded. Data dir: {AppPaths.Dir}", LogLevel.Info);
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        FishTailRenderer.Load(Helper);
        EnsureBackgroundRunning();
        PollControl();
        _farmer.OnReturnedToTitle();
        WriteState();
        Monitor.Log("Dafeiyu.Stardew ready: waiting for title screen / save.", LogLevel.Info);
    }

    // ------------------------------------------------------------------
    // 农夫外观素材：用 SMAPI 的图片补丁把自定义的大肥鱼发型/上衣写进农夫贴图
    // ------------------------------------------------------------------

    private void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        FishLookAssets.Apply(e, Helper);
    }

    private bool _dumpedTextures;

    /// <summary>调试用：如果数据目录里有 dump_farmer_textures.flag，就把原版农夫贴图导出成 .rgba 方便分析布局。</summary>
    private void MaybeDumpFarmerTextures()
    {
        if (_dumpedTextures) return;
        try
        {
            string flag = Path.Combine(AppPaths.Dir, "dump_farmer_textures.flag");
            if (!File.Exists(flag)) return;
            _dumpedTextures = true;
            string dir = Path.Combine(AppPaths.Dir, "texdump");
            Directory.CreateDirectory(dir);
            var names = new[]
            {
                "Characters/Farmer/hairstyles", "Characters/Farmer/hairstyles2", "Characters/Farmer/shirts",
                "Characters/Farmer/pants", "Characters/Farmer/farmer_girl_base", "Characters/Farmer/farmer_base",
                "Characters/Farmer/hats", "Characters/Farmer/accessories",
            };
            var dims = new List<string>();
            foreach (var name in names)
            {
                try
                {
                    var tex = Game1.content.Load<Texture2D>(name);
                    var data = new Color[tex.Width * tex.Height];
                    tex.GetData(data);
                    var bytes = new byte[data.Length * 4];
                    for (int i = 0; i < data.Length; i++)
                    {
                        bytes[i * 4] = data[i].R; bytes[i * 4 + 1] = data[i].G; bytes[i * 4 + 2] = data[i].B; bytes[i * 4 + 3] = data[i].A;
                    }
                    string fn = name.Replace("Characters/Farmer/", "") + ".rgba";
                    File.WriteAllBytes(Path.Combine(dir, fn), bytes);
                    dims.Add($"{{\"name\":\"{name}\",\"file\":\"{fn}\",\"w\":{tex.Width},\"h\":{tex.Height}}}");
                    Log($"[dump] {name}: {tex.Width}x{tex.Height}", LogLevel.Info);
                }
                catch (Exception ex)
                {
                    dims.Add($"{{\"name\":\"{name}\",\"error\":\"{ex.Message.Replace("\"", "'")}\"}}");
                    Log($"[dump] {name} failed: {ex.Message}", LogLevel.Warn);
                }
            }
            var p = Game1.player;
            if (p != null)
            {
                try
                {
                    int hair = p.getHair();
                    var meta = Farmer.GetHairStyleMetadata(hair);
                    string info = $"hair={hair} meta={(meta != null ? $"tex={meta.texture?.Name} {meta.texture?.Width}x{meta.texture?.Height} tile=({meta.tileX},{meta.tileY}) uniqueLeft={meta.usesUniqueLeftSprite}" : "null")} hairSheet={FarmerRenderer.hairStylesTexture?.Width}x{FarmerRenderer.hairStylesTexture?.Height}";
                    p.GetDisplayShirt(out var shirtTex, out var shirtIndex);
                    info += $"\nshirtId={p.GetShirtId()} tex={shirtTex?.Name} {shirtTex?.Width}x{shirtTex?.Height} index={shirtIndex}";
                    p.GetDisplayPants(out var pantsTex, out var pantsIndex);
                    info += $"\npantsId={p.GetPantsId()} tex={pantsTex?.Name} {pantsTex?.Width}x{pantsTex?.Height} index={pantsIndex}";
                    try { info += "\nhairMetaKeys=" + string.Join(",", Farmer.GetHairStyleMetadataFile().Keys.OrderBy(k => k)); } catch { }
                    try { info += "\nallHairIndices=" + string.Join(",", Farmer.GetAllHairstyleIndices()); } catch { }
                    File.WriteAllText(Path.Combine(dir, "player.txt"), info);
                    Log("[dump] " + info.Replace("\n", " | "), LogLevel.Info);
                }
                catch (Exception ex) { Log("[dump] player info failed: " + ex.Message, LogLevel.Warn); }
            }
            File.WriteAllText(Path.Combine(dir, "dims.json"), "[" + string.Join(",", dims) + "]");
            try { File.Delete(flag); } catch { }
        }
        catch (Exception ex)
        {
            Log("MaybeDumpFarmerTextures failed: " + ex.Message, LogLevel.Warn);
        }
    }

    /// <summary>调试用：数据目录里有 dump_events.flag 时，把几个地图的事件脚本导出到 data/evdump 方便排查剧情脚本。</summary>
    private void MaybeDumpEventData()
    {
        try
        {
            string flag = Path.Combine(AppPaths.Dir, "dump_events.flag");
            if (!File.Exists(flag)) return;
            string dir = Path.Combine(AppPaths.Dir, "evdump");
            Directory.CreateDirectory(dir);
            foreach (var asset in new[] { "Data/Events/Town", "Data/Events/CommunityCenter", "Data/Events/Forest", "Data/Events/WizardHouse", "Data/Events/BusStop", "Data/Events/Mountain", "Data/Events/Farm" })
            {
                try
                {
                    var d = Game1.content.Load<Dictionary<string, string>>(asset);
                    var sb = new System.Text.StringBuilder();
                    foreach (var kv in d) sb.Append("=== ").Append(kv.Key).Append(" ===\n").Append(kv.Value).Append("\n\n");
                    File.WriteAllText(Path.Combine(dir, asset.Replace("Data/Events/", "") + ".txt"), sb.ToString());
                }
                catch (Exception ex) { Monitor.Log("[dump] " + asset + " failed: " + ex.Message, LogLevel.Warn); }
            }
            File.Delete(flag);
        }
        catch (Exception ex) { Monitor.Log("[dump] events failed: " + ex.Message, LogLevel.Warn); }
    }

    /// <summary>调试用：数据目录里有 dump_quests.flag 时，导出任务/商店/配方等原版数据与当前任务状态到 data/questdump。</summary>
    private void MaybeDumpQuestData()
    {
        try
        {
            string flag = Path.Combine(AppPaths.Dir, "dump_quests.flag");
            if (!File.Exists(flag)) return;
            string dir = Path.Combine(AppPaths.Dir, "questdump");
            Directory.CreateDirectory(dir);
            var jopts = new JsonSerializerOptions { WriteIndented = true, IncludeFields = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            void DumpDict(string asset, string file)
            {
                try
                {
                    var d = Game1.content.Load<Dictionary<string, string>>(asset);
                    File.WriteAllText(Path.Combine(dir, file), JsonSerializer.Serialize(d, jopts));
                    Monitor.Log($"[dump] {asset}: {d.Count} entries", LogLevel.Info);
                }
                catch (Exception ex) { Monitor.Log("[dump] " + asset + " failed: " + ex.Message, LogLevel.Warn); }
            }
            DumpDict("Data/Quests", "quests.json");
            void DumpObj<T>(string asset, string file) where T : class
            {
                try
                {
                    var d = Game1.content.Load<T>(asset);
                    File.WriteAllText(Path.Combine(dir, file), JsonSerializer.Serialize(d, jopts));
                    Monitor.Log($"[dump] {asset}: ok", LogLevel.Info);
                }
                catch (Exception ex) { Monitor.Log("[dump] " + asset + " failed: " + ex.Message, LogLevel.Warn); }
            }
            DumpObj<Dictionary<string, StardewValley.GameData.SpecialOrders.SpecialOrderData>>("Data/SpecialOrders", "special_orders.json");
            DumpObj<Dictionary<string, StardewValley.GameData.Shops.ShopData>>("Data/Shops", "shops.json");
            DumpObj<Dictionary<string, StardewValley.GameData.Weapons.WeaponData>>("Data/Weapons", "weapons.json");
            DumpDict("Data/CraftingRecipes", "crafting_recipes.json");
            DumpDict("Data/Fish", "fish.json");
            DumpDict("Data/mail", "mail.json");
            try
            {
                var p = Game1.player;
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"date={Game1.year}/{Game1.season}/{Game1.dayOfMonth} time={Game1.timeOfDay} money={p.Money} mineLowest={MineShaft.lowestLevelReached} deepest={p.deepestMineLevel}");
                sb.AppendLine($"skill: farming={p.FarmingLevel} mining={p.MiningLevel} combat={p.CombatLevel} foraging={p.ForagingLevel} fishing={p.FishingLevel}");
                sb.AppendLine($"questOfTheDay==null? {Game1.questOfTheDay == null}");
                if (Game1.questOfTheDay != null)
                {
                    var q = Game1.questOfTheDay;
                    sb.AppendLine($"qotd type={q.GetType().Name} id={q.id.Value} accepted={q.accepted.Value} completed={q.completed.Value} money={q.moneyReward.Value} title={q.questTitle} objective={q.currentObjective}");
                }
                sb.AppendLine("--- questLog ---");
                foreach (var q in p.questLog)
                {
                    sb.Append($"type={q.GetType().Name} id={q.id.Value} qt={q.questType.Value} completed={q.completed.Value} accepted={q.accepted.Value} daily={q.dailyQuest.Value} money={q.moneyReward.Value} daysLeft={q.daysLeft.Value} next=[{string.Join(",", q.nextQuests)}] title={q.questTitle} obj={q.currentObjective}");
                    if (q is StardewValley.Quests.ItemDeliveryQuest idq) sb.Append($" target={idq.target.Value} item={idq.ItemId.Value} num={idq.number.Value}");
                    if (q is StardewValley.Quests.SocializeQuest sq) sb.Append($" whoToGreet=[{string.Join(",", sq.whoToGreet)}] total={sq.total.Value}");
                    if (q is StardewValley.Quests.CraftingQuest cq) sb.Append($" itemId={cq.ItemId.Value}");
                    if (q is StardewValley.Quests.GoSomewhereQuest gq) sb.Append($" where={gq.whereToGo.Value}");
                    if (q is StardewValley.Quests.SlayMonsterQuest mq) sb.Append($" monster={mq.monsterName.Value} kill={mq.numberKilled.Value}/{mq.numberToKill.Value} target={mq.target.Value}");
                    if (q is StardewValley.Quests.ResourceCollectionQuest rq) sb.Append($" res={rq.ItemId.Value} got={rq.numberCollected.Value}/{rq.number.Value} target={rq.target.Value}");
                    if (q is StardewValley.Quests.FishingQuest fq) sb.Append($" fish={fq.ItemId.Value} got={fq.numberFished.Value}/{fq.numberToFish.Value} target={fq.target.Value}");
                    sb.AppendLine();
                }
                sb.AppendLine("--- specialOrders (team) ---");
                foreach (var so in p.team.specialOrders)
                    sb.AppendLine($"key={so.questKey.Value} state={so.questState.Value} name={so.GetName()} daysLeft={so.GetDaysLeft()} objectives=[{string.Join(" | ", so.GetObjectiveDescriptions())}]");
                sb.AppendLine("--- availableSpecialOrders ---");
                foreach (var so in p.team.availableSpecialOrders)
                    sb.AppendLine($"key={so.questKey.Value} type={so.orderType.Value} name={so.GetName()} days={so.GetDaysLeft()} requester={so.requester.Value} objectives=[{string.Join(" | ", so.GetObjectiveDescriptions())}] seed={so.generationSeed.Value}");
                sb.AppendLine($"acceptedSpecialOrderTypes=[{string.Join(",", p.team.acceptedSpecialOrderTypes)}] boardUnlocked={StardewValley.SpecialOrders.SpecialOrder.IsSpecialOrdersBoardUnlocked()}");
                sb.AppendLine("--- Town actions ---");
                try
                {
                    var town = Game1.getLocationFromName("Town");
                    var map = town.Map;
                    for (int li = 0; li < map.Layers.Count; li++)
                    {
                        var layer = map.Layers[li];
                        for (int y = 0; y < layer.LayerHeight; y++)
                            for (int x = 0; x < layer.LayerWidth; x++)
                            {
                                string a = town.doesTileHaveProperty(x, y, "Action", layer.Id);
                                if (!string.IsNullOrEmpty(a) && (a.IndexOf("Billboard", StringComparison.OrdinalIgnoreCase) >= 0 || a.IndexOf("SpecialOrders", StringComparison.OrdinalIgnoreCase) >= 0 || a.IndexOf("Quest", StringComparison.OrdinalIgnoreCase) >= 0 || a.IndexOf("Shake", StringComparison.OrdinalIgnoreCase) >= 0))
                                    sb.AppendLine($"Action {layer.Id} ({x},{y}) = {a}");
                                string t = town.doesTileHaveProperty(x, y, "TouchAction", layer.Id);
                                if (!string.IsNullOrEmpty(t) && (t.IndexOf("Billboard", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("SpecialOrders", StringComparison.OrdinalIgnoreCase) >= 0))
                                    sb.AppendLine($"TouchAction {layer.Id} ({x},{y}) = {t}");
                            }
                    }
                }
                catch (Exception ex) { sb.AppendLine("town actions err: " + ex.Message); }
                sb.AppendLine("--- NPCs now ---");
                try
                {
                    foreach (var loc in Game1.locations)
                    {
                        foreach (var c in loc.characters)
                            if (c != null) sb.AppendLine($"loc={loc.NameOrUniqueName} npc={c.Name} tile={c.TilePoint.X},{c.TilePoint.Y}");
                    }
                }
                catch (Exception ex) { sb.AppendLine("npcs err: " + ex.Message); }
                sb.AppendLine("--- Player rolls ---");
                sb.AppendLine($"hasRustyKey={p.hasRustyKey} hasSkullKey={p.hasSkullKey} hasMagnifyingGlass={p.hasMagnifyingGlass} acceptedDaily={p.acceptedDailyQuest.Value}");
                sb.AppendLine($"eventsSeen=[{string.Join(",", p.eventsSeen)}]");
                File.WriteAllText(Path.Combine(dir, "runtime.txt"), sb.ToString());
            }
            catch (Exception ex) { Monitor.Log("[dump] runtime failed: " + ex.Message, LogLevel.Warn); }
            try { File.Delete(flag); } catch { }
        }
        catch (Exception ex) { Monitor.Log("[dump] quest data failed: " + ex.Message, LogLevel.Warn); }
    }

    private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        if (e.Button == SButton.F8)
        {
            _farmer.ToggleHotkey();
            WriteState();
        }
    }

    private static readonly DummyInputSimulator DummySimulator = new();
    private static System.Reflection.FieldInfo? _inputSimulatorField;
    private static bool _bgLogged;

    /// <summary>
    /// 让星露谷在窗口失焦 / 被别的窗口挡住时也继续运转：默认设置 pauseWhenOutOfFocus=true 会让时间与整个世界冻结（看起来像在发呆），
    /// 而按键处理又要求 IsActive 或 inputSimulator 非空——这里把选项关掉并挂一个什么都不做的 inputSimulator（虚拟键盘补丁照常生效）。
    /// </summary>
    private void EnsureBackgroundRunning()
    {
        try
        {
            if (Game1.options != null && Game1.options.pauseWhenOutOfFocus)
                Game1.options.pauseWhenOutOfFocus = false;
            if (Context.IsWorldReady)
            {
                _inputSimulatorField ??= typeof(Game1).GetField("inputSimulator", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                if (_inputSimulatorField == null)
                {
                    if (!_bgLogged) { _bgLogged = true; Monitor.Log("inputSimulator field not found; background input may be limited.", LogLevel.Warn); }
                    return;
                }
                if (_inputSimulatorField.GetValue(null) == null)
                {
                    _inputSimulatorField.SetValue(null, DummySimulator);
                    if (!_bgLogged) { _bgLogged = true; Monitor.Log("Background running enabled (pauseWhenOutOfFocus=false, inputSimulator attached).", LogLevel.Info); }
                }
            }
        }
        catch (Exception ex)
        {
            LogOnce("bg", "EnsureBackgroundRunning error: " + ex.Message, LogLevel.Warn);
        }
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        try
        {
            EnsureBackgroundRunning();
            double now = _clock.Elapsed.TotalSeconds;
            if (now - _lastControlPoll >= 0.35)
            {
                _lastControlPoll = now;
                PollControl();
            }
            if (now - _lastPetTick >= 1.0)
            {
                _lastPetTick = now;
                bool running = _farmer.IsEnabled && Context.IsWorldReady && _farmer.Mode is not ("sleeping" or "title" or "loading" or "paused");
                _pet.Tick(running);
            }
            _farmer.Tick();
            if (now - _lastStateWrite >= 0.3)
            {
                _lastStateWrite = now;
                WriteState();
            }
        }
        catch (Exception ex)
        {
            LogOnce("tick:" + ex.GetType().Name, "UpdateTicked error: " + ex, LogLevel.Error);
        }
    }

    private void PollControl()
    {
        try
        {
            bool exists = File.Exists(AppPaths.ControlFile);
            var c = ControlReader.Read() ?? new ControlState();
            _farmer.SetControl(c, _farmer.HotkeyPaused, exists);
        }
        catch (Exception ex)
        {
            LogOnce("control", "PollControl error: " + ex.Message, LogLevel.Warn);
        }
    }

    private void WriteState()
    {
        try
        {
            var c = ControlReader.Read() ?? new ControlState();
            var state = SnapshotBuilder.Build(_pet, _farmer, _log, c, _farmer.IsEnabled, _farmer.HotkeyPaused, _farmer.ControlConnected);
            var json = JsonSerializer.Serialize(state, JsonOpts.Pretty);
            AppPaths.WriteAtomic(AppPaths.StateFile, json);
        }
        catch (Exception ex)
        {
            LogOnce("state", "WriteState error: " + ex.Message, LogLevel.Warn);
        }
    }
}

/// <summary>供失焦/后台运行时满足「IsActive 或 inputSimulator 非空」的按键门控；不修改任何按键状态。</summary>
internal sealed class DummyInputSimulator : IInputSimulator
{
    public void SimulateInput(ref bool actionButtonPressed, ref bool switchToolButtonPressed, ref bool useToolButtonPressed, ref bool useToolButtonReleased, ref bool addItemToInventoryButtonPressed, ref bool cancelButtonPressed, ref bool moveUpPressed, ref bool moveRightPressed, ref bool moveLeftPressed, ref bool moveDownPressed, ref bool moveUpReleased, ref bool moveRightReleased, ref bool moveLeftReleased, ref bool moveDownReleased, ref bool moveUpHeld, ref bool moveRightHeld, ref bool moveLeftHeld, ref bool moveDownHeld)
    {
    }
}
