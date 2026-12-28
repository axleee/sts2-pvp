using Godot;

namespace StsPvp;

/// <summary>
/// Development aids for the menus around the duel. STSPVP_SCENE_PROBE=1 prints the node tree
/// (type, rect, anchors) of the native scenes the PvP menus reuse. STSPVP_UI_TOUR=&lt;dir&gt; opens
/// the Quick PvP list, the invite popup (sample friends) and the duel pause menu, checks each
/// fits the screen and saves a capture of each.
/// </summary>
internal sealed partial class ArenaScreen
{
    private static readonly string[] ProbedScenes =
    [
        "res://scenes/ui/generic_popup.tscn",
        "res://scenes/ui/multiplayer/join_friend_button.tscn",
        "res://scenes/screens/join_friend_submenu.tscn",
        "res://scenes/screens/pause_menu/pause_menu.tscn",
    ];

    private static async Task ProbeScenes(Control parent)
    {
        foreach (var path in ProbedScenes)
        {
            var scene = GD.Load<PackedScene>(path);
            var node = scene.Instantiate(PackedScene.GenEditState.Disabled);
            // Not added to the tree: scripts' _Ready would run against a missing run.
            GD.Print($"[PvP Test] PROBE {path}");
            Dump(node, 0);
            node.Free();
        }
        await Frames(parent, 1);
    }

    private static void Dump(Node node, int depth)
    {
        var text = node switch
        {
            Control control => $"{node.Name} <{node.GetType().Name}/{node.GetClass()}> pos {control.Position} size {control.Size} " +
                $"min {control.CustomMinimumSize} anchors {control.AnchorLeft},{control.AnchorTop},{control.AnchorRight},{control.AnchorBottom} " +
                $"offsets {control.OffsetLeft},{control.OffsetTop},{control.OffsetRight},{control.OffsetBottom} vis {control.Visible}" +
                (control is Label label ? $" text '{label.Text}'" : ""),
            _ => $"{node.Name} <{node.GetType().Name}/{node.GetClass()}>"
        };
        GD.Print($"[PvP Test] PROBE {new string(' ', depth * 2)}{text}");
        foreach (var child in node.GetChildren())
            Dump(child, depth + 1);
    }

    private static async Task RunUiTour(Control parent, CardLibrary library, string folder)
    {
        Directory.CreateDirectory(folder);
        var menu = PvpMenu.Menu ?? throw new InvalidOperationException("No main menu.");
        var buttons = menu.GetNode<Control>("MainMenuTextButtons");
        buttons.GetNode<MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenuTextButton>("MultiplayerButton").ForceClick();
        await Frames(parent, 3);
        buttons.GetNode<MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenuTextButton>(PvpMenu.QuickPvpName).ForceClick();
        await Frames(parent, 30);
        await Capture(parent, Path.Combine(folder, "quick-list.png"));
        buttons.GetNode<MegaCrit.Sts2.Core.Nodes.Screens.MainMenu.NMainMenuTextButton>(PvpMenu.HostName).ForceClick();
        var select = await WaitFor(parent, () => PvpCharacterSelect.Current is { Visible: true } s ? s : null, 600, "the PvP select");
        await Frames(parent, 30);

        (ulong, string, bool)[] friends =
        [
            (11, "Ironclad Fan", true), (12, "Necrobinder Main", true), (13, "Silent Partner", false),
            (14, "Defect Detective", false), (15, "Regent Royal", false), (16, "Fool On The Hill", false),
        ];
        var invited = new List<ulong>();
        var popup = PvpInvite.Show(friends, id => { invited.Add(id); return true; })
            ?? throw new InvalidOperationException("The invite popup did not open.");
        await Frames(parent, 40);
        var screenRect = parent.GetViewport().GetVisibleRect();
        var frame = popup.GetNode<Control>("VerticalPopup");
        Require(screenRect.Encloses(frame.GetGlobalRect()), $"The invite popup {frame.GetGlobalRect()} leaves the screen {screenRect}.");
        var first = (MegaCrit.Sts2.Core.Nodes.GodotExtensions.NButton)popup.FindChild("Friend0", true, false)!;
        first.ForceClick();
        await Frames(parent, 10);
        Require(invited.SequenceEqual([11UL]), "The first friend button did not invite.");
        await Capture(parent, Path.Combine(folder, "invite.png"));
        Require(PvpInvite.Close() && PvpInvite.Open is null, "The invite popup did not close.");
        await Frames(parent, 20);

        select.Choose(select.Buttons.First(button => !button.IsRandom), StsPvp.Combat.PlayerSide.One);
        select.Choose(select.Buttons.Last(button => !button.IsRandom), StsPvp.Combat.PlayerSide.Two);
        await Frames(parent, 3);
        select.Ready.ForceClick();
        await DuelDraftScreen.DriveForTest(parent, _ => 0, name => Capture(parent, Path.Combine(folder, $"{name}.png")));
        await DuelDraftScreen.DriveForTest(parent, _ => null);
        var arena = await WaitFor(parent, () => active is { duel: not null } a ? a : null, 600, "the duel");
        Require(arena.firstDraft.Count == StsPvp.Combat.DuelDraft.Rewards.Count && arena.secondDraft.Count == 0, "The tour's draft did not reach the duel.");
        await WaitForPresentation(parent);
        arena.ShowDuelMenu();
        await Frames(parent, 40);
        var pause = DuelPauseMenu.Find(arena.screen) ?? throw new InvalidOperationException("No pause menu.");
        foreach (var button in DuelPauseMenu.Buttons(pause))
            Require(screenRect.Encloses(button.GetGlobalRect()), $"Pause button {button.Name} leaves the screen.");
        await Capture(parent, Path.Combine(folder, "pause.png"));
        DuelPauseMenu.Close(arena.screen);
        GD.Print("[PvP Test] SMOKE PASS: UI tour");
    }

    private static async Task Capture(Control parent, string path, Rect2? area = null, string? areaPath = null)
    {
        await Frames(parent, 2);
        using var image = parent.GetViewport().GetTexture().GetImage();
        if (area is { } region && areaPath is not null)
        {
            // UI coordinates (the visible rect) to the captured frame's pixels.
            var visible = parent.GetViewport().GetVisibleRect();
            var scale = new Vector2(image.GetWidth() / visible.Size.X, image.GetHeight() / visible.Size.Y);
            var pixels = new Rect2((region.Position - visible.Position) * scale, region.Size * scale);
            var clip = new Rect2I((Vector2I)pixels.Position, (Vector2I)pixels.Size).Intersection(new Rect2I(0, 0, image.GetWidth(), image.GetHeight()));
            if (clip.Size.X > 0 && clip.Size.Y > 0)
            {
                using var crop = image.GetRegion(clip);
                crop.Resize(clip.Size.X * 2, clip.Size.Y * 2, Image.Interpolation.Lanczos);
                crop.SavePng(areaPath);
            }
        }
        if (image.GetWidth() > 960)
            image.Resize(960, image.GetHeight() * 960 / image.GetWidth(), Image.Interpolation.Lanczos);
        Require(image.SavePng(path) == Error.Ok, "Could not write " + path);
    }
}
