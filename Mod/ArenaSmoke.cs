using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Nodes.Orbs;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using StsPvp.Combat;

namespace StsPvp;

internal sealed partial class ArenaScreen
{
    internal static void RunSmoke(Control parent) => Callable.From((Action)(async () =>
    {
        try
        {
            var library = new CardLibrary();
            if (System.Environment.GetEnvironmentVariable("STSPVP_ONLINE") is { Length: > 0 } blitzRole &&
                System.Environment.GetEnvironmentVariable("STSPVP_ONLINE_MODE") == "blitz")
            {
                await RunBlitzTest(parent, blitzRole);
                return;
            }
            if (System.Environment.GetEnvironmentVariable("STSPVP_ONLINE") is { Length: > 0 } role)
            {
                await RunOnlineTest(parent, library, role);
                return;
            }
            if (System.Environment.GetEnvironmentVariable("STSPVP_LOCKSTEP") == "1")
            {
                await RunLockstep(parent, library);
                return;
            }
            if (System.Environment.GetEnvironmentVariable("STSPVP_UI_TOUR") is { Length: > 0 } tour)
            {
                await RunUiTour(parent, library, tour);
                return;
            }
            if (System.Environment.GetEnvironmentVariable("STSPVP_SCENE_PROBE") == "1")
            {
                await ProbeScenes(parent);
                GD.Print("[PvP Test] SMOKE PASS: scene probe");
                return;
            }
            if (System.Environment.GetEnvironmentVariable("STSPVP_HOOK_DISCARD_PROBE") == "1")
            {
                await ProbeHookedDiscard(parent, library);
                GD.Print("[PvP Test] SMOKE PASS: hooked discard probe");
                return;
            }
            if (System.Environment.GetEnvironmentVariable("STSPVP_ARROW_PROBE") == "1")
            {
                await ProbeFoolArrows(parent, library);
                GD.Print("[PvP Test] SMOKE PASS: arrow probe");
                return;
            }
            Require(library.Characters.Count == 6, $"Expected six beta characters, got {library.Characters.Count}.");
            Require(library.Entries.Count > 700, $"The native card list is incomplete ({library.Entries.Count}).");
            foreach (var character in library.Characters)
                Require(library.Setup(character).Deck.All(card => card.IsSupported), $"Starter deck incomplete for {character.Id}.");
            var one = library.Setup(library.Characters[0]);
            var two = library.Setup(library.Characters[1]);
            var strike = one.Deck.First(card => card.Id.StartsWith("STRIKE", StringComparison.Ordinal));
            var defend = two.Deck.First(card => card.Id.StartsWith("DEFEND", StringComparison.Ordinal));
            var match = new Duel(one, two, 101);
            Require(match.AddToHand(PlayerSide.One, strike), "Could not inject Strike.");
            Require(match.Play(PlayerSide.One, match.View(PlayerSide.One).Hand.Count - 1).Success, "Could not queue Strike.");
            Require(!match.EndTurn(PlayerSide.One).Progressed, "One side advanced the round.");
            Require(match.EndTurn(PlayerSide.Two).Progressed && match.Round == 2, "Opening did not advance.");
            Require(match.View(PlayerSide.Two).Health == two.MaxHealth, "Opening incorrectly dealt damage.");
            Require(match.View(PlayerSide.Two).IncomingDamage == 6, "Round two has incorrect intent.");
            Require(match.AddToHand(PlayerSide.Two, defend), "Could not inject Defend.");
            Require(match.Play(PlayerSide.Two, match.View(PlayerSide.Two).Hand.Count - 1).Success, "Could not defend.");
            Require(!match.EndTurn(PlayerSide.Two).Progressed && match.EndTurn(PlayerSide.One).Progressed, "Second clash failed.");
            Require(match.View(PlayerSide.Two).Health == two.MaxHealth - 1, "Block did not reduce announced damage.");
            foreach (var id in new[] { "FISTICUFFS", "COLOSSUS", "OUTBREAK", "FLAME_BARRIER", "DARK_SHACKLES", "REFLECT" })
                Require(library.Get(id)?.Card.IsSupported == true, $"{id} did not compile from native data. Preview: {library.Get(id)?.Card.Description}");
            NativeCardSmoke.Verify(library);
            Require(library.Get("BACKFLIP")?.NativeCommandsCaptured == true &&
                library.Get("BASH")?.NativeCommandsCaptured == true, "Shared command capture missed Backflip or Bash.");
            Require(library.Get("EXPOSE")?.Card.IsSupported == false, "Expose is enabled.");
            testDraft = (side, slot) => side == PlayerSide.One ? slot switch { 0 => 0, 6 => 1, _ => null } : null;
            ArenaScreen session;
            try
            {
                session = await OpenThroughMenu(parent, library.Characters[0], library.Characters[1]);
            }
            finally
            {
                testDraft = (_, _) => null;
            }
            var arena = session.screen;
            var room = session.combatRoom ?? throw new InvalidOperationException("No native combat room.");
            VerifyDraftedDecks(session, library);
            var backdrop = session.backdrop;
            Require(backdrop is not null && backdrop.Id != "fallback", "Missing act backdrop.");
            await Frames(parent, 3);
            Require(room.Host.GlobalUi.RelicInventory.RelicNodes.Count == room.LocalPlayer.Character.StartingRelics.Count
                && room.Host.GlobalUi.RelicInventory.RelicNodes.Count > 0, "Starter relic tray is empty.");
            Require(room.LocalActor.GlobalPosition.X < room.RivalActor.GlobalPosition.X, "The rival is not facing the local player across the room.");
            Require(room.LocalPlayer.PlayerCombatState!.Hand.Cards.Count == session.duel!.View(PlayerSide.One).Hand.Count,
                "Wrong opening hand size.");
            parent.GetViewport().PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }, true);
            await Frames(parent, 1);
            var pause = DuelPauseMenu.Find(arena);
            Require(pause?.IsVisibleInTree() == true, "Escape did not open the duel menu.");
            var entries = DuelPauseMenu.Buttons(pause!).Select(button => button.GetNode<Label>("Label").Text).ToArray();
            Require(entries.Length == 3 && entries[1] == "New Duel" && entries[2] == "Main Menu",
                $"Wrong duel menu entries: {string.Join(", ", entries)}.");
            await Screenshot(parent, "STSPVP_SMOKE_PAUSE_SCREENSHOT");
            parent.GetViewport().PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }, true);
            await Frames(parent, 2);
            Require(DuelPauseMenu.Find(arena) is null, "Escape did not close the duel menu.");
            await VerifySpawnPicker(parent, arena, library);
            await NativeCardSmoke.VerifyForecast(room, session.feedback!);
            session.Render("");
            await InjectAndPlay(arena, "STRIKE_IRONCLAD");
            Require(session.duel.View(PlayerSide.One).ProjectedOpponentHealth == two.MaxHealth - 6
                && room.RivalPlayer.Creature.CurrentHp == two.MaxHealth, "Planning mutated the rival's HP.");
            await Screenshot(parent, "STSPVP_SMOKE_PREVIEW_SCREENSHOT");
            var preview = room.RivalActor.FindChild("PlanningForecast", true, false) as Label;
            Require(preview is not null && preview.Text.Contains($"{two.MaxHealth - 6} HP") &&
                preview.IsVisibleInTree() && IsOpaqueOnScreen(preview), "Native HP forecast is hidden or offscreen.");
            await EndNativeTurn(session);
            Require(session.side == PlayerSide.Two && session.duel.View(PlayerSide.One).Locked, "First handoff did not lock.");
            await InjectAndPlay(arena, "STRIKE_SILENT");
            await EndNativeTurn(session);
            Require(session.duel.Round == 2 && session.duel.View(PlayerSide.Two).Health == two.MaxHealth,
                "Damage landed during the opening.");
            Press(arena, "Perspective2");
            await WaitForPresentation(parent);
            Require(session.side == PlayerSide.Two && session.combatRoom!.LocalPlayer.Character.Id.Entry == "SILENT"
                && session.duel.View(session.side).IncomingDamage == 6, "Wrong perspective or announced damage.");
            Require(session.combatRoom.RivalActor.IntentContainer.GetChildCount() > 0, "The rival has no native attack intent.");
            Require(ReferenceEquals(backdrop, session.backdrop), "Backdrop was reselected during handoff.");
            await Screenshot(parent, "STSPVP_SMOKE_SCREENSHOT");
            await InjectAndPlay(arena, "DEFEND_SILENT");
            Require(session.combatRoom.LocalActor.Entity.Block == 5, "Native Block display was not updated.");
            await EndNativeTurn(session);
            await EndNativeTurn(session);
            Require(session.duel.Round == 3 && session.duel.View(PlayerSide.One).Health == one.MaxHealth - 6
                && session.duel.View(PlayerSide.Two).Health == two.MaxHealth - 1, "Clash disagreed with announced hits and Block.");
            await session.Restart(Character(library, "REGENT"), Character(library, "DEFECT"));
            Require(session.combatRoom?.RivalActor.OrbManager is not null, "Defect has no native orb manager.");
            await InjectAndPlay(arena, "CHARGE");
            var charge = arena.FindChild("NativeDrawPileChoice", true, false) as NSimpleCardSelectScreen
                ?? throw new InvalidOperationException("Charge did not open the native card grid.");
            Require(!session.combatRoom!.Room.Ui.EndTurnButton.IsEnabled, "End Turn was enabled during a draw-pile choice.");
            Require(session.pileSelection!.Cancel(), "The draw pile chooser did not close.");
            await Frames(parent, 3);
            Require(!session.choosingCards && session.duel.PendingTransformCount(session.side) == 2,
                "Canceling Charge's chooser lost or stranded the pending choice.");
            Press(arena, "ResolveDrawChoice");
            charge = arena.FindChild("NativeDrawPileChoice", true, false) as NSimpleCardSelectScreen
                ?? throw new InvalidOperationException("Charge did not reopen the native card grid.");
            var models = (IReadOnlyList<CardModel>)AccessTools.Field(typeof(NCardGridSelectionScreen), "_cards").GetValue(charge)!;
            var click = AccessTools.DeclaredMethod(typeof(NSimpleCardSelectScreen), "OnCardClicked");
            click.Invoke(charge, [models[0]]);
            click.Invoke(charge, [models[1]]);
            AccessTools.DeclaredMethod(typeof(NSimpleCardSelectScreen), "CompleteSelection").Invoke(charge, null);
            for (var frame = 0; frame < 8 && session.choosingCards; frame++)
                await parent.ToSignal(parent.GetTree(), SceneTree.SignalName.ProcessFrame);
            Require(session.duel!.PendingTransformCount(PlayerSide.One) == 0, "Charge did not accept the two selected native cards.");
            await InjectAndPlay(arena, "BULWARK");
            var forged = session.duel.View(PlayerSide.One);
            Require(forged.Forge == 10 && forged.Block == 12 && forged.Hand.Count(card => card.Id == "SOVEREIGN_BLADE") == 1,
                "Native Bulwark did not grant immediate Block and Forge exactly once.");
            await Frames(parent, 10);
            var bladeVisuals = session.combatRoom!.LocalActor.GetChildren().OfType<NSovereignBladeVfx>().Count();
            Require(bladeVisuals == 1, $"A native Forge left {bladeVisuals} Sovereign Blade visuals on the Regent (expected 1).");
            await Screenshot(parent, "STSPVP_SMOKE_RESOURCE_SCREENSHOT");
            await VerifyOrbDisplays(session, library);
            await session.Restart(Character(library, "NECROBINDER"), Character(library, "FOOL"));
            Require(session.combatRoom!.OstyActor(true) is not null, "Necrobinder's Osty is absent.");
            await CheckDiscardAndPiles(session);
            await EndNativeTurn(session);
            Require(session.combatRoom!.OstyActor(false) is not null, "Mirrored Osty is absent.");
            await InjectAndPlay(arena, "FOOLISH_SHOT");
            var shot = session.duel.View(PlayerSide.Two);
            Require(shot.Arrows == 0 && shot.Aim == 0 && shot.PlannedDamage == 21 &&
                session.duel.View(PlayerSide.One).Health == session.duel.View(PlayerSide.One).MaxHealth,
                "Foolish Shot did not commit the aimed arrow for the following round.");
            await session.Restart(Character(library, "FOOL"), Character(library, "IRONCLAD"));
            await VerifyFoolArrows(parent, session);
            await VerifyLeaveDuel(parent, session);
            GD.Print($"[PvP Test] SMOKE PASS: {library.Characters.Count} characters, {library.Entries.Count} native cards, "
                + $"{library.Entries.Count(entry => entry.Card.IsSupported && !entry.Card.Unplayable)} playable, "
                + $"{library.Entries.Count(entry => entry.NativeCommandsCaptured)} captured from native scripts, "
                + "PvP menu and versus select, native HUD, aiming, mirrored clash, card grid, Forge and orbs");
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
                // A Blitz test leaves for a run and back: the menu it started from is gone.
                Node root = GodotObject.IsInstanceValid(parent) ? parent : MegaCrit.Sts2.Core.Nodes.NGame.Instance!;
                await Frames(root, 3);
                root.GetTree().Quit();
            }
        }
    })).CallDeferred();

    // Orb regression (decided 2026-11-27): orbs vanished between rounds, and a
    // non-Defect channeler got 3 slots instead of 1.
    private static async Task VerifyOrbDisplays(ArenaScreen session, CardLibrary library)
    {
        var arena = session.screen;
        await session.Restart(Character(library, "DEFECT"), Character(library, "IRONCLAD"));
        await Frames(arena, 3);
        await WaitForPresentation(arena);

        void Check(string step)
        {
            var room = session.combatRoom!;
            foreach (var (actor, player) in new[] { (room.LocalActor, session.side), (room.RivalActor, Other(session.side)) })
            {
                var view = session.duel!.View(player);
                var nodes = actor.OrbManager!.GetNode<Control>("%Orbs").GetChildren().OfType<NOrb>()
                    .Where(node => !node.IsQueuedForDeletion()).ToArray();
                var queue = actor.Entity.Player!.PlayerCombatState!.OrbQueue;
                var shown = nodes.Count(node => node.Model is not null);
                Require(nodes.Length == view.OrbSlots && shown == view.Orbs.Count && queue.Orbs.Count == view.Orbs.Count,
                    $"Orb display mismatch {step} for P{(int)player + 1} ({(actor == room.LocalActor ? "local" : "rival")}): " +
                    $"duel {view.Orbs.Count} orbs/{view.OrbSlots} slots, queue {queue.Orbs.Count}/{queue.Capacity}, " +
                    $"display {shown} orbs/{nodes.Length} slots.");
            }
        }

        Check("at the opening");
        await Screenshot(arena, "STSPVP_SMOKE_ORB_LOCAL_SCREENSHOT");
        Require(session.duel!.View(PlayerSide.One) is { OrbSlots: 3, Orbs.Count: 1 }, "Defect did not start with one Lightning in three slots.");
        await EndNativeTurn(session);
        Check("after the first handoff");
        await InjectAndPlay(arena, "ZAP");
        Require(session.duel.View(PlayerSide.Two) is { OrbSlots: 1, Orbs.Count: 1 },
            $"A non-Defect channeler should get one slot, got {session.duel.View(PlayerSide.Two).OrbSlots}.");
        Check("after Ironclad channels");
        await Screenshot(arena, "STSPVP_SMOKE_ORB_SCREENSHOT");
        await EndNativeTurn(session);
        Check("in round two");
        Press(arena, "Perspective2");
        await WaitForPresentation(arena);
        Check("after switching perspective in round two");
        await EndNativeTurn(session);
        await EndNativeTurn(session);
        Check("in round three");
    }

    private static void Require(bool value, string message)
    {
        if (!value)
            throw new InvalidOperationException(message);
    }

    private static bool IsOpaqueOnScreen(Control control)
    {
        var opacity = control.SelfModulate.A;
        for (Node? node = control; node is not null; node = node.GetParent())
        {
            if (node is CanvasItem item)
                opacity *= item.Modulate.A;
            if (node is CanvasLayer)
                break;
        }
        return opacity > 0.5f && control.GetViewportRect().Intersects(control.GetGlobalRect());
    }

    private static Button FindButton(Node root, string name) =>
        root.FindChild(name, recursive: true, owned: false) as Button
        ?? throw new InvalidOperationException($"Button {name} not found.");

    private static void Press(Node root, string name) => FindButton(root, name).EmitSignal(BaseButton.SignalName.Pressed);

    private static CharacterModel Character(CardLibrary library, string id) =>
        library.Characters.FirstOrDefault(model => model.Id.Entry == id) ?? throw new InvalidOperationException($"No native character {id}.");

    private static async Task WaitForPresentation(Node node)
    {
        for (var frame = 0; frame < 360 && active?.transitioning == true; frame++)
            await node.ToSignal(node.GetTree(), SceneTree.SignalName.ProcessFrame);
        Require(active?.transitioning == false, "Arena presentation did not finish.");
    }

    private static async Task EndNativeTurn(ArenaScreen session)
    {
        var button = session.combatRoom!.Room.Ui.EndTurnButton;
        Require(button.IsVisibleInTree() && button.IsEnabled, "Native End Turn is unavailable during planning.");
        button.ForceClick();
        await Frames(session.screen, 1);
        await WaitForPresentation(session.screen);
    }

    private static async Task Frames(Node node, int count)
    {
        for (var frame = 0; frame < count; frame++)
            await node.ToSignal(node.GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static async Task Screenshot(Node node, string variable)
    {
        var path = System.Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(path) && (variable != "STSPVP_SMOKE_SCREENSHOT" ||
            DisplayServer.GetName().Equals("headless", StringComparison.OrdinalIgnoreCase))) return;
        await node.ToSignal(node.GetTree().CreateTimer(1.25), SceneTreeTimer.SignalName.Timeout);
        using var image = node.GetViewport().GetTexture().GetImage();
        Require(image is not null && !image.IsEmpty(), "The renderer returned an empty frame.");
        // The hand and header can still render when a canvas item obscures the entire field.
        var fieldColors = new HashSet<uint>();
        for (var y = 3; y < 7; y++)
            for (var x = 1; x < 32; x++)
                fieldColors.Add(image!.GetPixel(x * image.GetWidth() / 32, y * image.GetHeight() / 10).ToRgba32());
        Require(fieldColors.Count > 12, "The rendered combat field is blank.");
        if (!string.IsNullOrWhiteSpace(path))
        {
            if (image!.GetWidth() > 960)
                image.Resize(960, image.GetHeight() * 960 / image.GetWidth(), Image.Interpolation.Lanczos);
            Require(image!.SavePng(path) == Error.Ok, "Could not write " + path);
        }
    }

    // The practice draft above: Player 1 took two cards (a common and the rare), Player 2 none.
    private static void VerifyDraftedDecks(ArenaScreen session, CardLibrary library)
    {
        var match = session.duel!;
        Require(session.firstDraft.Count == 2 && session.secondDraft.Count == 0,
            $"Drafted {session.firstDraft.Count} and {session.secondDraft.Count} cards, expected 2 and 0.");
        int Cards(PlayerSide side) => match.DrawOrder(side).Count + match.View(side).Hand.Count;
        var starterOne = library.Setup(session.firstCharacter!).Deck.Count;
        var starterTwo = library.Setup(session.secondCharacter!).Deck.Count;
        Require(Cards(PlayerSide.One) == starterOne + 2 && Cards(PlayerSide.Two) == starterTwo,
            $"Duel decks hold {Cards(PlayerSide.One)} and {Cards(PlayerSide.Two)} cards, expected {starterOne + 2} and {starterTwo}.");
        var owned = match.DrawOrder(PlayerSide.One).Concat(match.View(PlayerSide.One).Hand).Select(card => card.Id).ToList();
        Require(session.firstDraft.All(owned.Contains), "A drafted card is missing from Player 1's duel deck.");
        var rare = session.firstDraft[1];
        Require(library.Get(rare)!.Model.Rarity == MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Rare &&
            library.Get(session.firstDraft[0])!.Model.Rarity == MegaCrit.Sts2.Core.Entities.Cards.CardRarity.Common,
            "The drafted cards do not have their reward's rarity.");
        Require(session.combatRoom!.LocalPlayer.Deck.Cards.Count == starterOne + 2,
            "The native deck view does not list the drafted cards.");
        GD.Print($"[PvP Test] Draft smoke: P1 drafted {string.Join(", ", session.firstDraft)}");
    }

    // A discard asked by an effect-path card while a hosted power hears its draws (Speedster, then
    // Prepared) must complete, not be asked again and again (online test, 2026-11-29).
    private static async Task ProbeHookedDiscard(Control parent, CardLibrary library)
    {
        var session = await OpenThroughMenu(parent, Character(library, "SILENT"), Character(library, "IRONCLAD"));
        await WaitForPresentation(parent);
        DuelInputs.UseBot(5, PlayerSide.One);
        await InjectAndPlay(session.screen, "SPEEDSTER", checkCost: false);
        for (var frame = 0; frame < 600 && session.combatInput?.Idle == false; frame++)
            await Frames(parent, 1);
        var hand = session.duel!.View(PlayerSide.One).Hand.Count;
        await InjectAndPlay(session.screen, "PREPARED", checkCost: false);
        for (var frame = 0; frame < 600 && (session.duel.View(PlayerSide.One).PendingDiscard > 0 ||
             session.combatInput?.Idle == false); frame++)
            await Frames(parent, 1);
        var view = session.duel.View(PlayerSide.One);
        Require(view.PendingDiscard == 0, $"Prepared's discard never completed (pending {view.PendingDiscard}, " +
            $"inputs {DuelInputs.Log.Count(input => input.Kind == DuelInputKind.Choice)} choices).");
        GD.Print($"[PvP Test] Hooked discard: hand {hand} -> {view.Hand.Count}, " +
            $"{DuelInputs.Log.Count(input => input.Kind == DuelInputKind.Choice)} choice(s)");
    }

    private static async Task ProbeFoolArrows(Control parent, CardLibrary library)
    {
        var session = await OpenThroughMenu(parent, Character(library, "FOOL"), Character(library, "IRONCLAD"));
        await VerifyFoolArrows(parent, session);
    }

    // Player 1 (Fool) shoots, hits three times (the arrow returns), shoots again, then several rounds
    // pass with perspective switches. Every room remount must keep a single Impaled from the Fool
    // on Player 2, matching the duel's counter, with one lodged sprite on screen while it is lodged.
    private static async Task VerifyFoolArrows(Control parent, ArenaScreen session)
    {
        var arena = session.screen;
        void Check(string step)
        {
            var view = session.duel!.View(PlayerSide.One);
            var hits = view.ImpaledHitsRemaining;
            var lines = new List<string> { $"[PvP Test] ARROWS {step}: round {session.duel.Round} side {session.side} duel arrows {view.Arrows} impaledHits {hits}" };
            foreach (var (side, room) in session.perspectives)
            {
                var shooter = side == PlayerSide.One ? room.LocalPlayer : room.RivalPlayer;
                var targetCreature = side == PlayerSide.Two ? room.LocalPlayer.Creature : room.RivalPlayer.Creature;
                var mounted = room.Room is not null && GodotObject.IsInstanceValid(room.Room);
                var powers = targetCreature.Powers.OfType<ImpaledPower>().Where(power => power.Applier == shooter.Creature).ToArray();
                var sprites = !mounted ? -1 : (side == PlayerSide.Two ? room.LocalActor : room.RivalActor)
                    .FindChildren("*", "", true, false).OfType<NImpaledArrowVfx>().Count(sprite => !sprite.IsQueuedForDeletion());
                lines.Add($"    room {side}: impaled [{string.Join("; ", powers.Select(power => power.HitCounter))}] sprites {sprites}");
                Require(powers.Length <= 1, $"{step}: room {side} has {powers.Length} Impaled from the Fool.");
                if (!mounted)
                    continue;
                Require(hits > 0 ? powers.Length == 1 && powers[0].HitCounter == hits : powers.Length == 0,
                    $"{step}: room {side} shows Impaled [{string.Join(",", powers.Select(power => power.HitCounter))}] for duel hits {hits}.");
                Require(sprites == (hits > 0 ? 1 : 0), $"{step}: room {side} shows {sprites} lodged arrows for duel hits {hits}.");
            }
            GD.Print(string.Join('\n', lines));
        }
        async Task EndRound()
        {
            var round = session.duel!.Round;
            for (var guard = 0; guard < 4 && session.duel.Round == round; guard++)
                await EndNativeTurn(session);
            Require(session.duel.Round == round + 1, "The arrow check's round did not advance.");
            if (session.side != PlayerSide.One)
            {
                Press(arena, "Perspective1");
                await WaitForPresentation(parent);
            }
            await Frames(parent, 3);
        }
        Check("open");
        await InjectAndPlay(arena, "FOOLISH_SHOT");
        await Frames(parent, 2);
        Check("r1 shot");
        await EndRound();
        Check("r2 start");
        for (var hit = 1; hit <= 3; hit++)
        {
            await InjectAndPlay(arena, "STRIKE_SILENT");
            await Frames(parent, 2);
            Check($"r2 strike {hit}");
        }
        Require(session.duel!.View(PlayerSide.One) is { Arrows: 1, ImpaledHitsRemaining: 0 }, "Three hits did not return the arrow.");
        await EndRound();
        Check("r3 start");
        await InjectAndPlay(arena, "FOOLISH_SHOT");
        await Frames(parent, 2);
        Check("r3 shot");
        for (var round = 4; round <= 6; round++)
        {
            await EndRound();
            Check($"r{round} start");
        }
        Press(arena, "Perspective2");
        await WaitForPresentation(parent);
        await Frames(parent, 3);
        Check("r6 as P2");
        await Screenshot(parent, "STSPVP_SMOKE_ARROW_SCREENSHOT");
    }

    // Spawn Cards fits inside the viewport, scrolls through the whole catalog, and closes on a real Escape.
    private static async Task VerifySpawnPicker(Control parent, Control arena, CardLibrary library)
    {
        Press(arena, "SpawnCards");
        await Frames(parent, 3);
        var picker = arena.FindChild("CardPicker", true, false) as AcceptDialog
            ?? throw new InvalidOperationException("Spawn Cards did not open the picker.");
        Require(picker.Title.StartsWith("Spawn Cards", StringComparison.Ordinal), $"Picker title is '{picker.Title}'.");
        // Headless runs have no real window, so layout is only checked when rendered.
        if (!DisplayServer.GetName().Equals("headless", StringComparison.OrdinalIgnoreCase))
            VerifySpawnPickerLayout(parent, picker, library);
        await Screenshot(parent, "STSPVP_SMOKE_PICKER_SCREENSHOT");
        parent.GetViewport().PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }, true);
        await Frames(parent, 2);
        Require(!GodotObject.IsInstanceValid(picker) || !picker.Visible, "Escape did not close Spawn Cards.");
        Require(DuelPauseMenu.Find(arena) is null,
            "Escape on Spawn Cards also opened the duel menu.");
    }

    private static void VerifySpawnPickerLayout(Control parent, AcceptDialog picker, CardLibrary library)
    {
        var screen = parent.GetViewport().GetVisibleRect().Size;
        var top = picker.Position.Y - picker.GetThemeConstant("title_height");
        Require(picker.Position.X >= 0 && top >= 0 && picker.Position.X + picker.Size.X <= screen.X &&
            picker.Position.Y + picker.Size.Y <= screen.Y,
            $"Spawn Cards at {picker.Position} size {picker.Size} (title top {top}) leaves the {screen} screen.");
        var list = picker.FindChild("CardResults", true, false) as ItemList
            ?? throw new InvalidOperationException("Spawn Cards has no card list.");
        Require(list.ItemCount == library.Entries.Count, $"Spawn Cards lists {list.ItemCount} of {library.Entries.Count} cards.");
        var listBottom = list.GetGlobalRect().End.Y;
        Require(listBottom <= picker.Size.Y, $"The card list ends at {listBottom}, below the picker's {picker.Size.Y}.");
        var bar = list.GetVScrollBar();
        Require(bar.Visible && bar.MaxValue > bar.Page, "The Spawn Cards list does not scroll.");
    }

    private static async Task InjectAndPlay(Control arena, string id, bool checkCost = true)
    {
        var session = active!;
        Press(arena, "SpawnCards");
        var picker = arena.FindChild("CardPicker", true, false) as AcceptDialog
            ?? throw new InvalidOperationException("Spawn Cards did not open the picker.");
        var search = picker.FindChild("SearchCards", true, false) as LineEdit
            ?? throw new InvalidOperationException("Picker has no search input.");
        search.Text = id;
        search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
        picker.EmitSignal(AcceptDialog.SignalName.Confirmed);
        await Frames(arena, 2);
        var room = session.combatRoom!;
        var model = room.LocalPlayer.PlayerCombatState!.Hand.Cards[^1];
        Require(model.Id.Entry == id && room.Room.Ui.Hand.GetCardHolder(model) != null, $"Missing native hand card {id}.");
        var targeted = model.TargetType == TargetType.AnyEnemy;
        if (targeted)
            Require(!model.TryManualPlay(room.LocalPlayer.Creature), "An attack accepted the local player as its target.");
        var energy = session.duel!.View(session.side).Energy;
        if (id == "STRIKE_IRONCLAD")
            await AimStrike(session, model);
        else
            Require(model.TryManualPlay(targeted ? room.RivalPlayer.Creature : null), $"Native play dispatch rejected {id}.");
        await Frames(arena, 2);
        if (!checkCost)
            return;
        var after = session.duel.View(session.side);
        Require(after.Energy == energy - session.library.Get(id)!.Card.Cost, $"Wrong cost after {id}.");
    }
}
