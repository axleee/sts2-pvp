using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Transport.Steam;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Platform.Steam;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Vfx.Utilities;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.addons.mega_text;
using StsPvp.Combat;

namespace StsPvp;

// The Quick PvP character select: a separate instance of the native
// character select scene (the co-op instance is never touched). Every
// character and Random are available.
//
// With Steam (or -fastmp for local tests) it hosts a two-player lobby, tagged by a seed
// starting with "STSPVP" so a joining PC with the mod opens this screen too. While nobody has
// joined it is practice: left click picks Player 1 and right click Player 2, and Ready opens a
// local duel. Once a friend joins, each PC picks its own character (host = Player 1), Ready is
// the native ready-up, and the lobby's BeginRun opens the online duel on both PCs.
internal sealed class PvpCharacterSelect
{
    // Player 2 is shown with the native remote-player outline.
    private const ulong SecondPlayerId = 2;

    private static readonly AccessTools.FieldRef<NMainMenuSubmenuStack, PackedScene> ScreenScene =
        AccessTools.FieldRefAccess<NMainMenuSubmenuStack, PackedScene>("_characterSelectScreenScene");
    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, NCharacterSelectButton?> SelectedButton =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, NCharacterSelectButton?>("_selectedButton");
    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, NConfirmButton> EmbarkButton =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, NConfirmButton>("_embarkButton");
    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, NBackButton> BackButton =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, NBackButton>("_backButton");
    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, NCharacterSelectButton> RandomButton =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, NCharacterSelectButton>("_randomCharacterButton");
    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, Control> InfoPanel =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, Control>("_infoPanel");
    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, MegaLabel> NameLabel =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, MegaLabel>("_name");
    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, MegaRichTextLabel> Description =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, MegaRichTextLabel>("_description");
    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, MegaLabel> HpLabel =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, MegaLabel>("_hp");
    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, MegaLabel> GoldLabel =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, MegaLabel>("_gold");
    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, MegaRichTextLabel> RelicTitle =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, MegaRichTextLabel>("_relicTitle");
    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, MegaRichTextLabel> RelicDescription =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, MegaRichTextLabel>("_relicDescription");
    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, TextureRect> RelicIcon =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, TextureRect>("_relicIcon");
    private static readonly AccessTools.FieldRef<NCharacterSelectScreen, TextureRect> RelicOutline =
        AccessTools.FieldRefAccess<NCharacterSelectScreen, TextureRect>("_relicIconOutline");

    private static PvpCharacterSelect? current;
    internal const string SeedTag = "STSPVP";
    private static (NCharacterSelectScreen From, NCharacterSelectScreen To)? redirect;
    // Set by the right mouse press before the GUI sees it: a right click that
    // focuses a button must pick Player 2, not Player 1.
    private static bool rightHeld;

    private readonly NCharacterSelectScreen screen;
    private readonly VersusBackground versus;
    private readonly HashSet<NCharacterSelectButton> wired = [];
    // The local pick (native selection) and, in practice, Player 2's pick (remote outline).
    private NCharacterSelectButton? first;
    private NCharacterSelectButton? second;
    // The joined friend's pick, from the lobby.
    private CharacterModel? remoteCharacter;
    private Tween? infoTween;
    private Vector2? infoRest;
    private bool embarking;
    private ModelId? pendingUnlock;
    // Blitz PvP (seed tag STSPVP-BLITZ): no practice and no draft; the lobby starts both Blitz runs.
    private bool blitz;

    private PvpCharacterSelect(NCharacterSelectScreen native)
    {
        screen = native;
        versus = new VersusBackground(native);
    }

    internal static PvpCharacterSelect? Current =>
        current is not null && GodotObject.IsInstanceValid(current.screen) ? current : null;
    internal NCharacterSelectScreen Screen => screen;
    internal VersusBackground Versus => versus;
    internal CharacterModel? First => IsClient ? remoteCharacter : first?.Character;
    internal CharacterModel? Second => IsClient ? first?.Character : RemoteJoined ? remoteCharacter : second?.Character;

    private StartRunLobby? Lobby => screen.Lobby;
    private NetGameType Mode => Lobby?.NetService.Type ?? NetGameType.Singleplayer;
    internal bool IsClient => Mode == NetGameType.Client;
    internal bool IsHosting => Mode == NetGameType.Host;
    internal bool RemoteJoined => Mode.IsMultiplayer() && Lobby!.Players.Count > 1;
    private PlayerSide LocalSide => IsClient ? PlayerSide.Two : PlayerSide.One;
    private PlayerSide RemoteSide => IsClient ? PlayerSide.One : PlayerSide.Two;
    internal NConfirmButton Ready => EmbarkButton(screen);
    internal IEnumerable<NCharacterSelectButton> Buttons => screen
        .GetNode<Control>("CharSelectButtons/ButtonContainer").GetChildren().OfType<NCharacterSelectButton>();
    internal bool Visible => screen.IsVisibleInTree();
    internal bool IsBlitz => blitz;

    private static bool Owns(object? candidate) =>
        current is not null && ReferenceEquals(candidate, current.screen);

    internal static void Install(Harmony harmony)
    {
        var type = typeof(NCharacterSelectScreen);
        Prefix(harmony, AccessTools.DeclaredMethod(type, nameof(NCharacterSelectScreen.SelectCharacter)), nameof(SelectCharacterPrefix));
        Prefix(harmony, AccessTools.DeclaredMethod(type, "OnEmbarkPressed"), nameof(EmbarkPrefix));
        harmony.Patch(AccessTools.DeclaredMethod(type, nameof(NCharacterSelectScreen.OnSubmenuOpened)),
            prefix: new HarmonyMethod(typeof(PvpCharacterSelect), nameof(OpenedPrefix)),
            postfix: new HarmonyMethod(typeof(PvpCharacterSelect), nameof(OpenedPostfix)));
        harmony.Patch(AccessTools.DeclaredMethod(type, "UpdateRandomCharacterVisibility"),
            postfix: new HarmonyMethod(typeof(PvpCharacterSelect), nameof(RandomVisible)));
        var button = typeof(NCharacterSelectButton);
        harmony.Patch(AccessTools.DeclaredMethod(button, nameof(NCharacterSelectButton.Init)),
            postfix: new HarmonyMethod(typeof(PvpCharacterSelect), nameof(Unlock)));
        harmony.Patch(AccessTools.DeclaredMethod(button, nameof(NCharacterSelectButton.InitAsRandom)),
            postfix: new HarmonyMethod(typeof(PvpCharacterSelect), nameof(UnlockRandom)));
        // Online lobby.
        Prefix(harmony, AccessTools.DeclaredMethod(type, nameof(NCharacterSelectScreen.BeginRun)), nameof(BeginRunPrefix));
        Prefix(harmony, AccessTools.DeclaredMethod(type, nameof(NCharacterSelectScreen.SeedChanged)), nameof(SeedChangedPrefix));
        Prefix(harmony, AccessTools.DeclaredMethod(type, nameof(NCharacterSelectScreen.InitializeMultiplayerAsClient)), nameof(JoinPrefix));
        foreach (var name in new[] { nameof(NCharacterSelectScreen.PlayerConnected), nameof(NCharacterSelectScreen.PlayerChanged),
                     nameof(NCharacterSelectScreen.RemotePlayerDisconnected) })
            harmony.Patch(AccessTools.DeclaredMethod(type, name),
                postfix: new HarmonyMethod(typeof(PvpCharacterSelect), nameof(LobbyChanged)));
        Prefix(harmony, AccessTools.DeclaredMethod(typeof(NSubmenuStack), nameof(NSubmenuStack.Push)), nameof(PushPrefix));
        Prefix(harmony, AccessTools.DeclaredMethod(type, nameof(NCharacterSelectScreen.LocalPlayerDisconnected)),
            nameof(LocalDisconnectedPrefix));
    }

    // A Quick PvP draft or duel reports a lost opponent itself (a decided duel keeps its result on
    // screen): the native lobby must not close under it and add its own error popup on top. The
    // screen closes with the duel (OnlineClosed).
    private static bool LocalDisconnectedPrefix(NCharacterSelectScreen __instance)
    {
        if (!Owns(__instance) || !current!.embarking || current.blitz)
            return true;
        GD.Print("[PvP Test] Lobby connection closed during the online duel; the duel reports it");
        return false;
    }

    private static void Prefix(Harmony harmony, System.Reflection.MethodBase method, string name) =>
        harmony.Patch(method, prefix: new HarmonyMethod(typeof(PvpCharacterSelect), name));

    private static PvpCharacterSelect Ensure(NMainMenu menu)
    {
        if (Current is null)
        {
            var native = ScreenScene(menu.SubmenuStack).Instantiate<NCharacterSelectScreen>(PackedScene.GenEditState.Disabled);
            native.Name = "PvpCharacterSelect";
            native.Visible = false;
            // Registered before _Ready so the button patches see it.
            current = new PvpCharacterSelect(native);
            menu.SubmenuStack.AddChild(native);
        }
        return current!;
    }

    internal static async void Open(NMainMenu menu, bool blitz = false)
    {
        var self = Ensure(menu);
        self.blitz = blitz;
        // Host a two-player lobby when online play is possible; otherwise (and if hosting
        // fails) a singleplayer lobby keeps the native screen working for practice.
        if (!await self.TryHost())
        {
            if (blitz)
            {
                ShowDraftError(menu, "Blitz PvP needs Steam to host a lobby.");
                return;
            }
            self.screen.InitializeSingleplayer();
        }
        menu.SubmenuStack.Push(self.screen);
        GD.Print($"[PvP Test] {(blitz ? "Blitz PvP" : "Quick PvP")} character select opened ({self.Mode})");
    }

    private async Task<bool> TryHost()
    {
        var fastmp = CommandLineHelper.HasArg("fastmp");
        if (!fastmp && !SteamInitializer.Initialized)
            return false;
        try
        {
            var net = new NetHostGameService(PeerVersionInfo.LocalDefault());
            var error = fastmp ? net.StartENetHost(TestPort.Value, 2) : await net.StartSteamHost(2);
            if (error is { } failed)
            {
                GD.PushWarning($"[PvP Test] Could not host a PvP lobby ({failed}); practice only.");
                return false;
            }
            screen.InitializeMultiplayerAsHost(net, 2);
            // Quick PvP's Join lists friends' lobbies carrying this tag.
            if (net.NetHost is SteamHost { LobbyId: { } lobby })
                PvpJoin.TagLobby(lobby);
            // Before anyone joins: the join response carries it to the friend's PC.
            screen.Lobby.SetSeed($"{(blitz ? BlitzMatch.SeedTag : SeedTag)}-{TestPort.RunSeed ?? $"{(uint)Random.Shared.Next():X8}"}");
            GD.Print($"[PvP Test] Hosting a PvP lobby ({(fastmp ? "ENet {TestPort.Value}" : "Steam")})");
            return true;
        }
        catch (Exception error)
        {
            GD.PushWarning($"[PvP Test] Could not host a PvP lobby: {error.Message}; practice only.");
            return false;
        }
    }

    // A friend's PC joined a lobby: a PvP lobby (seed tag) opens this screen instead of co-op.
    private static bool JoinPrefix(NCharacterSelectScreen __instance, INetGameService gameService, ClientLobbyJoinResponseMessage message)
    {
        if (Owns(__instance) || message.seed?.StartsWith(SeedTag, StringComparison.Ordinal) != true || PvpMenu.Menu is not { } menu)
            return true;
        var self = Ensure(menu);
        self.blitz = BlitzMatch.IsBlitzSeed(message.seed);
        self.screen.InitializeMultiplayerAsClient(gameService, message);
        redirect = (__instance, self.screen);
        GD.Print($"[PvP Test] Joined a {(self.blitz ? "Blitz PvP" : "PvP")} lobby");
        return false;
    }

    private static void PushPrefix(ref NSubmenu screen)
    {
        if (redirect is { } swap && ReferenceEquals(screen, swap.From))
        {
            screen = swap.To;
            redirect = null;
        }
    }

    // The standard screen throws on a seed change; the PvP lobby sets one as host.
    private static bool SeedChangedPrefix(NCharacterSelectScreen __instance) => !Owns(__instance);

    private static void LobbyChanged(NCharacterSelectScreen __instance)
    {
        if (Owns(__instance))
            current!.RefreshRemote();
    }

    // The friend's pick follows the lobby; a join ends practice (Player 2 is the friend now).
    private void RefreshRemote()
    {
        if (Lobby is not { } lobby || !Mode.IsMultiplayer())
            return;
        var localId = lobby.NetService.NetId;
        var remote = lobby.Players.Where(player => player.id != localId).Select(player => (StartRunLobbyPlayer?)player).FirstOrDefault();
        if (remote is { } friend)
        {
            if (second is not null)
            {
                second.OnRemotePlayerDeselected(SecondPlayerId);
                second = null;
            }
            if (friend.character is { } character && remoteCharacter != character)
            {
                remoteCharacter = character;
                versus.Show(RemoteSide, character);
                GD.Print($"[PvP Test] Friend picked {character.Id.Entry}");
            }
        }
        else if (remoteCharacter is not null)
        {
            remoteCharacter = null;
            versus.Clear(RemoteSide);
            GD.Print("[PvP Test] Friend left the lobby");
        }
        UpdateReady();
    }

    // Records the right button before the GUI dispatches the press.
    internal static void NoteInput(InputEvent input)
    {
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right } mouse)
            rightHeld = mouse.Pressed;
    }

    // Every character (and Random) is available without unlocks.
    private static void Unlock(NCharacterSelectButton __instance, ICharacterSelectButtonDelegate del)
    {
        if (Owns(del) && __instance.IsLocked)
            __instance.DebugUnlock();
    }

    private static void UnlockRandom(NCharacterSelectButton __instance, ICharacterSelectButtonDelegate del) =>
        Unlock(__instance, del);

    private static void RandomVisible(NCharacterSelectScreen __instance)
    {
        if (Owns(__instance))
            RandomButton(__instance).Visible = true;
    }

    private static void OpenedPrefix(NCharacterSelectScreen __instance)
    {
        if (!Owns(__instance))
            return;
        // Do not play (and consume) a pending co-op unlock animation here.
        var progress = SaveManager.Instance.Progress;
        current!.pendingUnlock = progress.PendingCharacterUnlock;
        progress.PendingCharacterUnlock = ModelId.none;
        current.first = null;
        current.second = null;
        current.remoteCharacter = null;
        current.embarking = false;
        current.versus.Clear();
    }

    private static void OpenedPostfix(NCharacterSelectScreen __instance)
    {
        if (!Owns(__instance))
            return;
        var self = current!;
        if (self.pendingUnlock is { } unlock)
            SaveManager.Instance.Progress.PendingCharacterUnlock = unlock;
        self.pendingUnlock = null;
        foreach (var button in self.Buttons)
            if (self.wired.Add(button))
                button.Connect(NClickableControl.SignalName.MouseReleased,
                    Callable.From<InputEvent>(input => self.OnMouseReleased(button, input)));
        self.versus.AttachButtonPlate(self.screen.GetNode<Control>("CharSelectButtons/ButtonContainer"));
        self.HideRunOptions();
        // A joining PC finds the host already in the lobby (no PlayerConnected follows).
        self.RefreshRemote();
        self.UpdateReady();
    }

    private void HideRunOptions()
    {
        // Ascension and act choice belong to a Spire run, not a duel.
        screen.GetNode<Control>("%AscensionPanel").Visible = false;
        screen.GetNode<Control>("ActLabel").Visible = false;
        screen.GetNode<Control>("%ActDropdown").Visible = false;
    }

    private void OnMouseReleased(NCharacterSelectButton button, InputEvent input)
    {
        if (embarking || input is not InputEventMouseButton mouse)
            return;
        if (mouse.ButtonIndex == MouseButton.Right)
        {
            if (!RemoteJoined && !IsClient && !blitz)
                Pick(button, PlayerSide.Two);
        }
        // A left click on a button that already has focus (it was Player 2's
        // last pick) does not refocus, so select it here.
        else if (mouse.ButtonIndex == MouseButton.Left && first != button)
            button.Select();
    }

    private static bool SelectCharacterPrefix(NCharacterSelectScreen __instance, NCharacterSelectButton charSelectButton)
    {
        if (!Owns(__instance))
            return true;
        var self = current!;
        if (self.embarking)
            return false;
        if (rightHeld)
        {
            // Focus taken by a right click: undo the local selection it set.
            if (self.first != charSelectButton)
                charSelectButton.Deselect();
            // Right click picks Player 2 only in practice; online the friend picks Player 2.
            if (!self.RemoteJoined && !self.IsClient && !self.blitz)
                self.Pick(charSelectButton, PlayerSide.Two);
        }
        else
            self.Pick(charSelectButton, PlayerSide.One);
        return false;
    }

    // Test entry: the same path as a click.
    internal void Choose(NCharacterSelectButton button, PlayerSide side)
    {
        if (side == PlayerSide.One)
        {
            if (first != button)
                button.Select();
        }
        else
            Pick(button, PlayerSide.Two);
    }

    private void Pick(NCharacterSelectButton button, PlayerSide side)
    {
        // side One = the local pick (native selection), Two = practice Player 2.
        var character = button.Character;
        if (side == PlayerSide.One)
        {
            first = button;
            SelectedButton(screen) = button;
            foreach (var other in Buttons)
                if (other != button)
                    other.Deselect();
            if (Mode.IsMultiplayer())
                Lobby!.SetLocalCharacter(character);
        }
        else
        {
            if (second == button)
                return;
            second?.OnRemotePlayerDeselected(SecondPlayerId);
            second = button;
            button.OnRemotePlayerSelected(SecondPlayerId);
        }
        if (!button.IsRandom)
            SfxCmd.Play(character.CharacterSelectSfx);
        NGame.Instance?.ScreenShake(ShakeStrength.Weak, ShakeDuration.Short, 90f);
        ShowInfo(character, button.IsRandom);
        var shown = side == PlayerSide.One ? LocalSide : PlayerSide.Two;
        versus.Show(shown, character);
        HideRunOptions();
        UpdateReady();
        GD.Print($"[PvP Test] Player {(int)shown + 1} picked {character.Id.Entry}");
    }

    // The native info panel describes the latest pick.
    private void ShowInfo(CharacterModel character, bool random)
    {
        var panel = InfoPanel(screen);
        infoRest ??= panel.Position;
        infoTween?.Kill();
        panel.Position = infoRest.Value;
        infoTween = screen.CreateTween();
        infoTween.TweenProperty(panel, "position", infoRest.Value, 0.5).SetEase(Tween.EaseType.Out)
            .SetTrans(Tween.TransitionType.Expo).From(infoRest.Value - new Vector2(300f, 0f));
        NameLabel(screen).SetTextAutoSize(new LocString("characters", character.CharacterSelectTitle).GetFormattedText());
        Description(screen).Text = new LocString("characters", character.CharacterSelectDesc).GetFormattedText();
        if (!random)
        {
            HpLabel(screen).SetTextAutoSize($"{character.StartingHp}/{character.StartingHp}");
            GoldLabel(screen).SetTextAutoSize($"{character.StartingGold}");
            var relic = character.StartingRelics[0];
            RelicTitle(screen).Text = relic.Title.GetFormattedText();
            RelicDescription(screen).Text = relic.DynamicDescription.GetFormattedText();
            RelicIcon(screen).Texture = relic.Icon;
            RelicOutline(screen).Texture = relic.IconOutline;
            RelicIcon(screen).SelfModulate = Colors.White;
            RelicOutline(screen).SelfModulate = StsColors.halfTransparentBlack;
        }
        else
        {
            HpLabel(screen).SetTextAutoSize("??/??");
            GoldLabel(screen).SetTextAutoSize("???");
            RelicIcon(screen).SelfModulate = StsColors.transparentBlack;
            RelicOutline(screen).SelfModulate = StsColors.transparentBlack;
            RelicTitle(screen).Text = string.Empty;
            RelicDescription(screen).Text = string.Empty;
        }
    }

    private void UpdateReady()
    {
        var picked = first is not null && (RemoteJoined || IsClient ? remoteCharacter is not null : second is not null);
        if (picked && !embarking)
            Ready.Enable();
        else
            Ready.Disable();
    }

    private static bool EmbarkPrefix(NCharacterSelectScreen __instance)
    {
        if (!Owns(__instance))
            return true;
        var self = current!;
        if (self.blitz && !self.RemoteJoined && !self.IsClient)
            return false;
        if (self.RemoteJoined || self.IsClient)
        {
            // Online: the native ready-up; the lobby begins once both are ready.
            if (!SaveManager.Instance.SeenFtue("accept_tutorials_ftue"))
                SaveManager.Instance.MarkFtueAsComplete("accept_tutorials_ftue");
            return true;
        }
        self.Embark();
        return false;
    }

    // Both PCs: the lobby began (same seed and, Random resolved, the same characters).
    private static bool BeginRunPrefix(NCharacterSelectScreen __instance, string seed, List<ActModel> acts)
    {
        if (!Owns(__instance))
            return true;
        if (current!.blitz)
            current.BeginBlitz(seed, acts);
        else
            current.BeginOnline(seed);
        return false;
    }

    private void BeginBlitz(string seed, List<ActModel> acts)
    {
        if (embarking || Lobby is not { } lobby)
            return;
        embarking = true;
        UpdateReady();
        SetButtonsEnabled(false);
        TaskHelper.RunSafely(BlitzMatch.Begin(screen, lobby, seed, acts, LocalSide));
    }

    private async void BeginOnline(string seed)
    {
        if (embarking || Lobby is not { } lobby || PvpMenu.ArenaHost is not { } host)
            return;
        embarking = true;
        UpdateReady();
        SetButtonsEnabled(false);
        var net = lobby.NetService;
        var localId = net.NetId;
        var mine = lobby.Players.First(player => player.id == localId);
        var theirs = lobby.Players.First(player => player.id != localId);
        var local = LocalSide;
        var one = local == PlayerSide.One ? mine.character : theirs.character;
        var two = local == PlayerSide.One ? theirs.character : mine.character;
        var duelSeed = unchecked((int)StringHelper.GetDeterministicHashCode(seed));
        var name = PlatformUtil.GetPlayerName(net.Platform, theirs.id);
        GD.Print($"[PvP Test] Online duel: {one.Id.Entry} vs {two.Id.Entry}, local P{(int)local + 1}, seed {seed}");
        // The opponent's inputs arrive over the lobby's connection: handlers first, then the
        // messages the lobby buffered since BeginRun are released.
        DuelInputs.Reset();
        var remote = local == PlayerSide.One ? PlayerSide.Two : PlayerSide.One;
        DuelInputs.ReplayLive(remote);
        var peer = new NetDuelPeer(net, local, name);
        // The draft's picks travel before the duel opens: release the lobby's buffered messages now.
        net.SetBufferMessages(false);
        var transition = NGame.Instance?.Transition;
        var fading = false;
        try
        {
            var library = new CardLibrary();
            var drafted = await OnlineDraft(host, library, peer, mine.character, theirs.character, duelSeed, local);
            if (drafted is not { } decks)
            {
                var failure = peer.Failure ?? "The draft could not be completed.";
                GD.Print($"[PvP Test] Online draft ended: {failure}");
                peer.Dispose();
                OnlineClosed(false);
                ShowDraftError(host, failure);
                return;
            }
            SfxCmd.Play(mine.character.CharacterTransitionSfx);
            fading = transition is not null;
            if (transition is not null)
                await transition.FadeOut(0.8f, mine.character.CharacterSelectTransitionPath);
            var arena = ArenaScreen.Open(host, one, two, OnlineClosed, new OnlineDuel(local, peer), duelSeed,
                decks[PlayerSide.One], decks[PlayerSide.Two], library);
            if (arena is null)
            {
                peer.Dispose();
                OnlineClosed(false);
            }
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] Could not start the online duel: {error}");
            peer.Dispose();
            OnlineClosed(false);
        }
        finally
        {
            if (fading)
                await transition!.FadeIn(0.8f);
        }
    }

    /// <summary>
    /// Online draft: this PC drafts its own side; Begin Fight sends the picks and waits for the
    /// opponent's, which are checked against the offers this PC rolls for them. Returns both decks'
    /// drafted cards, or null if the link failed or the picks do not fit.
    /// </summary>
    private static async Task<Dictionary<PlayerSide, IReadOnlyList<string>>?> OnlineDraft(Control host, CardLibrary library,
        NetDuelPeer peer, CharacterModel mine, CharacterModel theirs, int seed, PlayerSide local)
    {
        var remote = local == PlayerSide.One ? PlayerSide.Two : PlayerSide.One;
        var offers = library.DraftOffers(mine, seed, local);
        var tree = host.GetTree();
        // The connection is pumped by the duel once it runs; during the draft, here.
        void Pump()
        {
            peer.Update();
            if (peer.Failure is not null)
                DuelDraftScreen.Current?.Close(null);
        }
        tree.ProcessFrame += Pump;
        try
        {
            var picks = await DuelDraftScreen.Show(host, "Draft", mine, offers, library, async chosen =>
            {
                peer.SendDraft(chosen);
                while (peer.RemoteDraft is null && peer.Failure is null)
                    await host.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                return peer.Failure is null;
            });
            if (picks is null || peer.RemoteDraft is not { } theirPicks)
                return null;
            var mineDeck = DuelDraft.Deck(offers, picks);
            var theirDeck = DuelDraft.Deck(library.DraftOffers(theirs, seed, remote), theirPicks);
            if (mineDeck is null || theirDeck is null)
            {
                GD.PushError("[PvP Test] The opponent's draft does not match this PC's offers.");
                return null;
            }
            return new() { [local] = mineDeck, [remote] = theirDeck };
        }
        finally
        {
            tree.ProcessFrame -= Pump;
        }
    }

    private static void ShowDraftError(Node parent, string message)
    {
        var dialog = new AcceptDialog { Title = "PvP", DialogText = message };
        parent.AddChild(dialog);
        dialog.Confirmed += dialog.QueueFree;
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered();
    }

    // An online duel ended: the lobby is spent (it began a run); leave it.
    private void OnlineClosed(bool toMainMenu)
    {
        embarking = false;
        if (!GodotObject.IsInstanceValid(screen) || PvpMenu.Menu is not { } menu)
            return;
        SetButtonsEnabled(true);
        if (menu.SubmenuStack.Peek() == screen)
            menu.SubmenuStack.Pop();
        if (toMainMenu)
            PvpMenu.ShowModeList(false);
    }

    private async void Embark()
    {
        if (embarking || first is null || second is null || PvpMenu.ArenaHost is not { } host)
            return;
        embarking = true;
        UpdateReady();
        SetButtonsEnabled(false);
        var one = Resolve(first.Character);
        var two = Resolve(second.Character);
        GD.Print($"[PvP Test] Ready: {one.Id.Entry} vs {two.Id.Entry}");
        var transition = NGame.Instance?.Transition;
        var fading = false;
        try
        {
            // Practice: Player 1 drafts, then Player 2, on this PC.
            var seed = Random.Shared.Next();
            var library = new CardLibrary();
            var firstOffers = library.DraftOffers(one, seed, PlayerSide.One);
            var firstPicks = await DuelDraftScreen.Show(host, "Player 1 Draft", one, firstOffers, library);
            var secondOffers = library.DraftOffers(two, seed, PlayerSide.Two);
            var secondPicks = firstPicks is null ? null : await DuelDraftScreen.Show(host, "Player 2 Draft", two, secondOffers, library);
            if (firstPicks is null || secondPicks is null)
            {
                ArenaClosed(false);
                return;
            }
            SfxCmd.Play(one.CharacterTransitionSfx);
            fading = transition is not null;
            if (transition is not null)
                await transition.FadeOut(0.8f, one.CharacterSelectTransitionPath);
            var arena = ArenaScreen.Open(host, one, two, ArenaClosed, seed: seed,
                firstDraft: DuelDraft.Deck(firstOffers, firstPicks), secondDraft: DuelDraft.Deck(secondOffers, secondPicks), cards: library);
            if (arena is null)
                ArenaClosed(false);
        }
        catch (Exception error)
        {
            GD.PushError($"[PvP Test] Could not start the duel: {error}");
            ArenaClosed(false);
        }
        finally
        {
            if (fading)
                await transition!.FadeIn(0.8f);
        }
    }

    private static CharacterModel Resolve(CharacterModel character)
    {
        if (character is not MegaCrit.Sts2.Core.Models.Characters.RandomCharacter)
            return character;
        var pool = ModelDb.AllCharacters.ToArray();
        return pool[Random.Shared.Next(pool.Length)];
    }

    private void SetButtonsEnabled(bool enabled)
    {
        foreach (var button in Buttons)
            button.SetEnabled(enabled);
        BackButton(screen).SetEnabled(enabled);
    }

    // The duel closed: back to this screen, or to the main menu.
    private void ArenaClosed(bool toMainMenu)
    {
        if (!GodotObject.IsInstanceValid(screen))
            return;
        embarking = false;
        SetButtonsEnabled(true);
        UpdateReady();
        if (toMainMenu && PvpMenu.Menu is { } menu)
        {
            if (menu.SubmenuStack.Peek() == screen)
                menu.SubmenuStack.Pop();
            PvpMenu.ShowModeList(false);
        }
    }
}
