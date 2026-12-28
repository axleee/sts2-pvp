using System;

namespace StsPvp.Combat;

/// <summary>Blitz PvP rules that need no game: how much health a run brings into its act's duel.</summary>
public static class BlitzRules
{
    /// <summary>
    /// Decks outgrow health over the acts, so act 2 and 3 duels multiply it (decided 2026-12-28):
    /// x1, x2, x3, on both current and max HP.
    /// </summary>
    public static int HealthScale(int act) => Math.Clamp(act + 1, 1, 3);

    /// <summary>
    /// The duel's health for a run at <paramref name="health"/>/<paramref name="maxHealth"/> in act
    /// <paramref name="act"/> (0-based): what the act left over, scaled. Dying in the run
    /// leaves exactly 1 HP in every act (decided 2026-12-28), so it never beats surviving; max HP still scales.
    /// </summary>
    public static (int Health, int MaxHealth) DuelHealth(int health, int maxHealth, int act, bool died)
    {
        var scale = HealthScale(act);
        var max = Math.Max(1, maxHealth);
        return (died ? 1 : Math.Clamp(health, 1, max) * scale, max * scale);
    }
}
