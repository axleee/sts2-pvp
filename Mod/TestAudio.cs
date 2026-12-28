using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Audio;

namespace StsPvp;

/// <summary>Games the test scripts start stay silent (their windows are watched, not listened to).</summary>
internal static class TestAudio
{
    private static readonly bool testing = new[] { "STSPVP_SWEEP", "STSPVP_SMOKE", "STSPVP_ONLINE" }
        .Any(name => System.Environment.GetEnvironmentVariable(name) is { Length: > 0 });

    internal static void Install(Harmony harmony)
    {
        if (testing)
            harmony.Patch(AccessTools.Method(typeof(NAudioManager), nameof(NAudioManager.SetMasterVol)),
                prefix: new HarmonyMethod(typeof(TestAudio), nameof(Mute)));
    }

    /// <summary>For a volume the game set before the mod loaded.</summary>
    internal static void Silence()
    {
        if (testing)
            NGame.Instance?.AudioManager.SetMasterVol(0f);
    }

    private static void Mute(ref float volume) => volume = 0f;
}
