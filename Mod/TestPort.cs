using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Connection;

namespace StsPvp;

/// <summary>
/// The local port of the online tests (-fastmp): the game's own 33771, or STSPVP_ONLINE_PORT so that
/// several pairs of test games can run side by side.
/// </summary>
internal static class TestPort
{
    internal static readonly ushort Value =
        ushort.TryParse(System.Environment.GetEnvironmentVariable("STSPVP_ONLINE_PORT"), out var port) ? port : (ushort)33771;

    /// <summary>The run seed's last part, to play a failed match again; null for a random one.</summary>
    internal static readonly string? RunSeed =
        System.Environment.GetEnvironmentVariable("STSPVP_ONLINE_RUN") is { Length: > 0 } run ? run : null;

    internal static void Install(Harmony harmony)
    {
        if (Value != 33771)
            harmony.Patch(AccessTools.GetDeclaredConstructors(typeof(ENetClientConnectionInitializer), false).Single(),
                prefix: new HarmonyMethod(typeof(TestPort), nameof(Use)));
    }

    private static void Use(ref ushort __2) => __2 = Value;
}
