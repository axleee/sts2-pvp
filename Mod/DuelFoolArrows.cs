using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.FoolArrows;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Vfx;

namespace StsPvp;

// The starter duel tracks a single lodged arrow, whose retrieval counter belongs
// to its shooter. The native status and the embedded sprite belong on the target.
//
// The display reconciles with the target creature on every update instead of remembering
// what it applied: a perspective's room is unmounted and remounted every round, which
// builds a new display while the creature (and any Impaled already on it) persists.
internal sealed class DuelFoolArrows(Player shooter, NCreature target)
{
    private static readonly Action<PowerModel> NotifyHitCounter =
        AccessTools.MethodDelegate<Action<PowerModel>>(AccessTools.DeclaredMethod(typeof(PowerModel), "InvokeDisplayAmountChanged"));

    internal void Update(int available, int hitsRemaining, bool needsBow)
    {
        var player = shooter.PlayerCombatState!;
        var total = available + (hitsRemaining > 0 ? 1 : 0);
        while (player.Arrows.Count < Math.Max(total, needsBow ? 1 : 0))
            player.GainArrow();
        for (var index = 0; index < player.Arrows.Count; index++)
        {
            var slot = player.Arrows[index];
            var status = (hitsRemaining > 0 && index == 0) || index >= total ?
                ArrowStatus.Away : ArrowStatus.Retrieved;
            if (slot.Status != status)
                slot.Status = status;
        }

        var lodged = target.Entity.GetPowerInstances<ImpaledPower>()
            .Where(power => power.Applier == shooter.Creature).ToList();
        var sprites = target.Visuals.FindChildren("*", "", true, false).OfType<NImpaledArrowVfx>()
            .Where(sprite => !sprite.IsQueuedForDeletion()).ToList();
        if (hitsRemaining == 0)
        {
            foreach (var power in lodged)
                power.RemoveInternal();
            foreach (var sprite in sprites)
                sprite.QueueFree();
            return;
        }

        foreach (var extra in lodged.Skip(1))
            extra.RemoveInternal();
        var impaled = lodged.FirstOrDefault();
        if (impaled is null)
        {
            impaled = (ImpaledPower)ModelDb.Power<ImpaledPower>().ToMutable();
            impaled.Applier = shooter.Creature;
            ((StringVar)impaled.DynamicVars["Applier"]).StringValue = shooter.Character.Title.GetFormattedText();
            impaled.AddArrow(player.Arrows[0]);
            impaled.HitCounter = hitsRemaining;
            impaled.ApplyInternal(target.Entity, 1, true);
        }
        else if (impaled.HitCounter != hitsRemaining)
        {
            impaled.HitCounter = hitsRemaining;
            NotifyHitCounter(impaled);
        }

        foreach (var sprite in sprites.Skip(1))
            sprite.QueueFree();
        if (sprites.Count == 0 && NImpaledArrowVfx.Create(target.Entity, player.Arrows[0]) is { } visual)
            target.Visuals.AddChild(visual);
    }
}
