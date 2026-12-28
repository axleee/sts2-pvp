using Godot;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>Plays already-resolved duel events on the active room's native combatants.</summary>
internal sealed class DuelCombatFeedback
{
    private readonly DuelCombatRoom room;
    private readonly DuelCreatureDisplay local;
    private readonly DuelCreatureDisplay rival;
    private readonly DuelIntentDisplay intents;
    private PlayerSide perspective;
    private int previewGeneration;
    private PlayerView? publicRival;

    internal DuelCombatFeedback(DuelCombatRoom room)
    {
        this.room = room;
        local = new(room.LocalActor);
        rival = new(room.RivalActor, opposingPlayer: true);
        intents = new(room.RivalActor, room.LocalActor);
    }

    internal void Refresh(Duel duel, PlayerSide side)
    {
        perspective = side;
        var owner = duel.View(side);
        var opponent = duel.PublicView(side == PlayerSide.One ? PlayerSide.Two : PlayerSide.One);
        local.Update(owner);
        publicRival = opponent;
        var planning = duel.Outcome == DuelOutcome.InProgress;
        rival.Update(opponent, planning ? owner : null);
        room.RefreshAttachments(owner, opponent);
        if (planning) local.ForecastRetaliation(owner);
        else local.ClearForecast();
        rival.Forecast(owner, opponent, planning);
        intents.Refresh(owner, planning);
    }

    internal void PlayCard(DuelCard card, PlayerView before, PlayerView after, IReadOnlyList<CombatEvent> events)
    {
        NativeCombatAudio.PlayCard();
        room.PlayOrbCardSounds(events);
        if (after.Forge > before.Forge)
            NativeCombatAudio.Forged(before.Forge == 0);
        var attack = card.Effects.Any(effect => effect.Kind is EffectKind.Attack or EffectKind.AttackFromBlock
            or EffectKind.OstyAttack or EffectKind.Shoot or EffectKind.BladeAttack);
        var windup = AnimateAction(true, card.Id, attack);
        var generation = previewGeneration;
        Tween? hits = null;
        foreach (var item in events)
        {
            if (item.Side == perspective && item.Kind != CombatEventKind.Retaliation || item.Kind == CombatEventKind.Debuff)
            {
                Impact(item, card.Id, preview: true);
                continue;
            }
            if (hits is null)
            {
                hits = room.Room.CreateTween();
                hits.TweenInterval(windup);
            }
            hits.TweenCallback(Callable.From(() =>
            {
                if (Active && generation == previewGeneration) Impact(item, card.Id, preview: true);
            }));
            hits.TweenInterval(0.09);
        }
        if (after.Health > before.Health)
            VfxCmd.PlayVfx(local.Actor.VfxSpawnPosition, VfxCmd.healPath, room.Room.CombatVfxContainer);
    }

    internal async Task PlayClash(ClashPlayback playback, int round, PlayerSide current)
    {
        perspective = current;
        previewGeneration++;
        var opponent = current == PlayerSide.One ? PlayerSide.Two : PlayerSide.One;
        // The mounted enemy's power icons also drive native hand damage previews.
        // Discard the viewer's private forecast before replaying committed events.
        if (publicRival is not null) rival.Update(publicRival);
        SetAtLock(local, true, playback.ForSide(current));
        SetAtLock(rival, false, playback.ForSide(opponent));
        if (NEnemyTurnBanner.Create() is { } banner)
            room.Room.CombatVfxContainer.AddChild(banner);
        foreach (var item in playback.Prelude)
            Impact(item, null);
        // The ledger has already committed both sides' hits, including when both are lethal.
        // Show the rival's sequence first so their turn reads like a normal enemy action.
        foreach (var side in new[] { opponent, current })
        {
            var actions = playback.ForSide(side).Actions;
            for (var index = 0; index < actions.Count; index++)
            {
                if (!Active) return;
                var action = actions[index];
                var isLocal = side == current;
                if (!isLocal) intents.Perform(actions.Skip(index), action.Name);
                var passiveOrb = action.CardId is null && action.Events.Any(item =>
                    item.Source is DamageSource.Lightning or DamageSource.Dark or DamageSource.Glass);
                var delay = passiveOrb ? 0.10 : AnimateAction(isLocal, action.CardId, action.IsAttack);
                await Wait(delay);
                foreach (var item in action.Events)
                {
                    if (!Active) return;
                    Impact(item, action.CardId);
                    if (action.Events.Count > 1) await Wait(0.09);
                }
                if (!Active) return;
                await Wait(0.15);
            }
            if (!Active) return;
            if (side == opponent) intents.Finish();
        }
        if (!Active) return;
        foreach (var item in playback.Aftermath)
            Impact(item, null);
        local.TickDurations();
        rival.TickDurations();
        if (playback.Aftermath.Count > 0) await Wait(0.24);
    }

    private bool Active => GodotObject.IsInstanceValid(room.Room) && room.Room.IsInsideTree() &&
        !room.Room.IsQueuedForDeletion();

    private async Task Wait(double seconds)
    {
        if (Active)
            await room.Room.ToSignal(room.Room.GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
    }

    private void SetAtLock(DuelCreatureDisplay display, bool isLocal, ClashSidePlayback side)
    {
        display.ClearForecast();
        display.SetVitals(side.HealthAtLock, side.BlockAtLock);
        display.SetDefenses(side.BufferAtLock, side.IntangibleAtLock);
        room.SetOstyShield(isLocal, side.ShieldAtLock);
    }

    private double AnimateAction(bool isLocal, string? cardId, bool attack)
    {
        var actor = isLocal ? local.Actor : rival.Actor;
        var character = (isLocal ? room.LocalPlayer : room.RivalPlayer).Character;
        if (cardId == "SOVEREIGN_BLADE")
        {
            actor.SetAnimationTrigger(character.Id.Entry == "REGENT" ? "sovereignBladeTrigger" : CreatureAnimator.castTrigger);
            SfxCmd.Play("event:/sfx/characters/regent/regent_sovereign_blade");
            room.AnimateBlade(isLocal);
            return 0.25;
        }
        if (cardId == "UNLEASH" && room.OstyActor(isLocal) is { } osty)
        {
            osty.SetAnimationTrigger(CreatureAnimator.attackTrigger);
            return 0.22;
        }
        var recipe = cardId is null ? null : NativeCardCapture.Presentation(cardId);
        if (recipe?.Visual is { } visual)
            AddEffect(visual((isLocal ? rival : local).Actor.Entity));
        var trigger = recipe?.Animation ?? (attack ? CreatureAnimator.attackTrigger : CreatureAnimator.castTrigger);
        // TriggerAnim selects the character's native attack/cast/power cue and dispatches to its animator.
        _ = CreatureCmd.TriggerAnim(actor.Entity, trigger, 0);
        if (recipe?.AttackerVfx is { Length: > 0 } vfx)
            VfxCmd.PlayVfx(actor.VfxSpawnPosition, vfx, room.Room.CombatVfxContainer);
        NativeCombatAudio.PlayCue(recipe?.AttackerSfx, recipe?.TemporaryAttackerSfx);
        return Math.Clamp(attack ? character.AttackAnimDelay : character.CastAnimDelay, 0.12, 0.45);
    }

    private void Impact(CombatEvent item, string? cardId, bool preview = false)
    {
        var isLocal = item.Side == perspective;
        var display = isLocal ? local : rival;
        var node = display.Actor;
        var layer = room.Room.CombatVfxContainer;
        if (item.Kind == CombatEventKind.Defeat)
        {
            SfxCmd.PlayDeath(isLocal ? room.LocalPlayer : room.RivalPlayer);
            node.SetAnimationTrigger(CreatureAnimator.deathTrigger);
            return;
        }
        // A death prevented (Fairy in a Bottle, Lizard Tail): the HP bar comes back up.
        if (item.Kind == CombatEventKind.Revive)
        {
            VfxCmd.PlayVfx(node.VfxSpawnPosition, VfxCmd.healPath, layer);
            if (!preview) display.SetVitals(item.HealthAfter ?? item.Amount, node.Entity.Block);
            return;
        }
        if (item.Kind == CombatEventKind.Block && item.Amount > 0)
        {
            NativeCombatAudio.Impact(item);
            VfxCmd.PlayVfx(node.VfxSpawnPosition, VfxCmd.blockPath, layer);
            return;
        }
        if (item.Kind == CombatEventKind.Debuff)
        {
            if (!preview) display.GainDebuff(item.Label, item.Amount);
            NativeCombatAudio.Impact(item);
            return;
        }
        if (item.Kind is not (CombatEventKind.Hit or CombatEventKind.Retaliation or CombatEventKind.Poison or CombatEventKind.DoomExecution))
            return;
        if (item.Kind == CombatEventKind.Retaliation)
            cardId = null;
        if (!preview && isLocal)
            room.PlayOrbHitSound(item, cardId);
        var recipe = cardId is null ? null : NativeCardCapture.Presentation(cardId);
        if (cardId == "SOVEREIGN_BLADE")
        {
            AddEffect(NBigSlashVfx.Create(node.Entity));
            AddEffect(NBigSlashImpactVfx.Create(node.Entity));
        }
        else
        {
            var vfx = item.Source == DamageSource.Lightning
                ? VfxCmd.lightningPath : recipe?.HitVfx;
            if (!string.IsNullOrEmpty(vfx))
                VfxCmd.PlayVfx(recipe?.AtBase == true ? node.GlobalPosition : node.VfxSpawnPosition, vfx, layer);
        }
        NativeCombatAudio.Impact(item, cardId, blockBroken: !preview && node.Entity.Block > 0 &&
            item.Blocked == node.Entity.Block && item.HealthLost > 0);
        if (item.Blocked > 0)
            AddEffect(NBlockSparkVfx.Create(node.Entity));
        if (item.BufferConsumed && !preview) display.ConsumeBuffer();
        if (item.BufferConsumed || item.Blocked > 0 && item.HealthLost == 0 && item.Shielded == 0)
            AddEffect(NDamageBlockedVfx.Create(node.Entity));
        if (item.HealthLost > 0)
        {
            node.SetAnimationTrigger(CreatureAnimator.hitTrigger);
            DamageNumber(node, item.HealthLost, item.Source);
        }
        if (item.Shielded > 0 && room.OstyActor(isLocal) is { } osty)
        {
            osty.SetAnimationTrigger(CreatureAnimator.hitTrigger);
            DamageNumber(osty, item.Shielded, item.Source);
            if (!preview) room.SetOstyShield(isLocal, Math.Max(0, osty.Entity.CurrentHp - item.Shielded));
        }
        if (!preview)
        {
            display.SetVitals(node.Entity.CurrentHp - item.HealthLost, node.Entity.Block - item.Blocked);
            if (item.Kind == CombatEventKind.Poison)
                display.ConsumePoison();
        }
    }

    private void DamageNumber(NCreature node, int amount, DamageSource source)
    {
        var number = NDamageNumVfx.Create(node.VfxSpawnPosition, amount);
        if (number is null) return;
        AddEffect(number);
        if (DuelIntentDisplay.SourceColor(source) is { } tint)
            number.GetNode<Label>("Label").AddThemeColorOverride("font_color", tint);
    }

    private void AddEffect(Node? effect)
    {
        if (effect is not null) room.Room.CombatVfxContainer.AddChild(effect);
    }
}
