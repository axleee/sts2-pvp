using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.TopBar;
using MegaCrit.Sts2.Core.Saves;

namespace StsPvp;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    public static void Initialize()
    {
        var harmony = new Harmony("stspvp.pvp-test");
        // Always, even outside the launcher: this mod never syncs its profile with Steam Cloud.
        SteamCloudGuard.Install(harmony);
        if (System.Environment.GetEnvironmentVariable("STSPVP_TEST") != "1")
            return;

        PvpMenu.Install(harmony);
        PvpCharacterSelect.Install(harmony);
        BlitzMatch.Install(harmony);
        PvpInvite.Install(harmony);
        DuelPauseMenu.Install(harmony);
        DuelDraftScreen.Install(harmony);
        PvpJoin.Install(harmony);
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(NGame), nameof(NGame._Input)),
            prefix: new HarmonyMethod(typeof(ModEntry), nameof(HandleDuelInput)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NTopBarPauseButton), "OnRelease"),
            prefix: new HarmonyMethod(typeof(ModEntry), nameof(HandlePauseButton)));
        DuelCombatRoom.Install(harmony);
        NativeDuelExecution.Install(harmony);
        TestAudio.Install(harmony);
        TestPort.Install(harmony);
        DuelDamagePreview.Install(harmony);
        DuelCombatInput.Install(harmony);
        // A first-time tutorial popup in a duel waits for a click and only appears on profiles that
        // have not seen it: an online opponent's replayed turn would stall on it. None in duels.
        harmony.Patch(AccessTools.DeclaredMethod(typeof(SaveManager), nameof(SaveManager.SeenFtue)),
            postfix: new HarmonyMethod(typeof(ModEntry), nameof(NoTutorialsInDuels)));
        // Inside a duel, native card choices are routed and recorded (DuelInputs).
        NativeChoiceAutoPick.Install(harmony);
        GD.Print("[PvP Test] Launcher-only menu patch installed");
    }

    private static void NoTutorialsInDuels(ref bool __result)
    {
        if (DuelInputs.Context is not null)
            __result = true;
    }

    private static bool HandlePauseButton(NTopBarPauseButton __instance) =>
        !ArenaScreen.HandlePause(__instance);

    private static bool HandleDuelInput(NGame __instance, InputEvent __0)
    {
        PvpCharacterSelect.NoteInput(__0);
        if (__0 is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape } ||
            !PvpInvite.Close() && !ArenaScreen.HandleEscape() && !PvpMenu.HandleEscape())
            return true;
        __instance.GetViewport().SetInputAsHandled();
        return false;
    }
}
