using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Dafeiyu.Core;

public static class SnapshotBuilder
{
    public const string ModVersion = "0.2.0";

    public static Dictionary<string, object?> Build(
        PetEngine pet,
        AutoPilot pilot,
        EventLog log,
        ControlState control,
        bool effectiveEnabled,
        bool hotkeyPaused,
        bool controlConnected)
    {
        var p = pet.Profile;
        var root = new Dictionary<string, object?>
        {
            ["timestamp"] = DateTime.Now.ToString("O"),
            ["modVersion"] = ModVersion,
            ["enabled"] = effectiveEnabled,
            ["paused"] = !effectiveEnabled,
            ["hotkeyPaused"] = hotkeyPaused,
            ["speed"] = control.Speed ?? "normal",
            ["selectedCharacter"] = control.Character ?? "random",
            ["controlConnected"] = controlConnected,
            ["mode"] = pilot.Mode,
            ["inCombat"] = pilot.InCombat,
            ["thought"] = pilot.Thought,
            ["statusLine"] = pilot.StatusLine,
            ["roomLabel"] = pilot.CurrentRoomLabel,
            ["pet"] = BuildPet(p, pilot, effectiveEnabled),
            ["lastEvents"] = log.Recent(30),
            ["diary"] = log.Recent(30).Where(e => e.Major).Select(e => new Dictionary<string, object?>
            {
                ["time"] = e.Time,
                ["kind"] = e.Kind,
                ["text"] = e.Text
            }).ToList(),
        };

        try
        {
            var runState = RunManager.Instance.DebugOnlyGetState();
            var me = runState != null ? LocalContext.GetMe(runState) : null;
            if (runState != null && me != null)
            {
                root["run"] = BuildRun(runState, me);
                var combat = BuildCombat(runState, me);
                if (combat != null) root["combat"] = combat;
            }
        }
        catch (Exception ex)
        {
            root["snapshotError"] = ex.Message;
        }
        return root;
    }

    private static Dictionary<string, object?> BuildPet(PetProfile p, AutoPilot pilot, bool enabled)
    {
        double nowSec = DateTime.Now.TimeOfDay.TotalSeconds;
        return new Dictionary<string, object?>
        {
            ["name"] = p.Name,
            ["level"] = p.Level,
            ["stage"] = PetEngine.StageName(p.Level),
            ["xp"] = Math.Round(p.Xp, 1),
            ["xpToNext"] = PetEngine.XpToNext(p.Level),
            ["totalXp"] = p.TotalXp,
            ["weightKg"] = PetEngine.WeightKg(p),
            ["fatness"] = Math.Round(PetEngine.Fatness(p), 1),
            ["fullness"] = Math.Round(p.Fullness, 1),
            ["mood"] = Math.Round(p.Mood, 1),
            ["status"] = pilot.InCombat && enabled && p.Fullness >= 22 ? "正在和怪物搏斗" : pilot.Mode == "paused" ? "在打盹" : petStatusSafe(p),
            ["hungry"] = p.Fullness < 25,
            ["feedCooldown"] = p.FeedCooldownRemaining,
            ["wins"] = p.Wins,
            ["losses"] = p.Losses,
            ["runs"] = p.Runs,
            ["feeds"] = p.Feeds,
            ["pets"] = p.Pets,
            ["bestFloor"] = p.BestFloor,
            ["bestAct"] = p.BestAct,
            ["currentStreak"] = p.CurrentStreak,
            ["bestStreak"] = p.BestStreak,
            ["totalCardsPlayed"] = p.TotalCardsPlayed,
            ["totalDamageDealt"] = p.TotalDamageDealt,
            ["totalKills"] = p.TotalKills,
            ["totalPlaySeconds"] = Math.Round(p.TotalPlaySeconds),
            ["createdAt"] = p.CreatedAt
        };
    }

    private static string petStatusSafe(PetProfile p)
    {
        if (p.Fullness < 22) return "饿得咕咕叫";
        if (p.Mood >= 80) return "开心地吐泡泡";
        if (p.Mood < 40) return "有点闷闷不乐";
        return "悠闲地游来游去";
    }

    private static Dictionary<string, object?> BuildRun(RunState rs, Player me)
    {
        string actName = "";
        try { actName = GameUtil.Loc(rs.Act.Title, ""); } catch { }
        var pcs = me.PlayerCombatState;

        var relics = new List<Dictionary<string, object?>>();
        try
        {
            foreach (var r in me.Relics)
            {
                relics.Add(new Dictionary<string, object?>
                {
                    ["id"] = r.Id.Entry,
                    ["name"] = GameUtil.RelicName(r),
                    ["rarity"] = r.Rarity.ToString()
                });
            }
        }
        catch { }

        var potions = new List<Dictionary<string, object?>>();
        try
        {
            foreach (var potion in me.PotionSlots)
            {
                if (potion == null)
                {
                    potions.Add(new Dictionary<string, object?> { ["empty"] = true, ["name"] = "空药水栏" });
                }
                else
                {
                    potions.Add(new Dictionary<string, object?>
                    {
                        ["empty"] = false,
                        ["id"] = potion.Id.Entry,
                        ["name"] = GameUtil.PotionName(potion),
                        ["rarity"] = potion.Rarity.ToString()
                    });
                }
            }
        }
        catch { }

        var deckGroups = new List<Dictionary<string, object?>>();
        try
        {
            var grouped = me.Deck.Cards
                .GroupBy(c => new { c.Id.Entry, c.IsUpgraded })
                .Select(g => new
                {
                    Id = g.Key.Entry,
                    Upgraded = g.Key.IsUpgraded,
                    Count = g.Count(),
                    Card = g.First()
                })
                .OrderByDescending(g => RankType(g.Card.Type))
                .ThenBy(g => SafeCost(g.Card))
                .ThenBy(g => GameUtil.CardName(g.Card))
                .ToList();
            foreach (var g in grouped)
            {
                deckGroups.Add(new Dictionary<string, object?>
                {
                    ["id"] = g.Id,
                    ["name"] = GameUtil.CardName(g.Card),
                    ["type"] = GameUtil.CardTypeName(g.Card.Type),
                    ["typeRaw"] = g.Card.Type.ToString(),
                    ["cost"] = SafeCost(g.Card),
                    ["upgraded"] = g.Upgraded,
                    ["count"] = g.Count,
                    ["rarity"] = g.Card.Rarity.ToString(),
                    ["desc"] = Shorten(GameUtil.CardDesc(g.Card), 95)
                });
            }
        }
        catch { }

        int incoming = 0;
        try { incoming = CardEvaluator.EstimateIncoming(CombatManager.Instance.DebugOnlyGetState()!, me); } catch { }

        string roomType = "";
        try { roomType = rs.CurrentRoom?.RoomType.ToString() ?? ""; } catch { }

        var run = new Dictionary<string, object?>
        {
            ["active"] = true,
            ["characterId"] = me.Character.Id.Entry,
            ["characterName"] = GameUtil.CharacterName(me),
            ["ascension"] = rs.AscensionLevel,
            ["act"] = rs.CurrentActIndex + 1,
            ["actName"] = actName,
            ["floor"] = rs.TotalFloor,
            ["actFloor"] = rs.ActFloor,
            ["roomType"] = roomType,
            ["roomLabel"] = AutoPilot.RoomLabel(rs.CurrentRoom?.RoomType ?? RoomType.Unassigned),
            ["hp"] = me.Creature.CurrentHp,
            ["maxHp"] = me.Creature.MaxHp,
            ["block"] = me.Creature.Block,
            ["energy"] = pcs?.Energy ?? me.MaxEnergy,
            ["maxEnergy"] = me.MaxEnergy,
            ["stars"] = pcs?.Stars ?? 0,
            ["gold"] = me.Gold,
            ["deckSize"] = me.Deck.Cards.Count,
            ["deck"] = deckGroups,
            ["relics"] = relics,
            ["potions"] = potions,
            ["incoming"] = incoming,
            ["mapOpen"] = NMapScreen.Instance?.IsOpen ?? false,
            ["mapCandidates"] = BuildMapCandidates(rs)
        };
        return run;
    }

    private static int RankType(CardType t) => t switch
    {
        CardType.Attack => 4,
        CardType.Skill => 3,
        CardType.Power => 2,
        _ => 1
    };

    private static int SafeCost(CardModel c)
    {
        try { return c.EnergyCost.CostsX ? -1 : c.EnergyCost.GetWithModifiers(CostModifiers.All); } catch { return 0; }
    }

    private static List<Dictionary<string, object?>> BuildMapCandidates(RunState rs)
    {
        var list = new List<Dictionary<string, object?>>();
        try
        {
            if (NMapScreen.Instance == null || !NMapScreen.Instance.IsOpen) return list;
            IEnumerable<MapPoint> points;
            if (rs.VisitedMapCoords.Count == 0)
            {
                points = rs.Map.GetPointsInRow(0);
            }
            else
            {
                var point = rs.Map.GetPoint(rs.VisitedMapCoords[^1]);
                points = point?.Children ?? Enumerable.Empty<MapPoint>();
            }
            foreach (var mp in points)
            {
                list.Add(new Dictionary<string, object?>
                {
                    ["type"] = AutoPilot.PointTypeName(mp.PointType),
                    ["typeRaw"] = mp.PointType.ToString(),
                    ["row"] = mp.coord.row,
                    ["col"] = mp.coord.col
                });
            }
        }
        catch { }
        return list;
    }

    private static Dictionary<string, object?>? BuildCombat(RunState rs, Player me)
    {
        if (!CombatManager.Instance.IsInProgress) return null;
        var state = CombatManager.Instance.DebugOnlyGetState();
        var pcs = me.PlayerCombatState;
        if (state == null || pcs == null) return null;

        var enemies = new List<Dictionary<string, object?>>();
        try
        {
            foreach (var e in state.Enemies)
            {
                if (!e.IsAlive) continue;
                var powers = new List<Dictionary<string, object?>>();
                foreach (var pw in e.Powers)
                {
                    powers.Add(new Dictionary<string, object?>
                    {
                        ["name"] = GameUtil.PowerName(pw),
                        ["amount"] = pw.Amount,
                        ["type"] = pw.Type.ToString()
                    });
                }
                enemies.Add(new Dictionary<string, object?>
                {
                    ["name"] = e.Name,
                    ["hp"] = e.CurrentHp,
                    ["maxHp"] = e.MaxHp,
                    ["block"] = e.Block,
                    ["incoming"] = GameUtil.EnemyIncomingDamage(e, me.Creature),
                    ["intents"] = GameUtil.EnemyIntentLabels(e, me.Creature),
                    ["secondary"] = e.IsSecondaryEnemy,
                    ["powers"] = powers
                });
            }
        }
        catch { }

        var hand = new List<Dictionary<string, object?>>();
        try
        {
            foreach (var c in pcs.Hand.Cards)
            {
                bool playable = false;
                try { playable = c.CanPlay(); } catch { }
                hand.Add(new Dictionary<string, object?>
                {
                    ["id"] = c.Id.Entry,
                    ["name"] = GameUtil.CardName(c),
                    ["type"] = GameUtil.CardTypeName(c.Type),
                    ["cost"] = SafeCost(c),
                    ["playable"] = playable,
                    ["upgraded"] = c.IsUpgraded,
                    ["desc"] = Shorten(GameUtil.CardDesc(c), 80)
                });
            }
        }
        catch { }

        var playerPowers = new List<Dictionary<string, object?>>();
        try
        {
            foreach (var pw in me.Creature.Powers)
            {
                playerPowers.Add(new Dictionary<string, object?>
                {
                    ["name"] = GameUtil.PowerName(pw),
                    ["amount"] = pw.Amount,
                    ["type"] = pw.Type.ToString()
                });
            }
        }
        catch { }

        return new Dictionary<string, object?>
        {
            ["turn"] = pcs.TurnNumber,
            ["phase"] = pcs.Phase.ToString(),
            ["incoming"] = CardEvaluator.EstimateIncoming(state, me),
            ["enemies"] = enemies,
            ["hand"] = hand,
            ["playerPowers"] = playerPowers,
            ["drawPile"] = pcs.DrawPile.Cards.Count,
            ["discardPile"] = pcs.DiscardPile.Cards.Count,
            ["exhaustPile"] = pcs.ExhaustPile.Cards.Count
        };
    }

    private static string Shorten(string text, int max)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return text.Length <= max ? text : text[..max] + "…";
    }
}
