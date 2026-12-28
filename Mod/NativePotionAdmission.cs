using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;

namespace StsPvp;

/// <summary>
/// Which native potions can be used in a duel: the use runs natively in a duel transaction
/// (DuelCombatInput.UsePotion), so its script may issue only commands the duel records, apply only
/// handled powers, and override no hook besides OnUse. Fairy in a Bottle works from the belt: the
/// duel (or a native play that kills its owner) uses it. A potion that cannot be used stays in the belt and goes back to the run.
/// </summary>
internal static class NativePotionAdmission
{
    private static readonly Dictionary<Type, string?> gaps = [];

    internal static string? Gap(PotionModel potion)
    {
        var type = potion.GetType();
        if (gaps.TryGetValue(type, out var known))
            return known;
        // Never drunk by hand; the duel resolves it when its owner would die (DuelRelics.FairyInABottle).
        if (IsAutomatic(potion))
            return gaps[type] = null;
        string? gap = null;
        var hooks = Overridden(type).Where(name => name != "OnUse").Distinct().OrderBy(name => name, StringComparer.Ordinal).ToArray();
        if (hooks.Length > 0)
            gap = "hooks " + string.Join("/", hooks);
        else if (potion.TargetType == TargetType.AnyAlly)
            gap = "ally target";
        if (gap is null)
        {
            var members = UseMethods(type).SelectMany(NativeCardAdmission.Members).ToArray();
            gap = members.Select(Unsafe).OfType<string>().FirstOrDefault();
            gap ??= members.SelectMany(NativeCardAdmission.ReferencedTypes)
                .Where(other => typeof(PowerModel).IsAssignableFrom(other) && !other.IsAbstract).Distinct()
                .Select(power => NativeCardAdmission.PowerGap(power) is { } inner ? $"{power.Name}: {inner}" : null)
                .OfType<string>().FirstOrDefault();
        }
        gaps[type] = gap;
        return gap;
    }

    internal static bool IsAutomatic(PotionModel potion) => potion.Id.Entry == Combat.DuelRelics.FairyInABottle;

    /// <summary>The potion works in a duel (by hand, or by itself).</summary>
    internal static bool Usable(PotionModel potion) => Gap(potion) is null;

    // Gold is fine (Blitz has no use for it); procured potions are duel state.
    private static string? Unsafe(MemberInfo member)
    {
        var reason = NativeCardAdmission.UnsafeReference(member, inPower: false);
        if (reason == "outside the duel" && (member.DeclaringType?.Name == "PotionCmd" ||
            member.DeclaringType?.Name == "PlayerCmd" && member.Name == "GainGold"))
            return null;
        return reason;
    }

    private static IEnumerable<string> Overridden(Type potion)
    {
        for (var level = potion; level is not null && level != typeof(PotionModel); level = level.BaseType)
            foreach (var method in level.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                         BindingFlags.DeclaredOnly))
                if (method.IsVirtual && method.GetBaseDefinition().DeclaringType != level &&
                    !method.Name.StartsWith("get_", StringComparison.Ordinal))
                    yield return method.Name;
    }

    // OnUse plus its async state machine and compiler-generated closures.
    private static IEnumerable<MethodBase> UseMethods(Type type)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var method in type.GetMethods(all).Where(method => method.Name == "OnUse"))
            yield return method;
        foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
                     .Where(nested => nested.Name.StartsWith("<OnUse>", StringComparison.Ordinal) ||
                         nested.Name.StartsWith("<>c", StringComparison.Ordinal)))
            foreach (var method in nested.GetMethods(all))
                yield return method;
    }
}
