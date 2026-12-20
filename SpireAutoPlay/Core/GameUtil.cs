using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;

namespace SpireAutoPlay.Core;

public static class GameUtil
{
    private static readonly Regex TagRegex = new(@"\[/?[^\]]+\]", RegexOptions.Compiled);

    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return TagRegex.Replace(text, "").Replace("\r", " ").Replace("\n", " ").Trim();
    }

    public static string Loc(LocString? loc, string fallback = "")
    {
        if (loc == null) return fallback;
        try
        {
            var text = loc.GetFormattedText();
            return string.IsNullOrWhiteSpace(text) ? fallback : Clean(text);
        }
        catch
        {
            return fallback;
        }
    }

    public static string CardName(CardModel? card)
    {
        if (card == null) return "未知卡牌";
        try { return Loc(card.TitleLocString, card.Id.Entry); }
        catch { return card.Id.Entry; }
    }

    public static string CharacterName(Player player)
    {
        try { return Loc(player.Character.Title, player.Character.Id.Entry); }
        catch { return "未知角色"; }
    }

    public static string CardDesc(CardModel card, Creature? target = null)
    {
        try
        {
            return Clean(card.GetDescriptionForPile(PileType.Hand, target));
        }
        catch
        {
            return "";
        }
    }

    public static string CardTypeName(CardType type)
    {
        return type switch
        {
            CardType.Attack => "攻击",
            CardType.Skill => "技能",
            CardType.Power => "能力",
            CardType.Status => "状态",
            CardType.Curse => "诅咒",
            CardType.Quest => "任务",
            _ => type.ToString()
        };
    }

    public static string PowerName(PowerModel power)
    {
        try { return Loc(power.Title, power.Id.Entry); }
        catch { return power.GetType().Name; }
    }

    public static string RelicName(RelicModel relic)
    {
        try { return Loc(relic.Title, relic.Id.Entry); }
        catch { return relic.Id.Entry; }
    }

    public static string PotionName(PotionModel potion)
    {
        try { return Loc(potion.Title, potion.Id.Entry); }
        catch { return potion.Id.Entry; }
    }

    public static string IntentLabel(AbstractIntent intent, Creature enemy, Creature player)
    {
        try
        {
            if (intent is AttackIntent ai)
            {
                var single = ai.GetSingleDamage(new[] { player }, enemy);
                var total = ai.GetTotalDamage(new[] { player }, enemy);
                if (ai.Repeats > 1) return $"攻击 {single}×{ai.Repeats}";
                return $"攻击 {total}";
            }
        }
        catch { }
        return intent.IntentType switch
        {
            IntentType.Attack => "攻击",
            IntentType.Buff => "强化",
            IntentType.Debuff => "削弱",
            IntentType.DebuffStrong => "强力削弱",
            IntentType.Defend => "防御",
            IntentType.Escape => "逃跑",
            IntentType.Heal => "治疗",
            IntentType.Hidden => "未知",
            IntentType.Summon => "召唤",
            IntentType.Sleep => "睡觉",
            IntentType.Stun => "眩晕",
            IntentType.StatusCard => "塞状态牌",
            IntentType.CardDebuff => "干扰手牌",
            IntentType.DeathBlow => "致命一击",
            _ => intent.IntentType.ToString()
        };
    }

    public static List<string> EnemyIntentLabels(Creature enemy, Creature player)
    {
        var labels = new List<string>();
        try
        {
            var intents = enemy.Monster?.NextMove?.Intents;
            if (intents == null) return labels;
            foreach (var intent in intents)
            {
                labels.Add(IntentLabel(intent, enemy, player));
            }
        }
        catch { }
        return labels;
    }

    public static int EnemyIncomingDamage(Creature enemy, Creature player)
    {
        int total = 0;
        try
        {
            var intents = enemy.Monster?.NextMove?.Intents;
            if (intents == null) return 0;
            foreach (var intent in intents)
            {
                if (intent is AttackIntent attack)
                {
                    total += Math.Max(0, attack.GetTotalDamage(new[] { player }, enemy));
                }
            }
        }
        catch { }
        return total;
    }

    public static int GetPowerAmount(Creature? creature, params string[] typeNames)
    {
        if (creature == null) return 0;
        try
        {
            int sum = 0;
            foreach (var p in creature.Powers)
            {
                var tn = p.GetType().Name;
                var id = p.Id.Entry;
                foreach (var wanted in typeNames)
                {
                    if (string.Equals(tn, wanted, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(id, wanted, StringComparison.OrdinalIgnoreCase))
                    {
                        sum += p.Amount;
                    }
                }
            }
            return sum;
        }
        catch { return 0; }
    }

    public static bool HasPower(Creature? creature, params string[] typeNames)
    {
        return GetPowerAmount(creature, typeNames) != 0 || (creature?.Powers.Any(p => typeNames.Contains(p.GetType().Name, StringComparer.OrdinalIgnoreCase) ||
            typeNames.Contains(p.Id.Entry, StringComparer.OrdinalIgnoreCase)) ?? false);
    }

    public static int AliveEnemyCount(ICombatState? state)
    {
        if (state == null) return 0;
        try { return state.Enemies.Count(e => e.IsAlive); } catch { return 0; }
    }

    public static List<T> FindAll<T>(Node? root) where T : Node
    {
        var result = new List<T>();
        if (root == null || !GodotObject.IsInstanceValid(root)) return result;
        Walk(root, result);
        return result;
    }

    private static void Walk<T>(Node node, List<T> result) where T : Node
    {
        if (!GodotObject.IsInstanceValid(node)) return;
        if (node is T matched) result.Add(matched);
        foreach (var child in node.GetChildren())
        {
            Walk(child, result);
        }
    }

    public static T? FindFirst<T>(Node? root) where T : Node
    {
        if (root == null || !GodotObject.IsInstanceValid(root)) return null;
        if (root is T matched) return matched;
        foreach (var child in root.GetChildren())
        {
            var found = FindFirst<T>(child);
            if (found != null) return found;
        }
        return null;
    }

    public static void ForceClick(Node? node)
    {
        if (node is NClickableControl clickable && GodotObject.IsInstanceValid(clickable))
        {
            clickable.ForceClick();
            return;
        }
        if (node is BaseButton button && GodotObject.IsInstanceValid(button))
        {
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
    }

    public static bool IsVisible(Node? node)
    {
        if (node == null || !GodotObject.IsInstanceValid(node) || !node.IsInsideTree()) return false;
        return node is not CanvasItem canvas || canvas.IsVisibleInTree();
    }

    public static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs, CancellationToken ct, int pollMs = 60)
    {
        var start = System.Environment.TickCount64;
        while (System.Environment.TickCount64 - start < timeoutMs)
        {
            ct.ThrowIfCancellationRequested();
            try { if (condition()) return true; } catch { }
            await Task.Delay(pollMs, ct);
        }
        try { return condition(); } catch { return false; }
    }

    public static async Task<bool> WaitForNodeAsync<T>(Node root, string path, int timeoutMs, CancellationToken ct) where T : Node
    {
        return await WaitUntilAsync(() =>
        {
            if (!GodotObject.IsInstanceValid(root)) return false;
            var node = root.GetNodeOrNull<T>(path);
            return node != null && IsVisible(node);
        }, timeoutMs, ct, 80);
    }

    public static int CardCost(CardModel card)
    {
        try
        {
            if (card.EnergyCost.CostsX) return -1;
            return Math.Max(0, card.EnergyCost.GetWithModifiers(CostModifiers.All));
        }
        catch { return 0; }
    }

    public static int CardStarCost(CardModel card)
    {
        try { return Math.Max(0, card.GetStarCostWithModifiers()); } catch { return 0; }
    }

    public static string CoordKey(int act, int floor)
    {
        return $"{act}:{floor}";
    }
}

public sealed class CombatSnapshot
{
    public required ICombatState State { get; init; }
    public required Player Me { get; init; }
    public required PlayerCombatState Pcs { get; init; }
    public required List<Creature> Enemies { get; init; }
    public required List<Creature> HittableEnemies { get; init; }
    public int Incoming { get; init; }
    public int Hp => Me.Creature.CurrentHp;
    public int MaxHp => Me.Creature.MaxHp;
    public int Block => Me.Creature.Block;
    public int Energy => Pcs.Energy;
    public int Stars => Pcs.Stars;
    public int Turn => Pcs.TurnNumber;
    public int MissingBlock => Math.Max(0, Incoming - Block);
    public bool InDanger => Incoming >= Hp + Block;
}
