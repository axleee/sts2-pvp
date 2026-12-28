using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace StsPvp;

// Multiplayer opens a mode list in the main menu's own text buttons:
// "Normal" (the native co-op multiplayer submenu), "PvP" and "Back".
// PvP opens a second list: "Host Duel" / "Host Blitz" (the PvP lobby and character select), "Join" (friends'
// PvP lobbies) and "Back". The lists reuse copies of the native Multiplayer button, so font,
// hover reticle and sounds match.
internal static class PvpMenu
{
    internal const string NormalName = "PvpModeNormal";
    internal const string QuickPvpName = "PvpModeQuick";
    internal const string BackName = "PvpModeBack";
    internal const string HostName = "PvpQuickHost";
    internal const string HostBlitzName = "PvpQuickHostBlitz";
    internal const string JoinName = "PvpQuickJoin";
    internal const string QuickBackName = "PvpQuickBack";

    private enum Level { Main, Modes, Quick }

    private static NMainMenu? menu;
    private static readonly List<NMainMenuTextButton> modeButtons = [];
    private static readonly List<NMainMenuTextButton> quickButtons = [];
    private static readonly Dictionary<Control, bool> mainButtons = [];
    private static Level shown = Level.Main;

    // The arena mounts in this layer above the main menu.
    internal static Control? ArenaHost { get; private set; }
    internal static NMainMenu? Menu => menu is not null && GodotObject.IsInstanceValid(menu) ? menu : null;
    internal static bool ModeListOpen => shown == Level.Modes;
    internal static bool QuickListOpen => shown == Level.Quick;

    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NMainMenu), nameof(NMainMenu._Ready)),
            prefix: new HarmonyMethod(typeof(PvpMenu), nameof(AddModeButtons)),
            postfix: new HarmonyMethod(typeof(PvpMenu), nameof(AttachArenaHost)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NMainMenu), nameof(NMainMenu.OpenMultiplayerSubmenu), [typeof(NButton)]),
            prefix: new HarmonyMethod(typeof(PvpMenu), nameof(OpenModeList)));
        harmony.Patch(AccessTools.DeclaredPropertyGetter(typeof(NMainMenu), nameof(NMainMenu.DefaultFocusedControl)),
            prefix: new HarmonyMethod(typeof(PvpMenu), nameof(ListFocus)));
    }

    // Runs before NMainMenu._Ready so its focus logic (hover reticles) also
    // connects to the copies.
    private static void AddModeButtons(NMainMenu __instance)
    {
        menu = __instance;
        modeButtons.Clear();
        quickButtons.Clear();
        mainButtons.Clear();
        shown = Level.Main;
        var container = __instance.GetNode<Control>("MainMenuTextButtons");
        var source = container.GetNode<NMainMenuTextButton>("MultiplayerButton");
        var index = source.GetIndex();
        foreach (var (list, name, text, action) in new (List<NMainMenuTextButton>, string, string, Action)[]
        {
            (modeButtons, NormalName, "Normal", OpenNormal),
            (modeButtons, QuickPvpName, "PvP", () => Show(Level.Quick)),
            (modeButtons, BackName, "Back", () => Show(Level.Main)),
            (quickButtons, HostName, "Host Duel", OpenHost),
            (quickButtons, HostBlitzName, "Host Blitz", OpenHostBlitz),
            (quickButtons, JoinName, "Join", OpenJoin),
            (quickButtons, QuickBackName, "Back", () => Show(Level.Modes)),
        })
        {
            var copy = (NMainMenuTextButton)source.Duplicate((int)(Node.DuplicateFlags.Groups |
                Node.DuplicateFlags.Scripts | Node.DuplicateFlags.UseInstantiation));
            copy.Name = name;
            copy.Visible = false;
            container.AddChild(copy);
            container.MoveChild(copy, ++index);
            if (copy.label is { } label)
            {
                label.Text = text;
                Callable.From(() =>
                {
                    if (GodotObject.IsInstanceValid(label))
                        label.PivotOffset = label.Size * 0.5f;
                }).CallDeferred();
            }
            copy.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => action()));
            list.Add(copy);
        }
    }

    private static bool testStarted;

    private static void AttachArenaHost(NMainMenu __instance)
    {
        if (__instance.HasNode("PvpTestLayer"))
            return;
        var layer = new CanvasLayer { Name = "PvpTestLayer", Layer = 8, ProcessMode = Node.ProcessModeEnum.Always };
        var anchor = new Control { Name = "PvpArenaHost", MouseFilter = Control.MouseFilterEnum.Ignore };
        layer.AddChild(anchor);
        __instance.AddChild(layer);
        anchor.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        ArenaHost = anchor;
        GD.Print("[PvP Test] Multiplayer mode list attached");

        // A Blitz PvP match returns to the main menu between acts: a new menu must not restart the test.
        if (testStarted)
            return;
        testStarted = true;
        TestAudio.Silence();
        if (System.Environment.GetEnvironmentVariable("STSPVP_SWEEP") == "1")
            ArenaScreen.RunCardSweep(anchor);
        else if (System.Environment.GetEnvironmentVariable("STSPVP_SWEEP") == "loadout")
            ArenaScreen.RunLoadoutSweep(anchor);
        else if (System.Environment.GetEnvironmentVariable("STSPVP_SMOKE") == "1")
            ArenaScreen.RunSmoke(anchor);
    }

    private static bool OpenModeList()
    {
        Show(Level.Modes);
        return false;
    }

    // NMainMenu falls back to its first visible main button, and throws when
    // a list has hidden them all.
    private static bool ListFocus(ref Control __result)
    {
        var buttons = shown == Level.Modes ? modeButtons : shown == Level.Quick ? quickButtons : null;
        if (buttons is not { Count: > 0 })
            return true;
        __result = buttons[0];
        return false;
    }

    // Kept for callers that close the PvP lists (leaving a duel to the main menu).
    internal static void ShowModeList(bool open) => Show(open ? Level.Modes : Level.Main);

    private static void Show(Level list)
    {
        if (Menu is not { } main || shown == list)
            return;
        var container = main.GetNode<Control>("MainMenuTextButtons");
        if (shown == Level.Main)
        {
            mainButtons.Clear();
            foreach (var child in container.GetChildren().OfType<NMainMenuTextButton>())
                if (!modeButtons.Contains(child) && !quickButtons.Contains(child))
                {
                    mainButtons[child] = child.Visible;
                    child.Visible = false;
                }
        }
        else if (list == Level.Main)
        {
            foreach (var (button, visible) in mainButtons)
                if (GodotObject.IsInstanceValid(button))
                    button.Visible = visible;
        }
        foreach (var button in modeButtons)
            button.Visible = list == Level.Modes;
        foreach (var button in quickButtons)
            button.Visible = list == Level.Quick;
        shown = list;
    }

    // Escape on a list returns one level up.
    internal static bool HandleEscape()
    {
        if (shown == Level.Main || Menu is not { } main || main.SubmenuStack.SubmenusOpen)
            return false;
        Show(shown == Level.Quick ? Level.Modes : Level.Main);
        return true;
    }

    private static void OpenNormal() => Menu?.OpenMultiplayerSubmenu();

    private static void OpenHost()
    {
        if (Menu is { } main)
            PvpCharacterSelect.Open(main);
    }

    private static void OpenHostBlitz()
    {
        if (Menu is { } main)
            PvpCharacterSelect.Open(main, blitz: true);
    }

    private static void OpenJoin()
    {
        if (Menu is { } main)
            PvpJoin.Open(main);
    }
}
