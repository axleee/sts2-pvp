using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Transport.Steam;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Platform.Steam;
using MegaCrit.Sts2.addons.mega_text;
using Steamworks;

namespace StsPvp;

/// <summary>
/// The lobby's invite button. Natively it opens the Steam overlay's invite dialog; the PvP game
/// is not started by Steam, so the overlay may not draw over it. In a PvP lobby the button opens
/// the game's own popup frame listing online Steam friends (native friend buttons, scrolling);
/// a click sends a normal Steam lobby invite.
/// </summary>
internal static class PvpInvite
{
    private const ulong GameId = 2868840;
    internal const string NodeName = "PvpInvite";
    private static NGenericPopup? open;

    internal static void Install(Harmony harmony) => harmony.Patch(
        AccessTools.DeclaredMethod(typeof(PlatformUtil), nameof(PlatformUtil.TryOpenInviteDialog)),
        prefix: new HarmonyMethod(typeof(PvpInvite), nameof(OpenFriendList)));

    internal static NGenericPopup? Open => open is not null && GodotObject.IsInstanceValid(open) && open.IsInsideTree() ? open : null;

    private static bool OpenFriendList(INetGameService netService, ref bool __result)
    {
        if (PvpCharacterSelect.Current is not { IsHosting: true } || !SteamInitializer.Initialized ||
            netService is not INetHostGameService { NetHost: SteamHost { LobbyId: { } lobby } })
            return true;
        __result = Show(Friends(), friend =>
        {
            var sent = SteamMatchmaking.InviteUserToLobby(lobby, new CSteamID(friend));
            GD.Print($"[PvP Test] Lobby invite to a friend: {(sent ? "sent" : "failed")}");
            return sent;
        }) is not null;
        return false;
    }

    /// <summary>Opens the invite popup for <paramref name="friends"/>; <paramref name="invite"/> sends one invite.</summary>
    internal static NGenericPopup? Show(IReadOnlyList<(ulong Id, string Name, bool Playing)> friends, Func<ulong, bool> invite)
    {
        if (Open is { } already || NModalContainer.Instance is not { } modals || NGenericPopup.Create() is not { } popup)
            return Open;
        popup.Name = NodeName;
        // The native buttons set themselves up in _Ready: configure once the popup is in the tree.
        popup.Ready += () => Fill(popup, friends, invite);
        modals.Add(popup);
        open = popup;
        return popup;
    }

    private static void Fill(NGenericPopup popup, IReadOnlyList<(ulong Id, string Name, bool Playing)> friends, Func<ulong, bool> invite)
    {
        var frame = popup.GetNode<NVerticalPopup>("VerticalPopup");
        frame.SetText("Invite a Friend", friends.Count == 0
            ? "[center]No Steam friends are online.[/center]"
            : "");
        frame.HideNoButton();
        frame.YesButton.IsYes = true;
        frame.YesButton.SetText("Done");
        frame.YesButton.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => Close()));

        // The list takes the description's place in the frame and scrolls past four friends.
        var body = frame.GetNode<Control>("Description");
        var scroll = new ScrollContainer
        {
            Name = "FriendScroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.ShowNever,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        var list = new VBoxContainer { Name = "Friends", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(list);
        frame.AddChild(scroll);
        scroll.AnchorLeft = body.AnchorLeft;
        scroll.AnchorTop = body.AnchorTop;
        scroll.AnchorRight = body.AnchorRight;
        scroll.AnchorBottom = body.AnchorBottom;
        scroll.OffsetLeft = body.OffsetLeft;
        scroll.OffsetTop = body.OffsetTop - 10;
        scroll.OffsetRight = body.OffsetRight;
        scroll.OffsetBottom = body.OffsetBottom + 30;
        body.Visible = friends.Count == 0;

        foreach (var (id, name, playing) in friends)
        {
            var button = NJoinFriendButton.Create(id);
            button.Name = $"Friend{list.GetChildCount()}";
            button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
            var text = button.GetNode<MegaRichTextLabel>("%Text");
            void Label(string state) => text.Text = $"[center]{name}" +
                (state.Length > 0 ? $"\n[color=#efc786]{state}[/color]" : playing ? "\n[color=#9fd18b]In Slay the Spire 2[/color]" : "") +
                "[/center]";
            // The button's own _Ready writes the platform name; this replaces it after that.
            button.Ready += () => Label("");
            list.AddChild(button);
            button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ =>
                Label(invite(id) ? "Invited" : "Could not invite")));
        }
    }

    /// <summary>Closes the popup; false if none was open.</summary>
    internal static bool Close()
    {
        if (Open is not { } popup)
            return false;
        NModalContainer.Instance?.ClearIfOpen(popup);
        open = null;
        return true;
    }

    // Online friends, those in Slay the Spire 2 first, then by name.
    private static List<(ulong Id, string Name, bool Playing)> Friends()
    {
        var result = new List<(ulong, string, bool)>();
        var count = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
        for (var index = 0; index < count; index++)
        {
            var id = SteamFriends.GetFriendByIndex(index, EFriendFlags.k_EFriendFlagImmediate);
            if (SteamFriends.GetFriendPersonaState(id) == EPersonaState.k_EPersonaStateOffline)
                continue;
            var playing = SteamFriends.GetFriendGamePlayed(id, out var game) && game.m_gameID.m_GameID == GameId;
            result.Add((id.m_SteamID, SteamFriends.GetFriendPersonaName(id), playing));
        }
        return result.OrderByDescending(friend => friend.Item3).ThenBy(friend => friend.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
