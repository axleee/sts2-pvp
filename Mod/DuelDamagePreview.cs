using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Runs;

namespace StsPvp;

internal static class DuelDamagePreview
{
    [ThreadStatic] private static Creature? target;

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(CardModel), nameof(CardModel.UpdateDynamicVarPreview)),
            prefix: new HarmonyMethod(typeof(DuelDamagePreview), nameof(Begin)),
            finalizer: new HarmonyMethod(typeof(DuelDamagePreview), nameof(End)));
        harmony.Patch(AccessTools.Method(typeof(RunState), nameof(RunState.IterateHookListeners)),
            postfix: new HarmonyMethod(typeof(DuelDamagePreview), nameof(AddTargetPowers)));
    }

    private static void Begin(CardModel __instance, Creature? __1, out Creature? __state)
    {
        __state = target;
        var room = DuelCombatRoom.Current;
        target = room is not null && __1 == room.RivalPlayer.Creature &&
            __instance.Owner == room.LocalPlayer ? __1 : null;
    }

    private static void End(Creature? __state) => target = __state;

    private static void AddTargetPowers(RunState __instance, ICombatState? __0, ref IEnumerable<AbstractModel> __result)
    {
        if (target is not { } rival || DuelCombatRoom.Current is not { } room || room.Run != __instance || room.State != __0)
            return;
        // The opponent's coop hooks are disabled. Let the ordinary damage calculation
        // see only the projected defensive powers on this card's native preview target.
        var powers = rival.Powers.Where(power => power is VulnerablePower or IntangiblePower);
        __result = __result.Union(powers);
    }
}
