using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using StsPvp.Combat;

namespace StsPvp;

internal sealed class DuelActorAttachments(DuelCombatRoom room, NCreature actor, bool mirrored)
{
    private Player Player => actor.Entity.Player!;
    private NSovereignBladeVfx? blade;
    private SovereignBlade? bladeCard;
    private int forge;
    internal DuelOrbs Orbs { get; } = new(actor, mirrored);
    // -1: nothing applied since this room was mounted, so the first update always syncs Osty.
    private int ostyHp = -1;
    private DuelFoolArrows? arrows;
    internal NCreature? OstyActor { get; private set; }

    internal void Update(PlayerView view)
    {
        Orbs.Update(view);
        UpdateBlade(view.Forge);
        SetOsty(view.Shield);
        var needsBow = !mirrored && view.Hand.Any(card => card.Effects.Any(effect => effect.Kind == EffectKind.Shoot));
        if (view.Arrows > 0 || view.ImpaledHitsRemaining > 0 || needsBow)
            arrows ??= new DuelFoolArrows(Player, mirrored ? room.LocalActor : room.RivalActor);
        arrows?.Update(view.Arrows, view.ImpaledHitsRemaining, needsBow);
    }

    private void UpdateBlade(int value)
    {
        if (forge == value)
            return;
        forge = value;
        if (value == 0)
        {
            blade?.RemoveSovereignBlade();
            blade = null;
            bladeCard = null;
            return;
        }
        var creating = blade is null;
        if (creating)
        {
            bladeCard = (SovereignBlade)ModelDb.Card<SovereignBlade>().ToMutable();
            bladeCard.Owner = Player;
            blade = NSovereignBladeVfx.Create(bladeCard)
                ?? throw new InvalidOperationException("Missing native Sovereign Blade visual.");
            actor.AddChild(blade);
            if (mirrored)
                blade.Scale *= new Vector2(-1, 1);
        }
        var damage = ModelDb.Card<SovereignBlade>().DynamicVars.Damage.BaseValue + value;
        bladeCard!.AddDamage(damage - bladeCard.DynamicVars.Damage.BaseValue);
        blade!.Forge((float)damage, creating);
    }

    internal void AttackBlade(Vector2 target) => blade?.Attack(target);

    internal void SetOsty(int hp)
    {
        if (ostyHp == hp)
            return;
        ostyHp = hp;
        // Osty is the side's single shield: one native Osty per player for the whole duel. The
        // player model outlives each room mount, and the planning snapshot, native Summon and
        // hooks all use the player's first Osty pet, so a new pet per mount left them reading a
        // stale one (an order-dependent Osty HP online).
        var pet = OstyActor?.Entity ?? Player.PlayerCombatState!.Pets.FirstOrDefault(creature => creature.Monster is Osty);
        if (OstyActor is null && (hp > 0 || pet is not null))
        {
            if (pet is null)
            {
                // Keep his native actor and owner association without adding another target
                // to the enemy list.
                pet = room.State.CreateCreature(ModelDb.Monster<Osty>().ToMutable(), CombatSide.Player, null);
                Player.PlayerCombatState!.AddPetInternal(pet);
                pet.SetMaxHpInternal(hp);
                pet.SetCurrentHpInternal(hp);
            }
            // A native Summon in this room may have made his node already.
            var existing = room.Room.GetCreatureNode(pet);
            OstyActor = existing ?? NCreature.Create(pet) ?? throw new InvalidOperationException("Missing native Osty visual.");
            if (existing is null)
            {
                actor.GetParent().AddChild(OstyActor);
                actor.GetParent().MoveChild(OstyActor, actor.GetIndex());
            }
            OstyActor.SetIsInteractable(false, true);
            AccessTools.Field(typeof(NCreature), "_isRemotePlayerOrPet").SetValue(OstyActor, false);
            OstyActor.GetNode<NCreatureStateDisplay>("%HealthBar").AnimateIn(HealthBarAnimMode.None);
            if (mirrored && existing is null)
                DuelCombatRoom.MirrorBody(OstyActor);
        }
        if (OstyActor is null)
            return;
        OstyActor.Visible = hp > 0;
        if (hp == 0)
        {
            OstyActor.Entity.SetCurrentHpInternal(0);
            return;
        }
        OstyActor.Entity.SetMaxHpInternal(hp);
        OstyActor.Entity.SetCurrentHpInternal(hp);
        OstyActor.ScaleAndPositionOsty(hp, 0);
        if (mirrored)
            OstyActor.Position = actor.Position + NCreature.GetOstyOffsetFromPlayer(OstyActor.Entity) * new Vector2(-1, 1);
        var bar = OstyActor.GetNode<NCreatureStateDisplay>("%HealthBar").GetNode<NHealthBar>("%HealthBar");
        bar.RefreshValues();
        bar.FadeInHpLabel(0);
    }
}
