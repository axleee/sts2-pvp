using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// Two-PC online check on one machine (STSPVP_ONLINE=host|client, both launched with -fastmp so
/// the game uses ENet on 127.0.0.1:33771). The host opens Quick PvP > Host, the client joins
/// through Quick PvP > Join and lands in the PvP select; both pick, ready up, and a seeded
/// bot plays each PC's own side for STSPVP_ONLINE_ROUNDS rounds. Every clash's checksum is
/// exchanged; the test passes when all of them agree on both PCs.
/// </summary>
internal sealed partial class ArenaScreen
{
    private static async Task<T> WaitFor<T>(Control parent, Func<T?> probe, int frames, string what) where T : class
    {
        for (var frame = 0; frame < frames; frame++)
        {
            if (probe() is { } value)
                return value;
            await Frames(parent, 1);
        }
        throw new InvalidOperationException($"Timed out waiting for {what}.");
    }

    private static async Task RunOnlineTest(Control parent, CardLibrary library, string role)
    {
        try
        {
            var host = role == "host";
            var rounds = EnvInt("STSPVP_ONLINE_ROUNDS", 4);
            var seed = EnvInt("STSPVP_ONLINE_SEED", 77) + (host ? 0 : 5000);
            var menu = PvpMenu.Menu ?? throw new InvalidOperationException("No main menu.");
            var buttons = menu.GetNode<Control>("MainMenuTextButtons");
            // -fastmp opens the native multiplayer submenu at startup; this test goes through Quick PvP.
            for (var guard = 0; guard < 5 && menu.SubmenuStack.SubmenusOpen; guard++)
            {
                menu.SubmenuStack.Pop();
                await Frames(parent, 2);
            }
            buttons.GetNode<NMainMenuTextButton>("MultiplayerButton").ForceClick();
            await Frames(parent, 3);
            PvpCharacterSelect select;
            buttons.GetNode<NMainMenuTextButton>(PvpMenu.QuickPvpName).ForceClick();
            await Frames(parent, 3);
            if (host)
            {
                buttons.GetNode<NMainMenuTextButton>(PvpMenu.HostName).ForceClick();
                select = await WaitFor(parent, () => PvpCharacterSelect.Current is { Visible: true, IsHosting: true } s ? s : null,
                    600, "the hosted PvP lobby");
                GD.Print("[PvP Test] ONLINE host: lobby open, waiting for the client");
                await WaitFor(parent, () => select.RemoteJoined ? select : null, 7200, "the client to join");
            }
            else
            {
                // Quick PvP's Join: with -fastmp the join screen connects to 127.0.0.1:33771 on its own.
                for (var attempt = 0; attempt < 30 && PvpCharacterSelect.Current is not { Visible: true, IsClient: true }; attempt++)
                {
                    if (!menu.SubmenuStack.SubmenusOpen)
                        buttons.GetNode<NMainMenuTextButton>(PvpMenu.JoinName).ForceClick();
                    for (var frame = 0; frame < 120 && PvpCharacterSelect.Current is not { Visible: true, IsClient: true }; frame++)
                        await Frames(parent, 1);
                    if (PvpCharacterSelect.Current is not { Visible: true, IsClient: true } && menu.SubmenuStack.Peek() == PvpJoin.Current)
                    {
                        NModalContainer.Instance?.Clear();
                        menu.SubmenuStack.Pop();
                        await Frames(parent, 2);
                    }
                }
                select = PvpCharacterSelect.Current is { Visible: true, IsClient: true } joined ? joined
                    : throw new InvalidOperationException("The client did not reach the PvP lobby.");
                GD.Print("[PvP Test] ONLINE client: joined the PvP lobby");
            }

            var mine = host ? "IRONCLAD" : "SILENT";
            select.Choose(select.Buttons.First(button => !button.IsRandom && button.Character.Id.Entry == mine), PlayerSide.One);
            // The friend's default pick shows first; wait for the picks this test makes.
            await WaitFor(parent, () => select.First?.Id.Entry == "IRONCLAD" && select.Second?.Id.Entry == "SILENT" &&
                select.Ready.IsEnabled ? select : null, 3600, "both picks");
            Require(select.First!.Id.Entry == "IRONCLAD" && select.Second!.Id.Entry == "SILENT",
                $"The lobby shows {select.First?.Id.Entry} vs {select.Second?.Id.Entry}.");
            if (System.Environment.GetEnvironmentVariable("STSPVP_ONLINE_SHOTS") is { Length: > 0 } selectShots)
            {
                await Frames(parent, 30);
                await Capture(parent, Path.Combine(selectShots, $"online-{role}-select.png"));
            }
            select.Ready.ForceClick();
            GD.Print($"[PvP Test] ONLINE {role}: ready");
            var draftBot = new Random(seed * 13 + (host ? 1 : 2));
            var drafted = await DuelDraftScreen.DriveForTest(parent, _ => draftBot.Next(4) is var option && option < 3 ? option : null);
            var draftedCount = drafted.Count(pick => pick is not null);
            GD.Print($"[PvP Test] ONLINE {role}: drafted {draftedCount} cards, Begin Fight");
            // The PC that finishes first waits on the native "waiting" overlay.
            await Frames(parent, 20);
            if (System.Environment.GetEnvironmentVariable("STSPVP_ONLINE_SHOTS") is { Length: > 0 } shots &&
                DuelDraftScreen.Current is { Waiting: true })
                await Capture(parent, Path.Combine(shots, $"online-{role}-draft-waiting.png"));
            var arena = await WaitFor(parent, () => active is { duel: not null, online: not null } a ? a : null, 3600, "the online duel");
            var localDraft = arena.LocalSide == PlayerSide.One ? arena.firstDraft : arena.secondDraft;
            Require(localDraft.SequenceEqual(drafted.OfType<string>()), "This PC's draft did not reach its duel deck.");
            GD.Print($"[PvP Test] ONLINE {role}: duel decks with {arena.firstDraft.Count} (P1) and {arena.secondDraft.Count} (P2) drafted cards");
            Require(arena.LocalSide == (host ? PlayerSide.One : PlayerSide.Two), "Wrong local side.");
            Require(arena.screen.FindChild("Perspective1", true, false) is null && arena.screen.FindChild("SpawnCards", true, false) is null,
                "The practice buttons are shown online.");
            GD.Print($"[PvP Test] ONLINE {role}: duel started as P{(int)arena.LocalSide!.Value + 1}");
            // The lobby's co-op cursor sharing must not show the opponent's mouse over the duel.
            var cursors = MegaCrit.Sts2.Core.Nodes.NGame.Instance!.RemoteCursorContainer;
            GD.Print($"[PvP Test] ONLINE {role}: remote cursors during the duel: " +
                $"{cursors.GetChildren().OfType<Control>().Count(cursor => cursor.Visible)} of {cursors.GetChildCount()} set visible, " +
                $"container {(cursors.IsVisibleInTree() ? "shown" : "hidden")}");
            Require(!cursors.IsVisibleInTree(), "The opponent's mouse cursor layer is shown during the duel.");

            var spawnable = library.Entries.Where(entry => entry.Card.IsSupported && !entry.Card.Unplayable &&
                DuelCardExclusions.Reason(entry.Card.Id) is null).Select(entry => entry.Card.Id).ToArray();
            DuelInputs.UseBot(seed * 7919, arena.LocalSide!.Value);
            undoDrill = true;
            UndosAccepted = 0;
            OpponentIconsSeen = 0;
            LiveBoardChecks = 0;
            var bot = new Random(seed * 31);
            await arena.DriveLocal(rounds, () => arena.PlayBotTurn(bot, spawnable), replaying: false);
            var link = arena.online ?? throw new InvalidOperationException("The online duel closed.");
            for (var frame = 0; frame < 1800 && link.Peer.AgreedRounds < DuelInputs.Checkpoints.Count && link.Peer.Failure is null; frame++)
                await Frames(parent, 1);
            Require(link.Peer.Failure is null, link.Peer.Failure ?? "");
            Require(DuelInputs.Checkpoints.Count >= Math.Min(rounds, arena.duel?.Round - 1 ?? rounds) && link.Peer.AgreedRounds == DuelInputs.Checkpoints.Count,
                $"{link.Peer.AgreedRounds} of {DuelInputs.Checkpoints.Count} clashes agreed.");
            Require(UndosAccepted + OpponentIconsSeen > 0, "Neither an undo nor the opponent's ready icon was seen.");
            Require(LiveBoardChecks > 0, "The live board was never checked during the opponent's turn.");
            // Every hand-off after the start resumes a room (no rebuild: no jump into the clash).
            Require(arena.RoomsBuilt == 2, $"{arena.RoomsBuilt} native rooms were built; expected the 2 at the start.");
            GD.Print($"[PvP Test] ONLINE {role}: {arena.RoomsBuilt} rooms built, worst frame while resolving " +
                $"{SlowestResolvingFrameMs:0} ms");
            GD.Print($"[PvP Test] ONLINE {role}: {UndosAccepted} undos accepted, opponent's ready icon seen {OpponentIconsSeen} times");
            GD.Print($"[PvP Test] SMOKE PASS: online {role}, {link.Peer.AgreedRounds} clashes agree, " +
                $"{DuelInputs.Log.Count(input => input.Side == arena.LocalSide)} local and " +
                $"{DuelInputs.Log.Count(input => input.Side != arena.LocalSide)} remote inputs");
            // Give the other PC time to receive the last checksum before this one disconnects.
            await Frames(parent, 240);
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] SMOKE FAIL: {error}");
        }
        finally
        {
            if (System.Environment.GetEnvironmentVariable("STSPVP_SMOKE_EXIT") == "1")
            {
                active?.Close();
                await Frames(parent, 3);
                parent.GetTree().Quit();
            }
        }
    }
}
