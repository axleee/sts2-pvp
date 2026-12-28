using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using StsPvp.Combat;

namespace StsPvp;

// Smoke coverage for the entry flow: Multiplayer -> mode list -> Quick PvP
// -> native character select with left/right picks -> Ready -> duel.
internal sealed partial class ArenaScreen
{
    // The option the menu smoke takes for (side, reward) in the practice draft; null skips it.
    private static Func<PlayerSide, int, int?> testDraft = (_, _) => null;

    private static async Task DraftBothForTest(Control parent)
    {
        await DuelDraftScreen.DriveForTest(parent, slot => testDraft(PlayerSide.One, slot));
        await DuelDraftScreen.DriveForTest(parent, slot => testDraft(PlayerSide.Two, slot));
    }

    private static async Task<ArenaScreen> OpenThroughMenu(Control parent, CharacterModel one, CharacterModel two)
    {
        var menu = PvpMenu.Menu ?? throw new InvalidOperationException("No main menu.");
        var buttons = menu.GetNode<Control>("MainMenuTextButtons");
        Require(parent.GetParent().FindChildren("*", nameof(Button), true, false).Count == 0,
            "The old PvP Test button is still on the main menu.");
        var multiplayer = buttons.GetNode<NMainMenuTextButton>("MultiplayerButton");
        Require(multiplayer.IsEnabled, "Multiplayer is disabled in the test profile.");

        multiplayer.ForceClick();
        await Frames(parent, 2);
        var modes = new[] { PvpMenu.NormalName, PvpMenu.QuickPvpName, PvpMenu.BackName }
            .Select(name => buttons.GetNode<NMainMenuTextButton>(name)).ToArray();
        Require(PvpMenu.ModeListOpen && modes.All(button => button.Visible) && !multiplayer.Visible &&
            !menu.SubmenuStack.SubmenusOpen, "Multiplayer did not show the mode list.");
        Require(modes[0].label?.Text == "Normal" && modes[1].label?.Text == "PvP",
            "Mode list labels are wrong.");
        var viewport = parent.GetViewport();
        viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }, true);
        viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = false }, true);
        await Frames(parent, 2);
        Require(!PvpMenu.ModeListOpen && multiplayer.Visible && modes.All(button => !button.Visible),
            "Escape did not return from the mode list.");

        multiplayer.ForceClick();
        await Frames(parent, 2);
        modes[0].ForceClick();
        await Frames(parent, 3);
        Require(menu.SubmenuStack.Peek() is NMultiplayerSubmenu, "Normal did not open the native multiplayer submenu.");
        NModalContainer.Instance?.Clear();
        menu.SubmenuStack.Pop();
        await Frames(parent, 2);
        Require(PvpMenu.ModeListOpen && modes[1].Visible, "Leaving Normal did not return to the mode list.");

        modes[1].ForceClick();
        await Frames(parent, 2);
        var quick = new[] { PvpMenu.HostName, PvpMenu.HostBlitzName, PvpMenu.JoinName, PvpMenu.QuickBackName }
            .Select(name => buttons.GetNode<NMainMenuTextButton>(name)).ToArray();
        Require(PvpMenu.QuickListOpen && quick.All(button => button.Visible) && modes.All(button => !button.Visible),
            "Quick PvP did not show Host Duel / Host Blitz / Join / Back.");
        Require(quick[0].label?.Text == "Host Duel" && quick[1].label?.Text == "Host Blitz" && quick[2].label?.Text == "Join" &&
            quick[3].label?.Text == "Back", "Quick PvP labels are wrong.");
        viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }, true);
        viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = false }, true);
        await Frames(parent, 2);
        Require(PvpMenu.ModeListOpen && modes[1].Visible && quick.All(button => !button.Visible),
            "Escape did not return from Quick PvP to the mode list.");
        modes[1].ForceClick();
        await Frames(parent, 2);
        quick[0].ForceClick();
        await Frames(parent, 4);
        var select = PvpCharacterSelect.Current ?? throw new InvalidOperationException("Quick PvP did not open the character select.");
        Require(menu.SubmenuStack.Peek() == select.Screen && select.Visible, "The PvP character select is not shown.");
        var choices = select.Buttons.ToArray();
        Require(choices.Length == ModelDb.AllCharacters.Count() + 1 && choices.All(button => button.Visible && !button.IsLocked),
            $"Expected every character and Random unlocked ({choices.Length} buttons, locked: " +
            string.Join(",", choices.Where(button => button.IsLocked).Select(button => button.Character.Id.Entry)) + ").");
        Require(choices.Any(button => button.IsRandom), "Random is missing.");
        Require(select.Second is null && !select.Ready.IsEnabled, "Ready is enabled before Player 2 picked.");

        await Click(parent, Button(select, one), MouseButton.Left);
        await Click(parent, Button(select, two), MouseButton.Right);
        Require(select.First?.Id == one.Id && select.Second?.Id == two.Id,
            $"Left/right clicks picked {select.First?.Id.Entry} / {select.Second?.Id.Entry}.");
        Require(select.Versus.ArtId(PlayerSide.One) == one.Id.Entry && select.Versus.ArtId(PlayerSide.Two) == two.Id.Entry,
            "The versus background does not show both picks.");
        Require(Button(select, two).RemoteSelectedPlayers.Count == 1, "Player 2's pick has no remote outline.");
        Require(select.Ready.IsEnabled, "Ready is disabled with both picks.");
        Require(select.Versus.PlateRect is { } plate && choices.Where(button => button.Visible)
            .All(button => plate.Encloses(button.GetGlobalRect())), "The button plate does not cover the character buttons.");
        // Player 1 switches on a button Player 2 used: a left click on the focused button.
        await Click(parent, Button(select, two), MouseButton.Left);
        Require(select.First?.Id == two.Id && select.Second?.Id == two.Id, "Player 1 could not pick Player 2's character.");
        await Click(parent, Button(select, one), MouseButton.Left);
        Require(select.First?.Id == one.Id, "Player 1 could not switch back.");
        await VersusTour(parent, select);
        await Screenshot(parent, "STSPVP_SMOKE_VERSUS_SCREENSHOT");

        select.Ready.ForceClick();
        await DraftBothForTest(parent);
        for (var frame = 0; frame < 300 && active?.duel is null; frame++)
            await Frames(parent, 1);
        var session = active ?? throw new InvalidOperationException("Ready did not open the duel.");
        Require(session.firstCharacter?.Id == one.Id && session.secondCharacter?.Id == two.Id, "Ready started the wrong matchup.");
        for (var frame = 0; frame < 120 && NGame.Instance?.Transition.InTransition == true; frame++)
            await Frames(parent, 1);
        return session;
    }

    // Leaving a duel returns to the PvP select; "Main menu" also closes it.
    private static async Task VerifyLeaveDuel(Control parent, ArenaScreen session)
    {
        var select = PvpCharacterSelect.Current ?? throw new InvalidOperationException("The PvP select is gone.");
        session.Close();
        for (var frame = 0; frame < 60 && active is not null; frame++)
            await Frames(parent, 1);
        await Frames(parent, 2);
        Require(NRun.Instance is null, "The duel did not release the run.");
        Require(select.Visible && select.Ready.IsEnabled, "Leaving the duel did not return to the PvP select.");
        select.Ready.ForceClick();
        await DraftBothForTest(parent);
        for (var frame = 0; frame < 300 && active?.duel is null; frame++)
            await Frames(parent, 1);
        var again = active ?? throw new InvalidOperationException("Ready did not reopen the duel.");
        for (var frame = 0; frame < 120 && NGame.Instance?.Transition.InTransition == true; frame++)
            await Frames(parent, 1);
        await WaitForPresentation(parent);
        again.Close(toMainMenu: true);
        for (var frame = 0; frame < 60 && active is not null; frame++)
            await Frames(parent, 1);
        await Frames(parent, 2);
        var menu = PvpMenu.Menu!;
        Require(NRun.Instance is null && !menu.SubmenuStack.SubmenusOpen && !PvpMenu.ModeListOpen &&
            menu.GetNode<Control>("MainMenuTextButtons/MultiplayerButton").Visible,
            "The duel menu's Main menu did not return to the main menu.");
    }

    private static NCharacterSelectButton Button(PvpCharacterSelect select, CharacterModel character) =>
        select.Buttons.First(button => !button.IsRandom && button.Character.Id == character.Id);

    private static async Task Click(Control parent, Control target, MouseButton button)
    {
        var viewport = parent.GetViewport();
        var center = target.GetGlobalRect().GetCenter();
        var mask = button == MouseButton.Right ? MouseButtonMask.Right : MouseButtonMask.Left;
        viewport.PushInput(new InputEventMouseMotion { Position = center, GlobalPosition = center }, true);
        await Frames(parent, 2);
        foreach (var pressed in new[] { true, false })
        {
            viewport.PushInput(new InputEventMouseButton
            {
                ButtonIndex = button, Pressed = pressed, Position = center, GlobalPosition = center,
                ButtonMask = pressed ? mask : 0
            }, true);
            await Frames(parent, 1);
        }
        await Frames(parent, 2);
    }

    // STSPVP_VERSUS_TOUR=<folder>: screenshots every character on both sides,
    // plus each art unclipped and unshifted (to measure where it draws).
    private static async Task VersusTour(Control parent, PvpCharacterSelect select)
    {
        var folder = System.Environment.GetEnvironmentVariable("STSPVP_VERSUS_TOUR");
        if (string.IsNullOrWhiteSpace(folder))
            return;
        Directory.CreateDirectory(folder);
        var first = select.First!;
        var second = select.Second!;
        var characters = ModelDb.AllCharacters.ToArray();
        VersusBackground.Measure = true;
        foreach (var character in characters)
        {
            select.Versus.Clear();
            select.Versus.Show(PlayerSide.One, character);
            await Capture(parent, Path.Combine(folder, $"native-{character.Id.Entry.ToLowerInvariant()}.png"));
        }
        VersusBackground.Measure = false;
        select.Versus.Clear();
        // Clicking the current picks again is a no-op; restore their art.
        select.Versus.Show(PlayerSide.One, first);
        select.Versus.Show(PlayerSide.Two, second);
        for (var index = 0; index < characters.Length; index++)
        {
            var one = characters[index];
            var two = characters[(index + 1) % characters.Length];
            await Click(parent, Button(select, one), MouseButton.Left);
            await Click(parent, Button(select, two), MouseButton.Right);
            await Capture(parent, Path.Combine(folder, $"versus-{one.Id.Entry.ToLowerInvariant()}-{two.Id.Entry.ToLowerInvariant()}.png"));
        }
        await Click(parent, select.Buttons.First(button => button.IsRandom), MouseButton.Right);
        await Capture(parent, Path.Combine(folder, "versus-random.png"));
        await Click(parent, Button(select, first), MouseButton.Left);
        await Click(parent, Button(select, second), MouseButton.Right);
    }

    private static async Task Capture(Node node, string path)
    {
        await node.ToSignal(node.GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
        using var image = node.GetViewport().GetTexture().GetImage();
        if (image.GetWidth() > 960)
            image.Resize(960, image.GetHeight() * 960 / image.GetWidth(), Image.Interpolation.Lanczos);
        Require(image.SavePng(path) == Error.Ok, "Could not write " + path);
    }
}
