using System.Globalization;
using System.Text.RegularExpressions;
using StsPvp.Combat;

namespace StsPvp;

internal static partial class CardEffects
{
    // A whole sentence must match. An unknown rider makes the card unsupported
    // rather than silently playing only its damage or Block.
    internal static CardEffect[]? Parse(string id, string description, bool xCost)
    {
        var sentences = description.Split('.', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(sentence => Regex.Replace(sentence, @"\s+", " ")).ToArray();
        if (sentences.Length == 0)
            return null;

        var effects = new List<CardEffect>();
        foreach (var sentence in sentences)
        {
            var effect = ParseSentence(id, sentence);
            if (effect is null)
                return null;
            effects.Add(effect.Value);
        }
        // The core repeats every effect on X. Enable only single effects with explicit X wording.
        if (xCost && (effects.Count != 1 || !XRepeat().IsMatch(sentences[0])))
            return null;
        return effects.ToArray();
    }

    private static CardEffect? ParseSentence(string id, string sentence)
    {
        var match = Attack().Match(sentence);
        if (match.Success)
            return new(EffectKind.Attack, Number(match, 1), match.Groups[2].Value switch
            {
                "twice" => 2,
                "" or "X" => 1,
                var count => int.Parse(count, CultureInfo.InvariantCulture)
            });

        match = Gain().Match(sentence);
        if (match.Success)
        {
            var kind = match.Groups[2].Value switch
            {
                "Block" => EffectKind.Block,
                "Strength" when match.Groups[3].Success => EffectKind.TemporaryStrength,
                "Strength" => EffectKind.Strength,
                "Dexterity" when !match.Groups[3].Success => EffectKind.Dexterity,
                "Buffer" => EffectKind.Buffer,
                "Intangible" => EffectKind.Intangible,
                "Thorns" when match.Groups[3].Success => EffectKind.TemporaryThorns,
                "Thorns" => EffectKind.Thorns,
                "Focus" when !match.Groups[3].Success => EffectKind.Focus,
                "Orb Slot" or "Orb Slots" => EffectKind.OrbSlot,
                "Aim" => EffectKind.Aim,
                "Arrow" or "Arrows" => EffectKind.Arrow,
                _ => (EffectKind?)null
            };
            if (kind is not null)
                return new(kind.Value, Number(match, 1), match.Groups[4].Success ? 2 : 1);
        }

        match = Debuff().Match(sentence);
        if (match.Success)
        {
            var kind = match.Groups[2].Value switch
            {
                "Weak" => EffectKind.Weak, "Vulnerable" => EffectKind.Vulnerable,
                "Poison" => EffectKind.Poison, _ => EffectKind.Doom
            };
            return new(kind, Number(match, 1));
        }

        match = StrengthLoss().Match(sentence);
        if (match.Success)
            return new(match.Groups[2].Success ? EffectKind.TemporaryStrengthDown : EffectKind.StrengthDown,
                Number(match, 1));

        match = Simple().Match(sentence);
        if (match.Success)
        {
            var kind = match.Groups[1].Value switch
            {
                "Draw" => EffectKind.Draw, "Discard" => EffectKind.Discard,
                "Next turn, draw" => EffectKind.NextTurnDraw, "Summon" => EffectKind.Shield,
                "Forge" => EffectKind.Forge, "Heal" => EffectKind.Heal, _ => EffectKind.LoseHealth
            };
            return new(kind, Number(match, 2));
        }

        match = Payoff().Match(sentence);
        if (match.Success)
        {
            var kind = (match.Groups[1].Success, match.Groups[3].Value) switch
            {
                (true, "energy") => EffectKind.NextTurnEnergy,
                (false, "energy") => EffectKind.Energy,
                (false, "stars") => EffectKind.Stars,
                _ => (EffectKind?)null
            };
            if (kind is not null)
                return new(kind.Value, Number(match, 2));
        }

        match = Channel().Match(sentence);
        if (match.Success)
        {
            var kind = match.Groups[2].Value switch
            {
                "Lightning" => EffectKind.ChannelLightning, "Frost" => EffectKind.ChannelFrost,
                "Dark" => EffectKind.ChannelDark, "Glass" => EffectKind.ChannelGlass,
                _ => EffectKind.ChannelPlasma
            };
            return new(kind, Number(match, 1));
        }

        match = Retaliate().Match(sentence);
        if (match.Success)
            return new(match.Groups[1].Success ? EffectKind.TemporaryThorns : EffectKind.Thorns, Number(match, 2));

        return (id, sentence) switch
        {
            ("FISTICUFFS", "Gain Block equal to damage dealt") => new(EffectKind.ProjectedHitBlock, 1),
            ("COLOSSUS", "You receive 50% less damage from Vulnerable enemies this turn") => new(EffectKind.Colossus, 1),
            ("REFLECT", "Blocked attack damage is reflected to your attacker this turn") => new(EffectKind.Reflect, 1),
            ("OUTBREAK", "Poison triggers immediately") => new(EffectKind.ForcePoisonTick, 0),
            ("BUFFER", "Prevent the next time you would lose HP") => new(EffectKind.Buffer, 1),
            ("GO_FOR_THE_EYES", "If the enemy intends to attack, apply 1 Weak") => new(EffectKind.WeakIfIncomingAttack, 1),
            ("END_OF_DAYS", "Kill enemies with at least as much Doom as HP") => new(EffectKind.Doom, 0),
            (_, "Block is not removed at the start of your next turn") => new(EffectKind.RetainBlock, 1),
            (_, "Retain your Hand this turn") => new(EffectKind.RetainHand, 1),
            _ => null
        };
    }

    private static int Number(Match match, int group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^Deal (\d+) damage(?: to (?:ALL enemies|a random enemy))?(?: (twice|X|\d+)(?: times)?)?$")]
    private static partial Regex Attack();
    [GeneratedRegex(@" X times$")]
    private static partial Regex XRepeat();
    [GeneratedRegex(@"^Gain (\d+) (Block|Strength|Dexterity|Buffer|Intangible|Thorns|Focus|Orb Slots?|Aim|Arrows?)( this turn)?( twice)?$")]
    private static partial Regex Gain();
    [GeneratedRegex(@"^Apply (\d+) (Weak|Vulnerable|Poison|Doom)(?: to (?:ALL enemies|the enemy))?$")]
    private static partial Regex Debuff();
    [GeneratedRegex(@"^(?:Enemy|ALL enemies) lose[s]? (\d+) Strength( this turn)?$")]
    private static partial Regex StrengthLoss();
    [GeneratedRegex(@"^(Draw|Discard|Next turn, draw|Summon|Forge|Heal|Lose) (\d+)(?: cards?| HP)?$")]
    private static partial Regex Simple();
    [GeneratedRegex(@"^(Next turn, )?[Gg]ain (\d+) (energy|stars)$")]
    private static partial Regex Payoff();
    [GeneratedRegex(@"^Channel (\d+) (Lightning|Frost|Dark|Glass|Plasma)$")]
    private static partial Regex Channel();
    [GeneratedRegex(@"^Whenever you are attacked( this turn)?, deal (\d+) damage back$")]
    private static partial Regex Retaliate();
}
