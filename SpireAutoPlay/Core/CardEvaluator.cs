using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;

namespace SpireAutoPlay.Core;

public sealed class CardFeatures
{
    public string Id = "";
    public string Name = "";
    public string Desc = "";
    public CardType Type;
    public CardRarity Rarity;
    public TargetType Target;
    public int Cost;
    public int StarCost;
    public bool CostsX;
    public int Damage;
    public int Hits = 1;
    public int Block;
    public int Draw;
    public int EnergyGain;
    public int Heal;
    public int MaxHpGain;
    public int GoldGain;
    public int StarsGain;
    public int Summon;
    public int Forge;
    public int HpLoss;
    public List<(string Name, int Amount)> Buffs = new();
    public List<(string Name, int Amount)> Debuffs = new();
    public bool Aoe;
    public bool RandomTarget;
    public bool Exhaust;
    public bool Ethereal;
    public bool Innate;
    public bool Retain;
    public bool Unplayable;
    public bool OrbCard;
    public bool StanceCard;
    public bool SummonCard;
    public bool HasVulnerable;
    public bool HasWeak;
    public bool HasPoison;
    public bool HasDoom;
    public bool HasStrength;
    public bool DescMentionsDraw;
    public bool DescMentionsEnergy;
    public bool DescMentionsBlock;
    public bool DescMentionsDamage;
    public bool DescMentionsHeal;
    public bool DescMentionsLoseHp;
    public bool DescMentionsDiscard;
    public bool IsBasicStrikeOrDefend;

    public int TotalDamage => Math.Max(0, Damage) * Math.Max(1, Hits);
    public bool IsHostileTarget => Target is TargetType.AnyEnemy or TargetType.AllEnemies or TargetType.RandomEnemy;
}

public static class CardEvaluator
{
    private static readonly string[] SelfBuffHints =
    {
        "strengthpower", "dexteritypower", "focuspower", "regenpower", "platingpower", "thorns",
        "artifact", "buffer", "intangible", "barricade", "afterimage", "accuracy", "echo", "feelno",
        "darkembrace", "evolve", "firebreath", "juggernaut", "metallicize", "rupture", "berserk",
        "brutality", "aggression", "arsenal", "automation", "anticipate", "blocknextturn", "blur",
        "equilibrium", "loop", "creative", "rushdown", "masterreality", "footwork", "fumes",
        "toolsofthetrade", "thousandcuts", "envenom", "noxious", "welllaidplans", "talktothehand",
        "like_water", "mental", "deva", "establishment", "study", "wireheading", "heatsinks",
        "storm", "static", "machinelearning", "buffer", "mayhem", "magnetism", "panache"
    };

    public static CardFeatures Analyze(CardModel card, Creature? target = null)
    {
        var f = new CardFeatures
        {
            Id = card.Id.Entry,
            Name = GameUtil.CardName(card),
            Type = card.Type,
            Rarity = card.Rarity,
            Target = card.TargetType,
            Cost = GameUtil.CardCost(card),
            StarCost = GameUtil.CardStarCost(card),
            CostsX = card.EnergyCost.CostsX,
        };
        f.Aoe = f.Target == TargetType.AllEnemies;
        f.RandomTarget = f.Target == TargetType.RandomEnemy;
        try { f.IsBasicStrikeOrDefend = card.IsBasicStrikeOrDefend; } catch { }

        try
        {
            card.UpdateDynamicVarPreview(CardPreviewMode.Normal, target, card.DynamicVars);
        }
        catch { }

        try { f.Desc = GameUtil.CardDesc(card, target); } catch { f.Desc = ""; }
        try
        {
            var kws = card.Keywords;
            f.Exhaust = kws.Contains(CardKeyword.Exhaust);
            f.Ethereal = kws.Contains(CardKeyword.Ethereal);
            f.Innate = kws.Contains(CardKeyword.Innate);
            f.Retain = kws.Contains(CardKeyword.Retain);
            f.Unplayable = kws.Contains(CardKeyword.Unplayable);
        }
        catch { }

        bool hostile = f.IsHostileTarget;
        try
        {
            var vars = card.DynamicVars;
            int plainDamage = 0;
            int calcDamage = 0;
            int ostyDamage = 0;
            int plainBlock = 0;
            int calcBlock = 0;
            foreach (var kv in vars)
            {
                var name = kv.Key;
                var dv = kv.Value;
                double val;
                try { val = (double)dv.PreviewValue; } catch { val = 0; }
                if (val <= 0)
                {
                    try { val = (double)dv.BaseValue; } catch { val = 0; }
                }
                int iv = (int)Math.Round(val);

                switch (name)
                {
                    case "Damage":
                        plainDamage += iv;
                        break;
                    case "CalculatedDamage":
                        calcDamage += iv;
                        break;
                    case "OstyDamage":
                        ostyDamage += iv;
                        break;
                    case "Block":
                        plainBlock += iv;
                        break;
                    case "CalculatedBlock":
                        calcBlock += iv;
                        break;
                    case "Cards":
                    case "Shivs":
                    case "CalculatedCards":
                    case "CalculatedShivs":
                        f.Draw += iv;
                        break;
                    case "Energy":
                    case "EnergizedEnergy":
                        f.EnergyGain += iv;
                        break;
                    case "Heal":
                        f.Heal += iv;
                        break;
                    case "MaxHp":
                        f.MaxHpGain += iv;
                        break;
                    case "Gold":
                        f.GoldGain += iv;
                        break;
                    case "Stars":
                        f.StarsGain += iv;
                        break;
                    case "Summon":
                        f.Summon += iv;
                        break;
                    case "Forge":
                    case "CalculatedForge":
                        f.Forge += iv;
                        break;
                    case "HpLoss":
                        f.HpLoss += iv;
                        break;
                    case "CalculatedHits":
                        f.Hits = Math.Max(1, iv);
                        break;
                    default:
                        if (name.Contains("Power") || IsPowerishName(name))
                        {
                            var lower = name.ToLowerInvariant();
                            bool hostilePower = hostile;
                            if (lower.Contains("strength") || lower.Contains("dexterity") || lower.Contains("focus"))
                            {
                                // Strength/Dexterity PowerVar on an enemy-targeting card is usually a debuff
                                // (e.g. Disarm), while self-targeting versions are buffs. Custom names such as
                                // "EnemyStrengthLoss" appear as DynamicVar, not PowerVar.
                                hostilePower = hostile && !(dv.GetType().Name.StartsWith("PowerVar") && SelfBuffHints.Any(h => lower.Contains(h)));
                                if (lower.Contains("loss") || lower.Contains("enemystrength")) hostilePower = true;
                            }
                            if (hostilePower)
                            {
                                f.Debuffs.Add((name, iv));
                                if (lower.Contains("vulnerable")) f.HasVulnerable = true;
                                if (lower.Contains("weak")) f.HasWeak = true;
                                if (lower.Contains("poison")) f.HasPoison = true;
                                if (lower.Contains("doom")) f.HasDoom = true;
                            }
                            else
                            {
                                f.Buffs.Add((name, iv));
                                if (lower.Contains("strength")) f.HasStrength = true;
                            }
                        }
                        break;
                }
            }
            f.Damage = calcDamage > 0 ? calcDamage : plainDamage + ostyDamage;
            f.Block = calcBlock > 0 ? calcBlock : plainBlock;
            if (f.CostsX)
            {
                // X-cost values are per X; evaluation multiplies by available energy.
            }
            f.Damage = Math.Max(0, f.Damage);
            f.Block = Math.Max(0, f.Block);
            f.Hits = Math.Clamp(f.Hits, 1, 20);
        }
        catch { }

        var d = f.Desc;
        var dl = d.ToLowerInvariant();
        f.OrbCard = d.Contains("充能球") || d.Contains("激发") || d.Contains("集中") || dl.Contains("orb") || dl.Contains("evoke") || dl.Contains("channel");
        f.StanceCard = d.Contains("姿态") || dl.Contains("stance") || d.Contains("愤怒") || d.Contains("平静") || d.Contains("神性") || dl.Contains("calm") || dl.Contains("wrath") || dl.Contains("divinity");
        f.SummonCard = d.Contains("召唤") || dl.Contains("summon");
        f.DescMentionsDraw = d.Contains("抽") || d.Contains("手牌") || dl.Contains("draw");
        f.DescMentionsEnergy = d.Contains("能量") || dl.Contains("energy");
        f.DescMentionsBlock = d.Contains("格挡") || dl.Contains("block");
        f.DescMentionsDamage = d.Contains("伤害") || d.Contains("造成") || dl.Contains("damage");
        f.DescMentionsHeal = d.Contains("回复") || d.Contains("治疗") || dl.Contains("heal");
        f.DescMentionsLoseHp = d.Contains("失去") && (d.Contains("生命") || d.Contains("血量")) || dl.Contains("lose") && dl.Contains("hp");
        f.DescMentionsDiscard = d.Contains("丢弃") || d.Contains("弃牌") || dl.Contains("discard");
        if (d.Contains("易伤") || dl.Contains("vulnerable")) f.HasVulnerable = true;
        if (d.Contains("虚弱") || dl.Contains("weak")) f.HasWeak = true;
        if (d.Contains("中毒") || dl.Contains("poison")) f.HasPoison = true;
        if (d.Contains("灾厄") || dl.Contains("doom")) f.HasDoom = true;
        if (d.Contains("力量") || dl.Contains("strength")) f.HasStrength = true;
        if (d.Contains("所有敌人") || dl.Contains("all enemies")) f.Aoe = true;
        return f;
    }

    private static bool IsPowerishName(string name)
    {
        var lower = name.ToLowerInvariant();
        return lower.Contains("vulnerable") || lower.Contains("weak") || lower.Contains("poison") ||
               lower.Contains("doom") || lower.Contains("strength") || lower.Contains("dexterity") ||
               lower.Contains("focus") || lower.Contains("frail");
    }

    // ---------------- Combat scoring ----------------

    public static int EstimateIncoming(ICombatState state, Player me)
    {
        int total = 0;
        try
        {
            foreach (var e in state.Enemies)
            {
                if (!e.IsAlive) continue;
                total += GameUtil.EnemyIncomingDamage(e, me.Creature);
            }
        }
        catch { }
        return total;
    }

    public static double EnemyThreat(Creature enemy, Player me)
    {
        if (!enemy.IsAlive) return -100;
        double threat = 2.0;
        try
        {
            var intents = enemy.Monster?.NextMove?.Intents;
            if (intents != null)
            {
                foreach (var intent in intents)
                {
                    switch (intent.IntentType)
                    {
                        case MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Attack:
                        case MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.DeathBlow:
                            threat += GameUtil.EnemyIncomingDamage(enemy, me.Creature) * 1.1;
                            break;
                        case MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Buff:
                        case MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Summon:
                        case MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Heal:
                            threat += 4.5;
                            break;
                        case MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.Debuff:
                        case MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.DebuffStrong:
                        case MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.StatusCard:
                        case MegaCrit.Sts2.Core.MonsterMoves.Intents.IntentType.CardDebuff:
                            threat += 3.0;
                            break;
                    }
                }
            }
            if (enemy.IsSecondaryEnemy) threat *= 0.3;
            else threat += 2.0;
            threat += Math.Min(enemy.CurrentHp + enemy.Block, 80) * 0.045;
        }
        catch { }
        return threat;
    }

    public static List<Creature> LivingEnemies(CombatSnapshot s)
    {
        return s.Enemies.Where(e => e.IsAlive).ToList();
    }

    public static List<Creature> HittableEnemies(CombatSnapshot s)
    {
        return s.HittableEnemies.Where(e => e.IsAlive).ToList();
    }

    public static double TargetBonusForAttack(Creature target, Player me)
    {
        double threat = EnemyThreat(target, me);
        double hp = Math.Max(0, target.CurrentHp + target.Block);
        double bonus = threat * 0.9 - hp * 0.05;
        if (target.IsSecondaryEnemy) bonus -= 3.0;
        return bonus;
    }

    public static double TargetBonusForDebuff(Creature target, Player me)
    {
        double threat = EnemyThreat(target, me);
        double hp = Math.Max(0, target.CurrentHp);
        double bonus = threat * 0.7 + Math.Min(hp, 80) * 0.09;
        if (target.IsSecondaryEnemy) bonus -= 4.0;
        return bonus;
    }

    public static double ScoreCard(CardModel card, Creature? target, CombatSnapshot s, out CardFeatures features, out bool lethal)
    {
        features = Analyze(card, target);
        lethal = false;
        var f = features;
        int cost = f.CostsX ? Math.Max(1, s.Energy) : f.Cost;
        double energyFactor = f.CostsX ? Math.Max(1, s.Energy) : 1.0;
        double score = 0;
        bool inDanger = s.InDanger;
        var living = LivingEnemies(s);
        int aliveCount = living.Count;

        // --- Damage ---
        double damage = f.Damage * f.Hits * (f.CostsX ? energyFactor : 1.0);
        if (damage > 0)
        {
            if (f.Aoe || (f.Target is TargetType.AllEnemies))
            {
                double totalVal = 0;
                int kills = 0;
                foreach (var e in s.HittableEnemies.Where(x => x.IsAlive))
                {
                    int eh = Math.Max(0, e.CurrentHp + e.Block);
                    double dmg = damage;
                    bool kill = dmg >= eh && eh > 0;
                    if (kill) { kills++; totalVal += eh * 0.9 + (EnemyThreat(e, s.Me) * 3.0 + 28.0); lethal = true; }
                    else totalVal += Math.Min(dmg, eh) * 0.9 + TargetBonusForAttack(e, s.Me) * 0.35;
                }
                if (kills == aliveCount && aliveCount > 0) totalVal += 35;
                score += totalVal;
            }
            else if (target != null)
            {
                double eh = Math.Max(0, target.CurrentHp + target.Block);
                bool kill = damage >= eh && eh > 0;
                if (kill)
                {
                    lethal = true;
                    score += 30.0 + EnemyThreat(target, s.Me) * 3.2 + Math.Min(damage, eh) * 0.35;
                    if (aliveCount <= 1) score += 45.0;
                }
                else
                {
                    score += Math.Min(damage, eh + 4) * 0.92 + TargetBonusForAttack(target, s.Me);
                }
            }
            else
            {
                // AOE/random without explicit target: approximate.
                double avgHp = living.Count > 0 ? living.Average(e => e.CurrentHp + e.Block) : 20;
                score += Math.Min(damage, avgHp) * 0.85 * Math.Max(1, Math.Min(aliveCount, 3)) * 0.8;
            }
        }

        // --- Block ---
        double block = f.Block * (f.CostsX ? energyFactor : 1.0);
        if (block > 0)
        {
            int need = s.MissingBlock;
            double covered = Math.Min(block, need);
            double extra = Math.Max(0, block - need);
            score += covered * (inDanger ? 2.3 : 1.25) + extra * 0.12;
            if (s.Incoming == 0) score += block * 0.08;
        }

        // --- Buffs / debuffs ---
        int attacksInHand = 0;
        try { attacksInHand = s.Pcs.Hand.Cards.Count(c => c.Type == CardType.Attack && c.CanPlay()); } catch { }
        foreach (var (name, amount) in f.Buffs)
        {
            int amt = Math.Max(0, amount);
            if (amt == 0) continue;
            var lower = name.ToLowerInvariant();
            double per = 3.2;
            if (lower.Contains("strength")) per = 4.8;
            else if (lower.Contains("dexterity")) per = 3.6;
            else if (lower.Contains("focus")) per = 4.4;
            else if (lower.Contains("regen") || lower.Contains("plating")) per = 3.8;
            else if (SelfBuffHints.Any(h => lower.Contains(h))) per = 2.8;
            score += 2.6 + amt * per;
            if (s.Turn <= 2) score += 1.8;
        }
        foreach (var (name, amount) in f.Debuffs)
        {
            int amt = Math.Max(0, amount);
            if (amt == 0) continue;
            var lower = name.ToLowerInvariant();
            double per = 2.6;
            double flat = 1.5;
            if (lower.Contains("vulnerable"))
            {
                per = 3.6 + Math.Min(4, attacksInHand) * 0.7;
                flat = 3.0;
                if (target != null && target.CurrentHp <= damage * 1.5) per *= 0.35;
            }
            else if (lower.Contains("weak"))
            {
                per = s.Incoming > 0 ? 4.5 : 1.6;
                flat = s.Incoming > 0 ? 2.2 : 1.0;
            }
            else if (lower.Contains("poison"))
            {
                per = 3.0;
                flat = 2.5;
                if (s.Enemies.Any(e => e.Monster != null && e.Monster.MaxInitialHp >= 120)) per = 3.8;
            }
            else if (lower.Contains("doom"))
            {
                per = 0.9;
                flat = 0.6;
            }
            else if (lower.Contains("strengthloss") || lower.Contains("enemystrength"))
            {
                per = s.Incoming > 0 ? 4.0 : 1.8;
                flat = 1.5;
            }
            double val = flat + amt * per;
            if (s.Turn <= 1) val += 1.0;
            score += val;
        }

        // --- Utility ---
        int draw = f.Draw;
        if (draw > 0)
        {
            int handCount = 0;
            try { handCount = s.Pcs.Hand.Cards.Count; } catch { }
            double drawVal = draw * (handCount >= 9 ? 1.6 : 3.1) + 1.2;
            score += drawVal;
        }
        if (f.EnergyGain > 0) score += f.EnergyGain * (4.5 + Math.Min(3, Math.Max(0, 5 - safeHandCount(s))) * 0.8) + 2.2;
        if (f.Heal > 0)
        {
            int missing = Math.Max(0, s.MaxHp - s.Hp);
            double heal = Math.Min(f.Heal, missing);
            score += heal * (inDanger ? 1.9 : 0.85) + (missing > 0 ? 1.0 : 0.0);
        }
        if (f.MaxHpGain > 0) score += f.MaxHpGain * 1.8 + 1.0;
        if (f.GoldGain > 0) score += f.GoldGain * 0.06;
        if (f.StarsGain > 0) score += f.StarsGain * 1.2;
        if (f.Summon > 0)
        {
            score += s.Me.IsOstyAlive ? 1.0 + f.Summon * 0.5 : 2.5 + f.Summon * 1.3;
        }
        if (f.Forge > 0) score += f.Forge * 0.55 + 0.4;

        // Description-based soft signals when the structured vars did not capture an effect.
        if (f.OrbCard)
        {
            score += (f.Damage == 0 && f.Block == 0 ? 4.2 : 1.4);
        }
        if (f.StanceCard)
        {
            score += (f.Damage == 0 && f.Block == 0 ? 3.6 : 0.9);
        }
        if (f.SummonCard && f.Summon == 0) score += 2.0;
        if (f.DescMentionsDraw && draw == 0) score += 1.4;
        if (f.DescMentionsEnergy && f.EnergyGain == 0) score += 1.2;
        if (f.DescMentionsBlock && block <= 0) score += 0.8;
        if (f.DescMentionsDamage && damage <= 0)
        {
            score += f.Type == CardType.Attack ? 2.4 : 0.6;
        }
        if (f.DescMentionsHeal && f.Heal == 0) score += s.Hp < s.MaxHp ? 1.2 : 0.1;
        if (f.HasVulnerable && !f.Debuffs.Any(d => d.Name.ToLowerInvariant().Contains("vulnerable"))) score += 1.5;
        if (f.HasWeak && !f.Debuffs.Any(d => d.Name.ToLowerInvariant().Contains("weak"))) score += s.Incoming > 0 ? 1.5 : 0.3;
        if (f.DescMentionsDiscard && draw == 0) score -= 0.5;
        if (f.DescMentionsLoseHp && f.HpLoss == 0)
        {
            score -= s.Hp < s.MaxHp * 0.4 ? 4.0 : 1.2;
        }
        if (f.HpLoss > 0)
        {
            score -= s.Hp <= f.HpLoss + 1 ? 50 : f.HpLoss * (s.Hp < s.MaxHp * 0.45 ? 0.9 : 0.35);
        }

        // Penalties for cards that are usually not worth it when we already have plenty of block.
        if (f.Type == CardType.Skill && f.Damage == 0 && f.Block > 0 && s.Incoming == 0 && draw == 0 && f.EnergyGain == 0)
        {
            score *= 0.6;
        }

        // Unrecognized cards: be conservative so we don't dump energy into setup/do-nothing cards.
        if (score <= 0.05)
        {
            score = f.Type switch
            {
                CardType.Attack => 2.6,
                CardType.Power => 2.2,
                CardType.Skill => 0.45,
                _ => 0.0
            };
        }

        // Exhaust / ethereal minor adjustments.
        if (f.Exhaust && f.Type != CardType.Power) score -= 0.35;
        if (f.Ethereal) score += 0.2; // playing it is better than losing it

        // X-cost cards consume all remaining energy, so judge them against what else could be played.
        if (f.CostsX)
        {
            // Already scaled by energy; small bonus when energy is plentiful.
            if (s.Energy >= 3) score += 1.0;
        }

        // In danger, prefer defense/heal/lethal over chip damage.
        if (inDanger)
        {
            bool isDefensive = block > 0 || f.Heal > 0 || f.Debuffs.Any(d => d.Name.ToLowerInvariant().Contains("weak"));
            if (!isDefensive && !lethal) score *= 0.45;
        }
        else if (score > 0 && cost > 0 && f.Damage == 0 && f.Block == 0 && f.Buffs.Count == 0 && f.Debuffs.Count == 0 && draw == 0 && f.EnergyGain == 0)
        {
            // Pure utility/setup cards: still playable, keep modest.
            score *= 0.85;
        }

        return score;
    }

    private static int safeHandCount(CombatSnapshot s)
    {
        try { return s.Pcs.Hand.Cards.Count; } catch { return 0; }
    }

    // ---------------- Meta scoring (rewards / shop / upgrades / removal) ----------------

    public static double MetaScore(CardModel card, IReadOnlyList<CardModel>? deck = null)
    {
        CardFeatures f;
        try { f = Analyze(card, null); }
        catch { return 0; }

        if (f.Type == CardType.Curse) return -20;
        if (f.Type == CardType.Status) return f.Rarity switch
        {
            _ => -8
        };
        if (f.Unplayable && f.Type != CardType.Power) return -6;

        double cost = f.CostsX ? 1.6 : Math.Max(1, f.Cost);
        double efficiency = 1.0 / Math.Pow(cost, 0.32);
        double value = 0;

        double dmg = f.TotalDamage * (f.CostsX ? 1.6 : 1.0);
        if (f.Aoe) dmg *= 1.55;
        else if (f.RandomTarget) dmg *= 1.15;
        value += Math.Min(dmg, 45) * 0.58 * efficiency;

        double block = f.Block * (f.CostsX ? 1.5 : 1.0);
        value += Math.Min(block, 30) * 0.44 * efficiency;

        foreach (var (name, amount) in f.Buffs)
        {
            int amt = Math.Max(0, amount);
            if (amt == 0) continue;
            var lower = name.ToLowerInvariant();
            double per = 1.3;
            if (lower.Contains("strength")) per = 2.2;
            else if (lower.Contains("dexterity")) per = 1.7;
            else if (lower.Contains("focus")) per = 2.1;
            else if (lower.Contains("regen") || lower.Contains("plating")) per = 1.6;
            else if (SelfBuffHints.Any(h => lower.Contains(h))) per = 1.1;
            value += (2.2 + amt * per) * Math.Min(1.0, efficiency + 0.15);
        }
        foreach (var (name, amount) in f.Debuffs)
        {
            int amt = Math.Max(0, amount);
            if (amt == 0) continue;
            var lower = name.ToLowerInvariant();
            double per = 0.7;
            double flat = 0.5;
            if (lower.Contains("vulnerable")) { per = 1.6; flat = 1.0; }
            else if (lower.Contains("weak")) { per = 1.2; flat = 0.8; }
            else if (lower.Contains("poison")) { per = 1.35; flat = 1.2; }
            else if (lower.Contains("doom")) { per = 0.4; flat = 0.3; }
            else if (lower.Contains("strengthloss") || lower.Contains("enemystrength")) { per = 1.3; flat = 0.8; }
            value += (flat + amt * per) * Math.Min(1.0, efficiency + 0.15);
        }

        value += f.Draw * 2.3 + 0.8;
        value += f.EnergyGain * 3.6 + 1.2;
        value += f.Heal * 0.55;
        value += f.MaxHpGain * 1.4;
        value += f.GoldGain * 0.07;
        value += f.StarsGain * 1.0;
        value += f.Summon * 1.25 + (f.Summon > 0 ? 0.8 : 0);
        value += f.Forge * 0.45;
        if (f.OrbCard) value += (f.TotalDamage == 0 && f.Block == 0 ? 3.6 : 1.0);
        if (f.StanceCard) value += (f.TotalDamage == 0 && f.Block == 0 ? 3.0 : 0.8);
        if (f.SummonCard && f.Summon == 0) value += 1.2;
        if (f.DescMentionsDraw && f.Draw == 0) value += 1.1;
        if (f.DescMentionsEnergy && f.EnergyGain == 0) value += 0.9;
        if (f.DescMentionsBlock && f.Block == 0) value += 0.6;
        if (f.DescMentionsDamage && f.TotalDamage == 0) value += f.Type == CardType.Attack ? 2.0 : 0.5;
        if (f.DescMentionsHeal && f.Heal == 0) value += 0.35;
        if (f.HpLoss > 0) value -= f.HpLoss * 0.12;

        // Types & rarities.
        value += f.Type switch
        {
            CardType.Attack => 0.35,
            CardType.Skill => 0.15,
            CardType.Power => 1.0,
            _ => 0
        };
        value += f.Rarity switch
        {
            CardRarity.Basic => -1.4,
            CardRarity.Common => 0.0,
            CardRarity.Uncommon => 0.45,
            CardRarity.Rare => 1.1,
            CardRarity.Ancient => 0.9,
            CardRarity.Event => 0.2,
            CardRarity.Token => -0.6,
            _ => 0
        };
        if (f.Unplayable) value -= 4.0;
        if (f.Exhaust) value -= 0.25;
        if (f.Ethereal) value -= 0.35;
        if (f.Retain) value += 0.25;
        if (f.Innate) value += 0.5;
        if (f.DescMentionsDiscard && f.Draw == 0) value -= 0.4;
        if (value <= 0.1)
        {
            // Give completely unrecognized cards some benefit of the doubt based on type.
            value += f.Type switch
            {
                CardType.Attack => 2.0,
                CardType.Skill => 0.8,
                CardType.Power => 1.8,
                _ => 0.3
            };
        }

        if (deck != null)
        {
            value += SynergyBonus(card, f, deck);
        }
        return value;
    }

    private static double SynergyBonus(CardModel card, CardFeatures f, IReadOnlyList<CardModel> deck)
    {
        if (deck.Count == 0) return 0;
        double bonus = 0;
        int sameId = 0;
        int attacks = 0, blockCards = 0, poisonCards = 0, vulnCards = 0, strengthSources = 0, exhaustCards = 0, powerCards = 0, orbCards = 0, summonCards = 0, multiHitCards = 0;
        foreach (var d in deck)
        {
            if (d.Id == card.Id) sameId++;
            if (d.Type == CardType.Attack) attacks++;
            if (d.Type == CardType.Power) powerCards++;
            CardFeatures df;
            try { df = Analyze(d, null); } catch { continue; }
            if (df.Block > 0) blockCards++;
            if (df.HasPoison) poisonCards++;
            if (df.HasVulnerable) vulnCards++;
            if (df.HasStrength) strengthSources++;
            if (df.Exhaust) exhaustCards++;
            if (df.OrbCard) orbCards++;
            if (df.Summon > 0) summonCards++;
            if (df.Hits >= 2) multiHitCards++;
            if (df.TotalDamage >= 15) attacks++;
        }

        if (sameId >= 1)
        {
            bonus -= 0.8 * Math.Min(sameId, 2);
            if (sameId >= 2) bonus -= 0.8;
        }
        if (f.Type == CardType.Attack && attacks <= 4) bonus += 0.7;
        if (f.Block >= 6 && blockCards <= 3) bonus += 0.7;
        if (f.HasPoison) bonus += Math.Min(2.0, poisonCards * 0.6);
        if (f.HasVulnerable) bonus += Math.Min(1.6, vulnCards * 0.5);
        if (f.HasStrength && attacks >= 3) bonus += 0.8;
        if (f.TotalDamage >= 8 && strengthSources >= 1) bonus += 0.7;
        if (f.Hits >= 2 && strengthSources >= 1) bonus += 0.7;
        if (f.Exhaust && exhaustCards >= 2) bonus += 0.4;
        if (f.Type == CardType.Power && powerCards >= 3) bonus -= 0.5;
        if (f.OrbCard && orbCards >= 1) bonus += 0.8;
        if (f.OrbCard && orbCards == 0) bonus -= 0.4;
        if (f.Summon > 0 && summonCards >= 1) bonus += 0.7;
        if (deck.Count >= 24) bonus -= 1.0;
        if (deck.Count >= 30) bonus -= 1.2;
        return bonus;
    }

    public static double RewardThreshold(IReadOnlyList<CardModel> deck, bool isBossReward = false)
    {
        int n = deck.Count;
        double threshold = n switch
        {
            <= 10 => 4.2,
            <= 16 => 4.8,
            <= 22 => 5.5,
            <= 28 => 6.4,
            _ => 7.5
        };
        if (isBossReward) threshold -= 1.8; // rare cards are usually worth taking
        return threshold;
    }

    public static double UpgradePriority(CardModel card)
    {
        if (!card.IsUpgradable) return -100;
        double score = MetaScore(card, null);
        var f = Analyze(card, null);
        if (f.IsBasicStrikeOrDefend) score -= 0.6;
        if (f.Type == CardType.Power) score += 1.2;
        if (f.Exhaust) score -= 0.8;
        if (f.Cost >= 2) score += 0.6;
        if (card.Rarity >= CardRarity.Uncommon) score += 0.4;
        return score;
    }

    public static double RemovalPriority(CardModel card)
    {
        double score = MetaScore(card, null);
        var f = Analyze(card, null);
        if (f.IsBasicStrikeOrDefend) score -= 3.5;
        if (f.Type == CardType.Curse || f.Type == CardType.Status) score -= 20;
        return score;
    }

    public static string DescribeFeatures(CardFeatures f)
    {
        var parts = new List<string>();
        if (f.TotalDamage > 0) parts.Add(f.Hits > 1 ? $"{f.Damage}×{f.Hits}伤害" : $"{f.Damage}伤害");
        if (f.Block > 0) parts.Add($"{f.Block}格挡");
        if (f.Draw > 0) parts.Add($"抽{f.Draw}");
        if (f.EnergyGain > 0) parts.Add($"+{f.EnergyGain}能量");
        foreach (var b in f.Buffs) parts.Add($"+{b.Amount} {b.Name}");
        foreach (var d in f.Debuffs) parts.Add($"{d.Name} {d.Amount}");
        if (f.Heal > 0) parts.Add($"治疗{f.Heal}");
        if (f.Summon > 0) parts.Add($"召唤{f.Summon}");
        return parts.Count > 0 ? string.Join("、", parts) : (f.Type == CardType.Power ? "能力牌" : "特殊效果");
    }
}
