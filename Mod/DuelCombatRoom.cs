using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Pooling;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Orbs;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>Owns one offline native run presentation of a duel perspective.</summary>
internal sealed class DuelCombatRoom : IDisposable
{
    private static DuelCombatRoom? current;
    internal static DuelCombatRoom? Current => current;
    private static readonly FieldInfo SideField = AccessTools.Field(typeof(Creature), "<Side>k__BackingField");
    private static readonly FieldInfo TurnField = AccessTools.Field(typeof(CombatManager), "_turnState");
    private static readonly Action<NetCombatCardDb, CombatRoom> DisconnectCardDatabase =
        AccessTools.MethodDelegate<Action<NetCombatCardDb, CombatRoom>>(
            AccessTools.DeclaredMethod(typeof(NetCombatCardDb), "OnCombatEnded"));
    private readonly NativeBackdrop stage;
    private readonly CombatRoom model;
    private readonly RunManager runManager = (RunManager)AccessTools.Constructor(typeof(RunManager)).Invoke(null);
    private readonly CombatManager combatManager = (CombatManager)AccessTools.Constructor(typeof(CombatManager)).Invoke(null);
    private readonly NetCombatCardDb cardDatabase = new();
    private bool initialized;
    private bool disposed;
    private ulong? previousNetId;
    private DuelActorAttachments? left;
    private DuelActorAttachments? right;
    private NFoolCombatUi? bow;
    private IReadOnlyList<string> melodies = [];
    private bool firstView = true;
    private static readonly Action<NFoolCombatUi> RefreshSymbols =
        AccessTools.MethodDelegate<Action<NFoolCombatUi>>(AccessTools.DeclaredMethod(typeof(NFoolCombatUi), "SetMelodyAmounts"));
    internal NRun Host { get; private set; } = null!;
    internal NCombatRoom Room { get; private set; } = null!;
    internal RunState Run { get; }
    internal CombatState State => model.CombatState;
    internal CombatRoom Model => model;
    internal Player LocalPlayer { get; }
    internal Player RivalPlayer { get; }
    internal NCreature LocalActor => Room.GetCreatureNode(LocalPlayer.Creature)!;
    internal NCreature RivalActor => Room.GetCreatureNode(RivalPlayer.Creature)!;

    internal static void Install(Harmony harmony)
    {
        // The debug run lives in the menu layer so returning to character selection
        // doesn't destroy the menu. Native consumers discover it through the same
        // getter used by NRun, the overlay stack, the hand and targeting manager.
        harmony.Patch(AccessTools.PropertyGetter(typeof(NGame), nameof(NGame.CurrentRunNode)),
            prefix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(FindHost)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(NRun), nameof(NRun.Instance)),
            prefix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(FindHost)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(NGame), nameof(NGame.MainMenu)),
            prefix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(HideHostMenu)));
        // Each player has one private native run, hooks, play history and combat card
        // registry for the duration of the duel. The active view selects its services.
        harmony.Patch(AccessTools.PropertyGetter(typeof(RunManager), nameof(RunManager.Instance)),
            prefix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(FindRunManager)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(CombatManager), nameof(CombatManager.Instance)),
            prefix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(FindCombatManager)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(NetCombatCardDb), nameof(NetCombatCardDb.Instance)),
            prefix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(FindCardDatabase)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(ImpaledPower), "IsVisibleInternal"),
            postfix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(ShowRevealedImpale)));
        // The duel owns each side's melodies (cards it resolves itself leave no native history):
        // the native melody queries a card or the bow asks about the local player read them.
        harmony.Patch(AccessTools.Method(typeof(MelodyCmd), nameof(MelodyCmd.HasMelody)),
            prefix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(PlayedMelody)));
        harmony.Patch(AccessTools.Method(typeof(MelodyCmd), nameof(MelodyCmd.MelodyCount)),
            prefix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(CountMelodies)));
        harmony.Patch(AccessTools.Method(typeof(MelodyCmd), nameof(MelodyCmd.AllMelodiesCompletion), [typeof(Player)]),
            prefix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(MelodiesCompleted)));
        // Steady Cadence: losing every melody mid-turn (the next snapshot drops the duel's).
        harmony.Patch(AccessTools.Method(typeof(MelodyCmd), nameof(MelodyCmd.LoseAll)),
            prefix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(NoteMelodiesLost)));
        harmony.Patch(AccessTools.PropertyGetter(typeof(OrbModel), nameof(OrbModel.HoverTips)),
            postfix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(GlassForecast)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(OrbModel), "ModifyOrbValue"),
            prefix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(RivalOrbValue)));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(NSovereignBladeVfx), "UpdateHoverTip"),
            postfix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(AlignRivalBladeTip)));
        // DuelActorAttachments owns the one blade visual per player (driven by the duel's Forge).
        // The native blade card models of a duel room would add their own visual whenever a
        // native Forge ran (Spoils of Battle, Furnace) or the card entered a pile, and the
        // native lookup is by card model, so it never finds ours: two blades orbited.
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ForgeCmd), nameof(ForgeCmd.PlayCombatRoomForgeVfx)),
            prefix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(SkipNativeBladeVfx)));
        // A lingering room's hotkeys (deck, piles, End Turn) would act on the mounted run.
        harmony.Patch(AccessTools.DeclaredMethod(typeof(MegaCrit.Sts2.Core.Nodes.CommonUi.NHotkeyManager), "CanFire"),
            postfix: new HarmonyMethod(typeof(DuelCombatRoom), nameof(QuietLingeringHotkeys)));
    }

    private static bool SkipNativeBladeVfx() => current is null && lingering.Count == 0;

    private static void QuietLingeringHotkeys(Node owner, ref bool __result)
    {
        if (__result && lingering.Count > 0 && IsLingering(owner))
            __result = false;
    }

    private static bool FindRunManager(ref RunManager __result)
    {
        if (current is null) return true;
        __result = current.runManager;
        return false;
    }

    private static bool FindCombatManager(ref CombatManager __result)
    {
        if (current is null) return true;
        __result = current.combatManager;
        return false;
    }

    private static bool FindCardDatabase(ref NetCombatCardDb __result)
    {
        if (current is null) return true;
        __result = current.cardDatabase;
        return false;
    }

    private static void AlignRivalBladeTip(NSovereignBladeVfx __instance, NHoverTipSet? ____hoverTip, Control ____hitbox)
    {
        // The native blade pins its card preview to the right of a player on the
        // left. Keep a mirrored blade's preview inside the defender's viewport.
        if (____hoverTip is not null && current?.RivalPlayer == __instance.Card.Owner)
            ____hoverTip.SetAlignment(____hitbox.GetGlobalRect().Abs(), HoverTipAlignment.Left);
    }

    private static bool PlayedMelody(Player __0, CardTag __1, ref bool __result)
    {
        if (current?.LocalPlayer != __0) return true;
        __result = current.melodies.Contains(__1.ToString());
        return false;
    }

    private static bool CountMelodies(Player __0, ref int __result)
    {
        if (current?.LocalPlayer != __0) return true;
        __result = current.melodies.Count;
        return false;
    }

    // All three held: the native count of this turn's resets (as the card-play variant counts them).
    private static bool MelodiesCompleted(Player __0, ref int? __result)
    {
        if (current?.LocalPlayer != __0) return true;
        __result = current.melodies.Count == 3 ? current.MelodyResetsThisTurn() : null;
        return false;
    }

    private static void NoteMelodiesLost(Player __0)
    {
        if (current?.LocalPlayer == __0)
            current.MelodiesLost = true;
    }

    /// <summary>A native play made the local player lose every melody since the last snapshot.</summary>
    internal bool MelodiesLost { get; set; }

    internal int MelodyResetsThisTurn() => CombatManager.Instance.History.Entries
        .Count(entry => entry is MegaCrit.Sts2.Core.Combat.History.Entries.MelodiesLostEntry && entry.Actor == LocalPlayer.Creature &&
            entry.HappenedThisTurn(State));

    private static void GlassForecast(OrbModel __instance, ref IEnumerable<IHoverTip> __result)
    {
        if (current is { } duel && __instance is GlassOrb glass &&
            (duel.LocalPlayer.PlayerCombatState?.OrbQueue.Orbs.Contains(glass) == true ||
             duel.RivalPlayer.PlayerCombatState?.OrbQueue.Orbs.Contains(glass) == true))
            __result = DuelOrbs.WithGlassForecast(glass, __result);
    }

    private static bool RivalOrbValue(OrbModel __instance, decimal __0, ref decimal __result)
    {
        if (current is not { } duel || duel.RivalPlayer.PlayerCombatState?.OrbQueue.Orbs.Contains(__instance) != true)
            return true;
        // This player's combat hooks are disabled in the offline run. Use their
        // revealed Focus for the same modifier that a local orb gets from the game.
        var focus = duel.RivalPlayer.Creature.GetPower<FocusPower>();
        __result = focus?.ModifyOrbValue(__instance, __0) ?? __0;
        return false;
    }

    private static bool FindHost(ref NRun __result)
    {
        if (current?.Host is not { } host)
            return true;
        __result = host;
        return false;
    }

    private static bool HideHostMenu(ref NMainMenu? __result)
    {
        if (current?.Host?.IsNodeReady() != true)
            return true;
        // ActiveScreenContext prioritizes the main menu over any combat or pile
        // screen. Keep its ordinary run/overlay selection and controller focus.
        __result = null;
        return false;
    }

    private static void ShowRevealedImpale(ImpaledPower __instance, ref bool __result)
    {
        // Co-op normally hides another Fool's counter. The defender can see
        // this one once the rival's opening snapshot reveals a lodged arrow.
        if (current is { } duel && __instance.Applier == duel.RivalPlayer.Creature)
            __result = true;
    }

    // runSeed seeds this perspective's native run (its card generation and choices). Both PCs of
    // an online duel derive it from the duel seed and side, so their rooms draw the same numbers.
    // Drafted cards join each native run deck (the top bar's deck view); the duel engine owns the piles.
    // Owners are set below, as for the starter cards (the run for the local deck, the loop for the rival's).
    // localRelics: the local player's relics (a Blitz run's, by id) in place of the character's
    // starter relics. Relics the duel cannot run stay in the tray, greyed out (NativeRelicAdmission).
    internal DuelCombatRoom(CharacterModel local, CharacterModel rival, NativeBackdrop stage, string runSeed,
        IEnumerable<CardModel>? localDraft = null, IEnumerable<CardModel>? rivalDraft = null, bool replaceDecks = false,
        IReadOnlyList<string>? localRelics = null, IReadOnlyList<string>? localPotions = null, int potionSlots = 3,
        IReadOnlyList<string?>? relicStates = null)
    {
        this.stage = stage;
        LocalPlayer = Player.CreateForNewRun(local, UnlockState.all, 1);
        RivalPlayer = Player.CreateForNewRun(rival, UnlockState.all, 2);
        if (localRelics is not null)
        {
            foreach (var starter in LocalPlayer.Relics.ToArray())
                LocalPlayer.RemoveRelicInternal(starter, silent: true);
            for (var index = 0; index < localRelics.Count; index++)
                if (NativeModels.Relic(localRelics[index])?.ToMutable() is { } relic)
                {
                    SavedState.Fill(relic, relicStates?.ElementAtOrDefault(index));
                    LocalPlayer.AddRelicInternal(relic, -1, silent: true);
                }
                else
                    GD.PushWarning($"[PvP Test] Unknown relic {localRelics[index]} left out of the duel.");
        }
        foreach (var relic in LocalPlayer.Relics.Where(NativeRelicAdmission.Inactive))
            relic.Status = RelicStatus.Disabled;
        // The run's potion belt; native uses and procures change it, and every native
        // transaction's snapshot copies it into the duel (NativePlanningSnapshot).
        if (localPotions is not null)
        {
            var slots = Math.Max(potionSlots, localPotions.Count);
            if (slots > LocalPlayer.MaxPotionCount)
                LocalPlayer.AddToMaxPotionCount(slots - LocalPlayer.MaxPotionCount);
            else if (slots < LocalPlayer.MaxPotionCount)
                LocalPlayer.SubtractFromMaxPotionCount(LocalPlayer.MaxPotionCount - slots);
            foreach (var id in localPotions)
                if (NativeModels.Potion(id) is { } potion)
                    LocalPlayer.AddPotionInternal(potion.ToMutable(), -1, silent: true);
        }
        foreach (var (player, draft) in new[] { (LocalPlayer, localDraft), (RivalPlayer, rivalDraft) })
        {
            // Blitz PvP: the "draft" is the run's whole deck.
            if (replaceDecks)
                foreach (var starter in player.Deck.Cards.ToArray())
                    player.Deck.RemoveInternal(starter, true);
            foreach (var canonical in draft ?? [])
            {
                // Blitz deck cards come mutable (already upgraded); drafted ones canonical.
                var card = canonical.IsMutable ? canonical : canonical.ToMutable();
                card.FloorAddedToDeck = 1;
                player.Deck.AddInternal(card, -1, true);
            }
        }
        Run = RunState.CreateForTest([LocalPlayer], seed: runSeed);
        RivalPlayer.RunState = Run;
        foreach (var card in RivalPlayer.Deck.Cards)
            card.Owner = RivalPlayer;
        RivalPlayer.DeactivateHooks();
        model = new CombatRoom(ModelDb.Encounter<SlimesWeak>().ToMutable(), Run);
        // Native constructors make every player an ally. Change the side on this
        // disposable rival before attaching it so enemy-target and AoE queries agree.
        SideField.SetValue(RivalPlayer.Creature, CombatSide.Enemy);
        State.AddPlayer(LocalPlayer);
        State.AddPlayer(RivalPlayer);
        Run.PushRoom(model);
    }

    // backdrop: false for a room nobody sees (the opponent's replayed turn online).
    internal void Mount(Control parent, bool backdrop = true)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        // Card faces queued for deletion since the last room was freed (a lingering room frees none)
        // must not be handed out by the pool to this room.
        PrunePools();
        // Online the rooms persist: a lingering room comes back as it is (animations continue).
        LastMountResumed = Resume();
        if (LastMountResumed)
            return;
        if (current is not null || RunManager.Instance.DebugOnlyGetState() is not null || NRun.Instance is not null)
            throw new InvalidOperationException("A native run is already active.");
        previousNetId = LocalContext.NetId;
        current = this;
        try
        {
            LocalContext.NetId = LocalPlayer.NetId;
            InitializeModels();
            var turn = TurnField.GetValue(combatManager)!;
            // SetCurrentRoom publishes the active screen before NCombatUi.Activate
            // has attached the energy counter. Delay its native enable until then.
            AccessTools.Property(turn.GetType(), "IsInProgress").SetValue(turn, false);
            Host = NRun.Create(Run);
            parent.AddChild(Host);
            Host.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            Room = NCombatRoom.Create(model, CombatRoomMode.ActiveCombat)
                ?? throw new InvalidOperationException("The native combat room could not be created.");
            Host.SetCurrentRoom(Room);
            if (backdrop)
                stage.AttachTo(Room);
            // NCombatRoom's normal initial positioning uses the entity's controller
            // to select a container. A rival player needs the enemy container origin.
            RivalActor.Reparent(Room.GetNode<Control>("%EnemyContainer"), false);
            MirrorBody(RivalActor);
            RivalActor.IntentContainer.ZIndex = Math.Max(RivalActor.IntentContainer.ZIndex, RivalActor.OrbManager!.ZIndex + 1);
            left = new(this, LocalActor, false);
            right = new(this, RivalActor, true);
            Room.Ui.Activate(State);
            bow = Room.Ui.FindChildren("*", "Control", true, false).OfType<NFoolCombatUi>().Single();
            AccessTools.Property(turn.GetType(), "IsInProgress").SetValue(turn, true);
            AccessTools.Property(turn.GetType(), "IsStarting").SetValue(turn, false);
            LocalPlayer.PlayerCombatState!.Phase = PlayerTurnPhase.Play;
            runManager.ActionQueueSynchronizer.SetCombatState(ActionSynchronizerCombatState.PlayPhase);
            Room.Ui.Enable();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void InitializeModels()
    {
        if (initialized) return;
        runManager.SetUpNewSingleplayer(Run, false, null);
        runManager.CombatReplayWriter.IsEnabled = false;
        LocalContext.NetId = LocalPlayer.NetId;
        RivalPlayer.ResetCombatState();
        combatManager.SetUpCombat(State);
        var turn = TurnField.GetValue(combatManager)!;
        AccessTools.Property(turn.GetType(), "IsInProgress").SetValue(turn, true);
        AccessTools.Property(turn.GetType(), "IsStarting").SetValue(turn, false);
        initialized = true;
    }

    internal async Task WithModels(Func<DuelCombatRoom, Task> action)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (current == this)
        {
            await action(this);
            return;
        }
        var visible = current;
        var previousId = LocalContext.NetId;
        var visibleHost = visible?.Host;
        var mode = visibleHost?.ProcessMode ?? Node.ProcessModeEnum.Inherit;
        try
        {
            if (visibleHost is not null) visibleHost.ProcessMode = Node.ProcessModeEnum.Disabled;
            current = this;
            LocalContext.NetId = LocalPlayer.NetId;
            InitializeModels();
            await action(this);
        }
        finally
        {
            current = visible;
            LocalContext.NetId = previousId;
            if (GodotObject.IsInstanceValid(visibleHost)) visibleHost!.ProcessMode = mode;
        }
    }

    internal static void MirrorBody(NCreature actor)
    {
        var body = actor.Visuals.GetCurrentBody();
        body.Scale *= new Vector2(-1, 1);
        body.Position *= new Vector2(-1, 1);
        // Keep the native health bar, reticle and text facing the viewer.
        var bounds = actor.Visuals.Bounds;
        bounds.Position = new Vector2(-bounds.Position.X - bounds.Size.X, bounds.Position.Y);
        actor.Hitbox.Position = new Vector2(-actor.Hitbox.Position.X - actor.Hitbox.Size.X, actor.Hitbox.Position.Y);
        if (actor.GetNodeOrNull<Control>("%SelectionReticle") is { } reticle)
            reticle.Position = actor.Hitbox.Position;
        if (actor.OrbManager is { } orbs)
            orbs.Position = actor.Visuals.OrbPosition.Position * new Vector2(-1, 1);
    }

    internal void RefreshAttachments(PlayerView local, PlayerView rival)
    {
        left!.Update(local);
        right!.Update(rival);
        if (firstView)
        {
            left.Orbs.BeginTurn();
            firstView = false;
        }
        if (!melodies.SequenceEqual(local.Melodies))
        {
            melodies = local.Melodies;
            RefreshSymbols(bow!);
        }
        if (melodies.Count > 0 || LocalPlayer.PlayerCombatState!.Arrows.Count > 0)
            bow!.Show();
    }

    internal void PlayOrbTurnSounds(bool local) => (local ? left : right)?.Orbs.EndTurn();
    internal void PlayOrbCardSounds(IReadOnlyList<CombatEvent> events) => DuelOrbs.CardSounds(events);
    internal void PlayOrbHitSound(CombatEvent item, string? cardId) => DuelOrbs.HitSound(item, cardId);

    internal void AnimateBlade(bool local) =>
        (local ? left : right)?.AttackBlade((local ? RivalActor : LocalActor).VfxSpawnPosition);

    internal NCreature? OstyActor(bool local) => (local ? left : right)?.OstyActor;
    internal void SetOstyShield(bool local, int hp) => (local ? left : right)?.SetOsty(hp);

    private static readonly HashSet<DuelCombatRoom> lingering = [];
    private bool lingerHidden;

    /// <summary>The duel's presentation of this room (kept while the room's nodes live).</summary>
    internal DuelCombatFeedback? Feedback { get; set; }

    /// <summary>The last Mount brought a lingering room back instead of building one.</summary>
    internal bool LastMountResumed { get; private set; }

    /// <summary>True for a card of a room left in the tree by <see cref="Linger"/>: it takes no input.</summary>
    internal static bool IsLingering(ICombatState? state) =>
        state is not null && lingering.Any(room => ReferenceEquals(room.State, state));

    internal static bool IsLingering(Node node) =>
        lingering.Any(room => room.Host is { } host && GodotObject.IsInstanceValid(host) && host.IsAncestorOf(node));

    /// <summary>
    /// Gives up the native context like <see cref="Suspend"/> but keeps the room's nodes: online the
    /// own room stays on screen, its creatures, intents and counters animating, while the opponent's
    /// turn replays; the opponent's room waits out of sight (<paramref name="hidden"/>) for the next
    /// round. Both keep processing: card animations in flight must finish as they would on screen. Nothing in it may act. The next Mount resumes it; Suspend frees it.
    /// </summary>
    internal void Linger(bool hidden = false)
    {
        if (current != this) return;
        lingerHidden = hidden;
        // NRun pumps the current run's net service each frame; only the mounted run may.
        Host.SetProcess(false);
        Host.SetProcessInput(false);
        Host.SetProcessUnhandledInput(false);
        // Timer callbacks are logic reading the native singletons, which now answer for the other
        // run (the run timer would show itself from the other run's map visibility).
        foreach (var timer in Host.FindChildren("*", "Timer", true, false).OfType<Godot.Timer>())
            timer.Paused = true;
        current = null;
        LocalContext.NetId = previousNetId;
        lingering.Add(this);
    }

    // Takes the native context back for a lingering room: the same nodes, mid-animation.
    private bool Resume()
    {
        if (!lingering.Contains(this))
            return false;
        if (current is not null || NRun.Instance is not null)
            throw new InvalidOperationException("A native run is already active.");
        lingering.Remove(this);
        if (!GodotObject.IsInstanceValid(Host))
        {
            FreeHost();
            return false;
        }
        previousNetId = LocalContext.NetId;
        current = this;
        LocalContext.NetId = LocalPlayer.NetId;
        Host.SetProcess(true);
        Host.SetProcessInput(true);
        Host.SetProcessUnhandledInput(true);
        foreach (var timer in Host.FindChildren("*", "Timer", true, false).OfType<Godot.Timer>())
            timer.Paused = false;
        // The turn state a mount sets up (the native round is held in its play phase).
        var turn = TurnField.GetValue(combatManager)!;
        AccessTools.Property(turn.GetType(), "IsInProgress").SetValue(turn, true);
        AccessTools.Property(turn.GetType(), "IsStarting").SetValue(turn, false);
        LocalPlayer.PlayerCombatState!.Phase = PlayerTurnPhase.Play;
        runManager.ActionQueueSynchronizer.SetCombatState(ActionSynchronizerCombatState.PlayPhase);
        ScrubHand();
        Room.Ui.Enable();
        // As after a mount: the next view starts the orbs' turn.
        firstView = true;
        return true;
    }

    private static readonly FieldInfo AwaitingQueueField = AccessTools.Field(typeof(NPlayerHand), "_holdersAwaitingQueue");

    // While a room lingers, a card face it returned to the global pool can be handed to the other
    // room (and freed there) although one of its hand holders still points at it; a rebuilt room
    // never had such holders. Drop them; the duel's next hand sync makes those cards' faces again.
    private void ScrubHand()
    {
        var hand = Room.Ui.Hand;
        var awaiting = (HashSet<NHandCardHolder>)AwaitingQueueField.GetValue(hand)!;
        var stale = hand.CardHolderContainer.GetChildren().OfType<NHandCardHolder>().Concat(awaiting)
            .Where(holder => holder.CardNode is not { } face || !GodotObject.IsInstanceValid(face) || !holder.IsAncestorOf(face))
            .Distinct().ToArray();
        if (stale.Length > 0)
            GD.Print($"[PvP Test] Resumed room ({LocalPlayer.Character.Id.Entry}) dropped {stale.Length} hand holders whose card face left it: " +
                string.Join(", ", stale.Select(holder => $"{(awaiting.Contains(holder) ? "awaiting" : "hand")} " +
                    (holder.CardNode is not { } face ? "no face" : !GodotObject.IsInstanceValid(face) ? "freed face" :
                        $"{face.Model?.Id.Entry} under {face.GetParent()?.Name ?? "nothing"}"))));
        foreach (var holder in stale)
        {
            awaiting.Remove(holder);
            holder.GetParent()?.RemoveChild(holder);
            holder.QueueFree();
        }
    }

    private void ReleaseLingering()
    {
        if (!lingering.Remove(this)) return;
        var visible = current;
        var visibleId = LocalContext.NetId;
        current = this;
        LocalContext.NetId = LocalPlayer.NetId;
        try
        {
            FreeHost();
        }
        finally
        {
            current = visible;
            LocalContext.NetId = visibleId;
        }
    }

    private void FreeHost()
    {
        try
        {
            if (GodotObject.IsInstanceValid(Host))
            {
                Host.GetParent()?.RemoveChild(Host);
                // The map releases subscriptions to its RunManager in PREDELETE.
                // Finish that cleanup while this perspective still owns the native context.
                Host.Free();
                PrunePools();
            }
        }
        finally
        {
            Host = null!;
            Room = null!;
            Feedback = null;
            left = right = null;
            bow = null;
            melodies = [];
            firstView = true;
        }
    }

    internal void Suspend()
    {
        ReleaseLingering();
        if (current != this) return;
        try
        {
            FreeHost();
        }
        finally
        {
            current = null;
            LocalContext.NetId = previousNetId;
        }
    }

    private static readonly Dictionary<Type, INodePool> Pools = (Dictionary<Type, INodePool>)
        AccessTools.Field(typeof(NodePool), "_pools").GetValue(null)!;

    // The game's node pools are global and do not take a freed-to-pool node out of the tree.
    // A pooled node still inside this room (a card face returned after an animation) dies with
    // it; drop such dead nodes so the pool never hands them out again (NCard.OnReturnedFromPool
    // on a disposed object).
    private static void PrunePools()
    {
        foreach (var pool in Pools.Values)
            foreach (var name in new[] { "_freeObjects", "_usedObjects" })
                if (AccessTools.Field(pool.GetType(), name)?.GetValue(pool) is System.Collections.IEnumerable items)
                {
                    var dead = items.Cast<GodotObject>().Where(node => !GodotObject.IsInstanceValid(node) ||
                        name == "_freeObjects" && node.IsQueuedForDeletion()).ToArray();
                    if (dead.Length == 0)
                        continue;
                    var remove = items.GetType().GetMethod("Remove")!;
                    foreach (var node in dead)
                        remove.Invoke(items, [node]);
                    GD.Print($"[PvP Test] Pruned {dead.Length} freed nodes from {pool.GetType().GenericTypeArguments[0].Name} pool");
                }
    }

    public void Dispose()
    {
        if (disposed) return;
        Suspend();
        if (current is not null)
            throw new InvalidOperationException("Suspend the visible duel before releasing another player's run.");
        disposed = true;
        if (runManager.DebugOnlyGetState() != Run) return;
        // RunManager.CleanUp uses the current native context. Release both sides
        // separately, including a suspended owner whose combat was never shown again.
        var savedId = LocalContext.NetId;
        current = this;
        LocalContext.NetId = LocalPlayer.NetId;
        try
        {
            DisconnectCardDatabase(cardDatabase, model);
            cardDatabase.ClearCardsForTesting();
            combatManager.StateTracker.SetState(null!);
            runManager.CleanUp(true);
        }
        finally
        {
            current = null;
            LocalContext.NetId = savedId;
        }
    }
}
