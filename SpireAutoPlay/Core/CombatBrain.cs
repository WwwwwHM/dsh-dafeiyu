using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;

namespace SpireAutoPlay.Core;

public enum CombatDecisionKind { PlayCard, UsePotion, EndTurn, Wait }

public sealed class CombatDecision
{
    public CombatDecisionKind Kind { get; init; } = CombatDecisionKind.Wait;
    public CardModel? Card { get; init; }
    public Creature? Target { get; init; }
    public PotionModel? Potion { get; init; }
    public double Score { get; init; }
    public string Thought { get; init; } = "";
    public int ExpectedDamage { get; init; }
    public bool IsLethal { get; init; }
    public bool WantsToEndTurn { get; init; }
}

public static class CombatBrain
{
    public static CombatDecision Decide(CombatSnapshot s, HashSet<CardModel> blacklist, bool potionUsedThisTurn)
    {
        RoomType roomType = RoomType.Monster;
        try { roomType = s.State.RunState.CurrentRoom?.RoomType ?? RoomType.Monster; } catch { }

        // 1) Potion usage in dangerous or high-value fights.
        if (!potionUsedThisTurn)
        {
            var potionDecision = TryPickPotion(s, roomType);
            if (potionDecision != null) return potionDecision;
        }

        // 2) Pick the highest-scoring playable card.
        CombatDecision? best = null;
        var hittable = CardEvaluator.HittableEnemies(s);
        var seen = new HashSet<CardModel>();
        foreach (var card in s.Pcs.Hand.Cards.ToList())
        {
            if (blacklist.Contains(card) || !seen.Add(card)) continue;
            bool canPlay = false;
            try { canPlay = card.CanPlay(); } catch { }
            if (!canPlay) continue;

            if (card.TargetType == TargetType.AnyEnemy)
            {
                if (hittable.Count == 0) continue;
                foreach (var enemy in hittable)
                {
                    double score;
                    CardFeatures f;
                    bool lethal;
                    try
                    {
                        score = CardEvaluator.ScoreCard(card, enemy, s, out f, out lethal);
                    }
                    catch { continue; }
                    if (double.IsNaN(score) || score <= 0) continue;
                    if (best == null || score > best.Score + 1e-6)
                    {
                        best = MakeCardDecision(card, enemy, score, f, lethal, s);
                    }
                }
            }
            else
            {
                double score;
                CardFeatures f;
                bool lethal;
                try
                {
                    score = CardEvaluator.ScoreCard(card, null, s, out f, out lethal);
                }
                catch { continue; }
                if (double.IsNaN(score) || score <= 0) continue;
                if (best == null || score > best.Score + 1e-6)
                {
                    best = MakeCardDecision(card, null, score, f, lethal, s);
                }
            }
        }

        if (best != null && best.Score >= 1.0)
        {
            return best;
        }

        return new CombatDecision
        {
            Kind = CombatDecisionKind.EndTurn,
            Thought = s.Incoming > 0 ? "手牌打不出什么好节奏了，留点力气挨这一下，过！" : "这回合没什么好出的牌啦，过！",
            WantsToEndTurn = true
        };
    }

    private static CombatDecision MakeCardDecision(CardModel card, Creature? target, double score, CardFeatures f, bool lethal, CombatSnapshot s)
    {
        string reason = "打输出";
        if (lethal) reason = "能斩杀！";
        else if (s.InDanger && (f.Block > 0 || f.Heal > 0 || f.HasWeak)) reason = "保命";
        else if (s.MissingBlock > 0 && f.Block > 0 && f.Block >= Math.Min(s.MissingBlock, 5)) reason = "挡伤害";
        else if (f.Buffs.Count > 0) reason = "叠增益";
        else if (f.Debuffs.Count > 0) reason = "削弱对手";
        else if (f.Draw > 0 || f.EnergyGain > 0) reason = "过牌";
        else if (f.Heal > 0) reason = "回血";
        else if (f.Block > 0) reason = "补格挡";

        int expectedDamage = 0;
        try
        {
            int dmg = f.TotalDamage;
            if (f.CostsX) dmg *= Math.Max(1, s.Energy);
            if (f.Aoe) expectedDamage = dmg * Math.Max(1, CardEvaluator.HittableEnemies(s).Count);
            else if (target != null) expectedDamage = Math.Min(dmg, Math.Max(0, target.CurrentHp + target.Block));
            else expectedDamage = dmg;
        }
        catch { }

        var targetName = target != null ? SafeCreatureName(target) : "";
        var thought = target != null && card.TargetType == TargetType.AnyEnemy
            ? $"出【{GameUtil.CardName(card)}】→ {targetName}（{reason}）"
            : $"出【{GameUtil.CardName(card)}】（{reason}）";
        return new CombatDecision
        {
            Kind = CombatDecisionKind.PlayCard,
            Card = card,
            Target = target,
            Score = score,
            Thought = thought,
            ExpectedDamage = expectedDamage,
            IsLethal = lethal
        };
    }

    private static string SafeCreatureName(Creature c)
    {
        try { return c.Name; } catch { return "敌人"; }
    }

    private static CombatDecision? TryPickPotion(CombatSnapshot s, RoomType roomType)
    {
        List<PotionModel?> potions;
        try { potions = s.Me.PotionSlots.ToList(); } catch { return null; }
        if (potions.Count == 0) return null;

        double hpRatio = s.MaxHp > 0 ? (double)s.Hp / s.MaxHp : 1;
        bool dangerous = s.InDanger || s.Incoming >= Math.Max(1, s.Hp + s.Block) || hpRatio < 0.34;
        bool highValueFight = roomType is RoomType.Elite or RoomType.Boss;
        bool wantPotion = dangerous || (highValueFight && s.Turn <= (roomType == RoomType.Boss ? 3 : 2));
        if (!wantPotion) return null;

        var hittable = CardEvaluator.HittableEnemies(s);
        PotionModel? best = null;
        Creature? bestTarget = null;
        double bestRank = double.MinValue;
        foreach (var potion in potions)
        {
            if (potion == null || potion.IsQueued) continue;
            if (potion.Usage == PotionUsage.Automatic) continue;
            if (potion.HasBeenRemovedFromState) continue;
            string desc;
            try { desc = GameUtil.Clean(potion.DynamicDescription.GetFormattedText()); } catch { desc = ""; }
            double rank = 1.0;
            var lower = desc.ToLowerInvariant();
            if (dangerous)
            {
                if (lower.Contains("格挡") || lower.Contains("block") || lower.Contains("无实") || lower.Contains("intangible") ||
                    lower.Contains("回复") || lower.Contains("heal") || lower.Contains("复活") || lower.Contains("revive") ||
                    lower.Contains("虚弱") || lower.Contains("weak"))
                {
                    rank += 8.0;
                }
                else if (lower.Contains("力量") || lower.Contains("strength") || lower.Contains("伤害") || lower.Contains("damage"))
                {
                    rank += 2.0;
                }
            }
            else
            {
                // Boss/elite opening: offensive & scaling potions are great.
                if (lower.Contains("力量") || lower.Contains("strength") || lower.Contains("伤害") || lower.Contains("damage") ||
                    lower.Contains("能量") || lower.Contains("energy") || lower.Contains("抽") || lower.Contains("draw") ||
                    lower.Contains("易伤") || lower.Contains("vulnerable") || lower.Contains("中毒") || lower.Contains("poison"))
                {
                    rank += 4.0;
                }
                else if (lower.Contains("格挡") || lower.Contains("block") || lower.Contains("heal") || lower.Contains("回复"))
                {
                    rank += 0.5;
                }
            }
            if (potion.Rarity == PotionRarity.Rare) rank += 0.3;

            Creature? target = null;
            try
            {
                switch (potion.TargetType)
                {
                    case TargetType.AnyEnemy:
                        target = PickPotionEnemyTarget(hittable, s);
                        if (target == null) continue;
                        break;
                    case TargetType.Self:
                    case TargetType.AnyPlayer:
                    case TargetType.AnyAlly:
                        target = s.Me.Creature;
                        break;
                    default:
                        target = null;
                        break;
                }
                if (!potion.IsValidTarget(target)) continue;
            }
            catch { continue; }

            if (rank > bestRank)
            {
                best = potion;
                bestTarget = target;
                bestRank = rank;
            }
        }
        if (best == null) return null;
        var name = GameUtil.PotionName(best);
        return new CombatDecision
        {
            Kind = CombatDecisionKind.UsePotion,
            Potion = best,
            Target = bestTarget,
            Thought = dangerous ? $"情况危急，喝下【{name}】！" : $"首领战不省药，喝下【{name}】！",
            Score = 100
        };
    }

    private static Creature? PickPotionEnemyTarget(List<Creature> hittable, CombatSnapshot s)
    {
        Creature? best = null;
        double bestScore = double.MinValue;
        foreach (var e in hittable)
        {
            double sc = CardEvaluator.EnemyThreat(e, s.Me) + (e.Monster?.NextMove?.Intents.Any(i => i.IntentType == MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Attack) == true ? 4 : 0);
            if (e.IsSecondaryEnemy) sc -= 4;
            if (sc > bestScore) { bestScore = sc; best = e; }
        }
        return best;
    }
}
