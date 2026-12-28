using System;
using System.Collections.Generic;

namespace StsPvp.Combat;

/// <summary>
/// Native relics (and one potion) whose rule the duel resolves itself, by native id: they change
/// something only the duel owns (energy and Block kept between rounds, HP lost at a clash, a death
/// at the clash, what Weak or Vulnerable are worth). A side brings them in <see cref="DuelSetup.Relics"/>.
/// </summary>
public static class DuelRelics
{
    /// <summary>Unspent energy carries over from round 2 on.</summary>
    public const string IceCream = "ICE_CREAM";
    /// <summary>The hand is never discarded at the end of a turn.</summary>
    public const string RunicPyramid = "RUNIC_PYRAMID";
    /// <summary>Up to <see cref="ClampBlock"/> Block is kept between rounds.</summary>
    public const string SturdyClamp = "STURDY_CLAMP";
    /// <summary>20 Block on round 1, still there on round 2 (natively Blur).</summary>
    public const string DiamondDiadem = "DIAMOND_DIADEM";
    /// <summary>Once: a death heals to half of max HP instead.</summary>
    public const string LizardTail = "LIZARD_TAIL";
    /// <summary>Each HP loss is 1 smaller.</summary>
    public const string TungstenRod = "TUNGSTEN_ROD";
    /// <summary>At most <see cref="RemnantCap"/> HP lost per round.</summary>
    public const string BeatingRemnant = "BEATING_REMNANT";
    /// <summary>The owner's attacks that would take 1-4 HP take 5.</summary>
    public const string TheBoot = "THE_BOOT";
    /// <summary>3 more Strength while at or below half of max HP.</summary>
    public const string RedSkull = "RED_SKULL";
    /// <summary>The first Strength gained is doubled.</summary>
    public const string RuinedHelmet = "RUINED_HELMET";
    /// <summary>Drawing a card whenever the hand is emptied by a play.</summary>
    public const string UnceasingTop = "UNCEASING_TOP";
    /// <summary>No draws besides the round's hand (its 2 extra cards are a round bonus).</summary>
    public const string Fiddle = "FIDDLE";
    /// <summary>The oldest orb's passive triggers once more.</summary>
    public const string GoldPlatedCables = "GOLD_PLATED_CABLES";
    /// <summary>Lightning is worth 1 more.</summary>
    public const string InfusedCore = "INFUSED_CORE";
    /// <summary>Vulnerable adds 25% more to the owner's attacks.</summary>
    public const string PaperPhrog = "PAPER_PHROG";
    /// <summary>Weak takes 15% more off attacks against the owner.</summary>
    public const string PaperKrane = "PAPER_KRANE";
    /// <summary>Breaking the rival's Block applies 2 Vulnerable.</summary>
    public const string HandDrill = "HAND_DRILL";

    /// <summary>The potion that prevents a death (30% of max HP) from the belt.</summary>
    public const string FairyInABottle = "FAIRY_IN_A_BOTTLE";

    internal const int ClampBlock = 10, DiademBlock = 20, RemnantCap = 20, BootDamage = 5, SkullStrength = 3,
        DrillVulnerable = 2, PhrogPercent = 25;

    public static readonly IReadOnlySet<string> Resolved = new HashSet<string>(StringComparer.Ordinal)
    {
        IceCream, RunicPyramid, SturdyClamp, DiamondDiadem, LizardTail, TungstenRod, BeatingRemnant, TheBoot, RedSkull,
        RuinedHelmet, UnceasingTop, Fiddle, GoldPlatedCables, InfusedCore, PaperPhrog, PaperKrane, HandDrill
    };
}
