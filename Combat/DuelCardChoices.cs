using System;
using System.Collections.Generic;
using System.Linq;

namespace StsPvp.Combat;

public sealed partial class Duel
{
    private static readonly DuelCard fallbackBlade = new("SOVEREIGN_BLADE", "Sovereign Blade", 2,
        new CardEffect(EffectKind.BladeAttack, 10))
    {
        Retain = true,
        Description = "Deal 10 damage plus Forge."
    };

    public int PendingTransformCount(PlayerSide side) => Side(side).TransformCount;

    public IReadOnlyList<DuelCard> DrawOrder(PlayerSide side) => Side(side).DrawPile.ToArray();

    public void ReplaceNativePiles(PlayerSide side, IReadOnlyList<DuelCard> hand,
        IReadOnlyList<DuelCard> drawBottomToTop, IReadOnlyList<DuelCard> discard, IReadOnlyList<DuelCard> exhaust)
    {
        var cards = hand.Concat(drawBottomToTop).Concat(discard).Concat(exhaust).ToArray();
        if (hand.Count > HandLimit || cards.Any(card => card.InstanceId == 0) ||
            cards.Select(card => card.InstanceId).Distinct().Count() != cards.Length)
            throw new ArgumentException("Native piles must contain unique card instances within the hand limit.");
        var player = Side(side);
        foreach (var pair in new[] { (player.Hand, hand), (player.DrawPile, drawBottomToTop),
            (player.DiscardPile, discard), (player.ExhaustPile, exhaust) })
        {
            pair.Item1.Clear();
            pair.Item1.AddRange(pair.Item2);
        }
    }

    public PlayResult GiveSkillSly(PlayerSide side, int handIndex)
    {
        var player = Side(side);
        if (!CanAct(player) || !player.ChoosingSlySkill || (uint)handIndex >= (uint)player.Hand.Count ||
            player.Hand[handIndex] is not { IsSkill: true, Sly: false } skill)
            return PlayFailure("Choose a skill without Sly.");
        player.Hand[handIndex] = skill.WithSly(temporary: true);
        player.ChoosingSlySkill = false;
        return new PlayResult(true, $"{skill.Name} gained Sly this turn.", Array.Empty<CombatEvent>());
    }

    // Inspection must never disclose the next draw or mutate the live piles.
    public IReadOnlyList<DuelCard> InspectDrawPile(PlayerSide side) =>
        Side(side).DrawPile.OrderBy(card => card.Id, StringComparer.Ordinal).ToArray();

    public IReadOnlyList<DuelCard> InspectDiscardPile(PlayerSide side) => Side(side).DiscardPile.ToArray();

    public IReadOnlyList<DuelCard> InspectExhaustPile(PlayerSide side) => Side(side).ExhaustPile.ToArray();

    public IReadOnlyList<DuelCard> DrawPileChoices(PlayerSide side)
    {
        var player = Side(side);
        return player.TransformCount > 0
            ? InspectDrawPile(side)
            : Array.Empty<DuelCard>();
    }

    public PlayResult ChooseDrawPileCards(PlayerSide side, IReadOnlyList<int> indices)
    {
        ArgumentNullException.ThrowIfNull(indices);
        var player = Side(side);
        if (!CanAct(player) || player.TransformCount == 0)
            return PlayFailure("There is no draw-pile choice to make.");
        var choices = SortedDrawPile(player);
        if (indices.Count != player.TransformCount || indices.Distinct().Count() != indices.Count ||
            indices.Any(index => (uint)index >= (uint)choices.Length))
            return PlayFailure($"Choose {player.TransformCount} different cards.");

        var replacement = player.TransformTarget!;
        foreach (var selected in indices)
            player.DrawPile[choices[selected]] = player.Instance(replacement);
        player.TransformCount = 0;
        player.TransformTarget = null;
        return new PlayResult(true, $"Transformed {indices.Count} cards into {replacement.Name}.", Array.Empty<CombatEvent>());
    }

    private static void BeginDrawPileTransform(Player player, int count, DuelCard replacement)
    {
        // When the choice includes the whole pile, there is nothing to ask.
        if (player.DrawPile.Count <= count)
        {
            for (var index = 0; index < player.DrawPile.Count; index++)
                player.DrawPile[index] = player.Instance(replacement);
            return;
        }
        player.TransformCount = count;
        player.TransformTarget = replacement;
    }

    private static int[] SortedDrawPile(Player player) => Enumerable.Range(0, player.DrawPile.Count)
        .OrderBy(index => player.DrawPile[index].Id, StringComparer.Ordinal).ToArray();

    private static void ForgeBlade(Player player, int amount)
    {
        if (!player.Hand.Concat(player.DrawPile).Concat(player.DiscardPile)
            .Any(card => card.Id == fallbackBlade.Id))
        {
            var pile = player.Hand.Count < HandLimit ? player.Hand : player.DiscardPile;
            var blade = player.Instance(player.Setup.SovereignBlade ?? fallbackBlade);
            pile.Add(blade);
            player.Events.Add(new DuelEvent(DuelEventKind.Generated, blade));
            player.Forge = 0;
        }
        player.Forge += amount;
    }
}
