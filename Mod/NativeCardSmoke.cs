using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using StsPvp.Combat;

namespace StsPvp;

internal static class NativeCardSmoke
{
    internal static void Verify(CardLibrary library)
    {
        var charge = Captured(library, "CHARGE");
        var bulwark = Captured(library, "BULWARK");
        var wrought = Captured(library, "WROUGHT_IN_WAR");
        var strike = Captured(library, "STRIKE_IRONCLAD");
        Require(charge.Effects.SequenceEqual([new CardEffect(EffectKind.TransformDrawPile, 2)]), "Charge selection");
        Require(bulwark.Effects.SequenceEqual([new CardEffect(EffectKind.Block, 12), new CardEffect(EffectKind.Forge, 10)]), "Bulwark effect order");
        Require(wrought.Effects.SequenceEqual([new CardEffect(EffectKind.Attack, 7), new CardEffect(EffectKind.Forge, 7)]), "Wrought in War effect order");
        Require(strike.Effects.SequenceEqual([new CardEffect(EffectKind.Attack, 6)]), "Strike damage");
        Require(Captured(library, "BODY_SLAM").Effects.SequenceEqual([new CardEffect(EffectKind.AttackFromBlock, 1)]),
            "Body Slam uses the player's Block at play time");
        var neutralize = Captured(library, "NEUTRALIZE");
        Require(neutralize.Effects.SequenceEqual([new(EffectKind.Attack, 3), new(EffectKind.Weak, 1)]) &&
            NativeCardCapture.Presentation(neutralize.Id)?.Visual is not null, "Neutralize strike, Weak and native slice");
        Require(Captured(library, "FLASH_OF_STEEL").Effects.Select(e => e.Kind)
            .SequenceEqual([EffectKind.Attack, EffectKind.Draw]), "Flash of Steel draws after its hit");
        Require(Captured(library, "DEADLY_POISON").Effects.Single().Kind == EffectKind.Poison, "native poison application");
        Require(library.Get("BOLAS") is { Card: { IsSupported: true, NativePlay: true } },
            "Bolas plays natively; its BeforeHandDraw hook is driven at turn start");
        Require(library.Get("SHOW_OFF") is { Card: { IsSupported: true, NativePlay: true } },
            "Show Off plays natively (admitted without its kill bonus)");
        Require(library.Get("THE_HANGED_MAN") is { Card.IsSupported: false },
            "The Hanged Man (extra turn) is excluded from duels");
        var supported = library.Entries.Where(entry => entry.Card.IsSupported).ToArray();
        Require(supported.Where(entry => entry.Model.Type == CardType.Power).All(entry => entry.Card.Exhaust),
            "played powers leave the active deck");
        Require(supported.All(entry => entry.Card.Sly == entry.Model.Keywords.Contains(CardKeyword.Sly)),
            "supported cards preserve the native printed Sly keyword");
        foreach (var id in new[] { "ABRASIVE", "FLICK_FLACK", "MEMENTO_MORI", "REFLEX", "RICOCHET", "TACTICIAN", "UNTOUCHABLE" })
            Require(library.Get(id) is { Card.IsSupported: true, Card.Sly: true }, $"printed Sly card {id} is playable");
        Require(library.Get("HAND_TRICK") is { Card.IsSupported: true } trick &&
            trick.Card.Effects.Select(e => e.Kind).SequenceEqual([EffectKind.Block, EffectKind.GiveSkillSly]),
            "Hand Trick grants Block then selects a Skill to give Sly");
        Require(library.Get("MASTER_PLANNER") is { Card.IsSupported: true } planner &&
            planner.Card.Effects.Single().Kind == EffectKind.MasterPlanner, "Master Planner enables Sly for played Skills");

        var regent = library.Characters.Single(character => character.Id.Entry == "REGENT");
        var ironclad = library.Characters.Single(character => character.Id.Entry == "IRONCLAD");
        var rival = library.Setup(ironclad);
        var match = new Duel(library.Setup(regent), rival, 74);
        Play(match, charge);
        Require(match.PendingTransformCount(PlayerSide.One) == 2 && match.DrawPileChoices(PlayerSide.Two).Count == 0,
            "Charge left a private choice");
        Require(match.ChooseDrawPileCards(PlayerSide.One, [0, 1]).Success, "Charge resolved");
        var chosenToken = library.Get("MINION_DIVE_BOMB")!.Card;
        Require(chosenToken.Cost == 0 && chosenToken.Effects.SequenceEqual([new CardEffect(EffectKind.Attack, 11)]),
            "native transform token");
        Require(match.View(PlayerSide.One).Energy == 2, "Charge energy");
        Play(match, bulwark);
        Require(match.View(PlayerSide.One).Block == 12 && match.View(PlayerSide.One).Forge == 10 &&
            match.View(PlayerSide.One).Hand.Single(card => card.Id == "SOVEREIGN_BLADE").Retain,
            "Forge placed the native blade in hand");
        Require(match.View(PlayerSide.Two).Health == rival.MaxHealth && match.View(PlayerSide.One).PlannedDamage == 0,
            "native commands changed no rival HP during planning");
        match.EndTurn(PlayerSide.One);
        match.EndTurn(PlayerSide.Two);
        var hand = match.View(PlayerSide.One).Hand.ToList();
        Require(match.Play(PlayerSide.One, hand.FindIndex(card => card.Id == "SOVEREIGN_BLADE")).Success,
            "native blade played");
        Require(match.View(PlayerSide.Two).Health == rival.MaxHealth && match.View(PlayerSide.One).PlannedDamage == 20,
            "Blade queued 20 damage without applying it");
    }

    internal static async Task VerifyForecast(DuelCombatRoom room, DuelCombatFeedback feedback)
    {
        const PlayerSide dealer = PlayerSide.One, defender = PlayerSide.Two;
        var maxHp = Math.Min(room.LocalPlayer.Creature.MaxHp, room.RivalPlayer.Creature.MaxHp);
        var match = new Duel(new DuelSetup("Dealer", maxHp, [])
            { StartingOrbSlots = 3, StartsWithLightning = true },
            new DuelSetup("Defender", maxHp, []));
        Play(match, new DuelCard("DEBUFF", "Debuff", 0, new(EffectKind.Vulnerable, 2),
            new(EffectKind.Poison, 3), new(EffectKind.Doom, 4)));
        Play(match, new DuelCard("DEFEND", "Defend", 0, new(EffectKind.Buffer, 1), new(EffectKind.Thorns, 3)), defender);
        match.EndTurn(dealer);
        match.EndTurn(defender);

        feedback.Refresh(match, dealer);
        var rival = room.RivalActor.Entity;
        Require(rival.GetPowerAmount<VulnerablePower>() == 1 && rival.GetPowerAmount<PoisonPower>() == 3 &&
            rival.GetPowerAmount<DoomPower>() == 4 && match.PublicView(defender).Vulnerable == 0,
            "next hand sees the dealer's surviving queued debuffs on the native target");
        var hand = room.LocalPlayer.PlayerCombatState!.Hand;
        var strike = room.State.CreateCard(ModelDb.Card<StrikeIronclad>(), room.LocalPlayer);
        hand.AddInternal(strike);
        try
        {
            strike.UpdateDynamicVarPreview(CardPreviewMode.Normal, rival, strike.DynamicVars);
            var description = strike.GetDescriptionForPile(PileType.Hand, rival);
            Require(strike.DynamicVars.Damage.PreviewValue == 9 && description.Contains('9'),
                $"native Strike description against private Vulnerable was {description}");
        }
        finally
        {
            hand.RemoveInternal(strike);
            room.State.RemoveCard(strike);
        }

        var hit = Play(match, new DuelCard("HIT", "Hit", 0, new CardEffect(EffectKind.Attack, 6)));
        feedback.Refresh(match, dealer);
        Require(hit.Events.Any(e => e.BufferConsumed) && rival.GetPowerAmount<BufferPower>() == 0 &&
            match.PublicView(defender).Buffer == 1, "native Buffer is spent only in the attacker's forecast");
        var recoil = room.LocalActor.FindChild("PlanningForecast", true, false) as Label;
        Require(hit.Events.Any(e => e.Kind == CombatEventKind.Retaliation && e.Source == DamageSource.Thorns && e.HealthLost == 3)
            && recoil?.IsVisibleInTree() == true && recoil.Text.Contains($"{maxHp - 3} HP"),
            "attacker sees impending Thorns HP loss on their own bar");

        Play(match, new DuelCard("PHASE", "Phase", 0, new CardEffect(EffectKind.Intangible, 1)), defender);
        feedback.Refresh(match, defender);
        var icons = room.RivalActor.IntentContainer.GetChildren().OfType<NIntent>().ToArray();
        Require(icons.Length == 2 && icons[0].GetNode<RichTextLabel>("%Value").GetParsedText() == "1" &&
            icons[0].GetNode<RichTextLabel>("%Value").GetThemeColor("default_color") == DuelIntentDisplay.SourceColor(DamageSource.Lightning)
            && room.LocalActor.Entity.GetPowerAmount<BufferPower>() == 1 && room.LocalActor.Entity.GetPowerAmount<VulnerablePower>() == 0,
            "defender sees one yellow Lightning damage and an anonymous debuff intent while retaining Buffer");
        // The tint shader must compile (a failed one lists no uniforms and draws the icon untinted).
        Require(icons[0].GetNode<Sprite2D>("%Intent").Material is ShaderMaterial { Shader: { } tinted } &&
            tinted.GetShaderUniformList().Count == 1, "the Lightning intent icon carries a compiled tint shader");

        Play(match, new DuelCard("RETURN", "Return", 0, new CardEffect(EffectKind.Attack, 6)), defender);
        match.EndTurn(dealer);
        match.EndTurn(defender);
        Play(match, new DuelCard("GUARD", "Guard", 0, new(EffectKind.Block, 3), new(EffectKind.Buffer, 1)));
        feedback.Refresh(match, defender);
        match.EndTurn(dealer);
        var result = match.EndTurn(defender);
        var replay = feedback.PlayClash(result.Playback!, result.ResolvedRound, defender);
        var sawRetaliation = false;
        var sawPoison = false;
        while (!replay.IsCompleted)
        {
            foreach (var number in room.Room.CombatVfxContainer.GetChildren().OfType<NDamageNumVfx>())
            {
                var label = number.GetNode<Label>("Label");
                var color = label.GetThemeColor("font_color");
                sawRetaliation |= color == DuelIntentDisplay.SourceColor(DamageSource.Thorns) && label.Text == "3";
                sawPoison |= color == DuelIntentDisplay.SourceColor(DamageSource.Poison);
            }
            await room.Room.ToSignal(room.Room.GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        await replay;
        var dealerAfter = match.View(dealer);
        var defenderAfter = match.View(defender);
        Require(sawRetaliation && sawPoison && rival.CurrentHp == dealerAfter.Health && rival.Block == 0 &&
            rival.GetPowerAmount<BufferPower>() == 0 && room.LocalActor.Entity.CurrentHp == defenderAfter.Health &&
            room.LocalActor.Entity.GetPowerAmount<PoisonPower>() == defenderAfter.Poison,
            $"native replay damage numbers (Thorns {sawRetaliation}, Poison {sawPoison}), final HP, Block, Buffer and Poison");
    }

    private static DuelCard Captured(CardLibrary library, string id)
    {
        var entry = library.Get(id);
        Require(entry?.NativeCommandsCaptured == true, $"native commands were captured for {id}");
        return entry!.Card;
    }

    private static PlayResult Play(Duel match, DuelCard card, PlayerSide side = PlayerSide.One)
    {
        Require(match.AddToHand(side, card), $"injected {card.Id}");
        var play = match.Play(side, match.View(side).Hand.Count - 1);
        Require(play.Success, $"played {card.Id}");
        return play;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException($"Native card checkpoint failed: {message}.");
    }
}
