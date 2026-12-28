using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;
using MegaCrit.Sts2.addons.mega_text;

namespace StsPvp;

/// <summary>
/// The duel's pause menu: an instance of the native pause menu scene (backstop, "Paused" banner,
/// native buttons and back button) with the duel's own entries. The native script's setup is
/// skipped for this instance because it reads the run (RunManager, NRun) that a duel does not have.
/// </summary>
internal static class DuelPauseMenu
{
    internal const string NodeName = "DuelMenu";
    private const string ScenePath = "res://scenes/screens/pause_menu/pause_menu.tscn";
    private static readonly string[] NativeButtons = ["Resume", "Settings", "Compendium", "GiveUp", "Disconnect", "SaveAndQuit"];
    private static readonly HashSet<NPauseMenu> owned = new(ReferenceEqualityComparer.Instance);

    internal static void Install(Harmony harmony)
    {
        foreach (var name in new[] { nameof(NPauseMenu._Ready), nameof(NPauseMenu._ExitTree) })
            harmony.Patch(AccessTools.DeclaredMethod(typeof(NPauseMenu), name),
                prefix: new HarmonyMethod(typeof(DuelPauseMenu), nameof(SkipOwned)));
    }

    private static bool SkipOwned(NPauseMenu __instance) => !owned.Contains(__instance);

    /// <summary>
    /// Opens the menu over <paramref name="parent"/>. The first entry is Resume (also the back
    /// button); each entry closes the menu before running its action.
    /// </summary>
    internal static Control Show(Control parent, Control? backstopSource, IReadOnlyList<(string Text, Action Action)> entries)
    {
        var root = new Control { Name = NodeName, ZIndex = 1100, MouseFilter = Control.MouseFilterEnum.Stop };
        var backstop = backstopSource?.Duplicate() as Control;
        if (backstop is null)
            backstop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.75f) };
        backstop.Name = "Backstop";
        backstop.Visible = true;
        backstop.Modulate = Colors.White;
        backstop.MouseFilter = Control.MouseFilterEnum.Stop;
        root.AddChild(backstop);
        backstop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var menu = GD.Load<PackedScene>(ScenePath).Instantiate<NPauseMenu>(PackedScene.GenEditState.Disabled);
        owned.Add(menu);
        menu.TreeExited += () => owned.Remove(menu);
        root.AddChild(menu);
        parent.AddChild(root);
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        menu.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        menu.Visible = true;

        menu.GetNode<MegaLabel>("%PausedText/Label").SetTextAutoSize(new LocString("gameplay_ui", "PAUSE_MENU.PAUSED").GetFormattedText());
        var container = menu.GetNode<Control>("%ButtonContainer");
        var buttons = NativeButtons.Select(name => container.GetNode<NPauseMenuButton>(name)).ToArray();
        void Close()
        {
            if (GodotObject.IsInstanceValid(root) && !root.IsQueuedForDeletion())
            {
                root.GetParent()?.RemoveChild(root);
                root.QueueFree();
            }
        }
        for (var index = 0; index < buttons.Length; index++)
        {
            var button = buttons[index];
            if (index >= entries.Count)
            {
                button.Visible = false;
                continue;
            }
            var (text, action) = entries[index];
            button.Name = $"Duel{index}";
            button.Visible = true;
            button.GetNode<MegaLabel>("Label").SetTextAutoSize(text);
            button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ =>
            {
                Close();
                action();
            }));
        }
        var shown = buttons.Take(entries.Count).ToArray();
        for (var index = 0; index < shown.Length; index++)
        {
            shown[index].FocusNeighborTop = shown[(index + shown.Length - 1) % shown.Length].GetPath();
            shown[index].FocusNeighborBottom = shown[(index + 1) % shown.Length].GetPath();
        }
        var back = menu.GetNode<NBackButton>("%BackButton");
        back.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ =>
        {
            Close();
            entries[0].Action();
        }));
        back.MoveToHidePosition();
        back.Enable();
        return root;
    }

    internal static Control? Find(Control parent) => parent.GetNodeOrNull<Control>(NodeName);

    /// <summary>Closes the menu as Resume does (sound included). False if none was open.</summary>
    internal static bool Close(Control parent)
    {
        if (Find(parent) is not { } root)
            return false;
        SfxCmd.Play("event:/sfx/ui/map/map_close");
        parent.RemoveChild(root);
        root.QueueFree();
        return true;
    }

    internal static void Resumed() => SfxCmd.Play("event:/sfx/ui/map/map_close");

    internal static IEnumerable<NPauseMenuButton> Buttons(Control root) =>
        root.FindChildren("Duel*", "", true, false).OfType<NPauseMenuButton>().Where(button => button.Visible);
}
