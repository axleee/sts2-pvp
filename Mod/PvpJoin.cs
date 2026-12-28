using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Multiplayer.Connection;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Platform.Steam;
using MegaCrit.Sts2.addons.mega_text;
using Steamworks;

namespace StsPvp;

/// <summary>
/// Quick PvP's Join: a separate instance of the native "join a friend" screen that lists only
/// Steam friends hosting a PvP lobby (lobby data <see cref="LobbyKey"/>, set by the host).
/// Joining uses the native join flow; a PvP lobby lands in the PvP character select. Without
/// Steam (or with -fastmp) the native screen joins 127.0.0.1 directly, as in co-op.
/// </summary>
internal static class PvpJoin
{
    internal const string LobbyKey = "stspvp";
    internal const string LobbyValue = "pvp";
    private static NJoinFriendScreen? current;
    private static readonly Action<NJoinFriendScreen, IClientConnectionInitializer> JoinGame =
        AccessTools.MethodDelegate<Action<NJoinFriendScreen, IClientConnectionInitializer>>(
            AccessTools.DeclaredMethod(typeof(NJoinFriendScreen), "JoinGame"));

    internal static NJoinFriendScreen? Current => current is not null && GodotObject.IsInstanceValid(current) ? current : null;

    internal static void Install(Harmony harmony) => harmony.Patch(
        AccessTools.DeclaredMethod(typeof(NJoinFriendScreen), "ShowFriends"),
        prefix: new HarmonyMethod(typeof(PvpJoin), nameof(ShowFriendsPrefix)));

    internal static void Open(NMainMenu menu)
    {
        if (Current is null)
        {
            current = NJoinFriendScreen.Create() ?? throw new InvalidOperationException("The join screen is unavailable.");
            current.Name = "PvpJoinScreen";
            current.Visible = false;
            menu.SubmenuStack.AddChild(current);
            current.GetNode<MegaLabel>("TitleLabel").SetTextAutoSize("Join a PvP Lobby");
            current.GetNode<MegaLabel>("%NoFriendsText").SetTextAutoSize("No friends are hosting a PvP lobby.");
        }
        menu.SubmenuStack.Push(current!);
        GD.Print("[PvP Test] PvP join screen opened");
    }

    private static bool ShowFriendsPrefix(NJoinFriendScreen __instance, ref Task __result)
    {
        if (!ReferenceEquals(__instance, Current))
            return true;
        __result = ShowLobbies(__instance);
        return false;
    }

    private static async Task ShowLobbies(NJoinFriendScreen screen)
    {
        var buttons = screen.GetNode<Control>("%ButtonContainer");
        var loading = screen.GetNode<Control>("%LoadingIndicator");
        var none = screen.GetNode<Control>("%NoFriendsText");
        loading.Visible = true;
        none.Visible = false;
        foreach (var child in buttons.GetChildren())
            child.QueueFreeSafely();
        var hosts = SteamInitializer.Initialized ? await PvpHosts(screen) : [];
        if (!GodotObject.IsInstanceValid(screen))
            return;
        foreach (var friend in hosts)
        {
            var button = NJoinFriendButton.Create(friend);
            buttons.AddChildSafely(button);
            var join = SteamClientConnectionInitializer.FromPlayer(friend);
            button.Connect(NClickableControl.SignalName.Released, Callable.From<NButton>(_ => JoinGame(screen, join)));
        }
        GD.Print($"[PvP Test] PvP join screen: {hosts.Count} friend lobbies");
        ActiveScreenContext.Instance.Update();
        loading.Visible = false;
        none.Visible = hosts.Count == 0;
    }

    // Friends in a lobby of this game whose lobby carries the PvP tag. A lobby's data arrives
    // after RequestLobbyData (LobbyDataUpdate_t); wait up to three seconds for all of them.
    private static async Task<List<ulong>> PvpHosts(Node screen)
    {
        var friends = (await PlatformUtil.GetFriendsWithOpenLobbies(PlatformType.Steam)).ToList();
        var lobbies = new Dictionary<ulong, CSteamID>();
        var pending = new HashSet<ulong>();
        using var arrived = Callback<LobbyDataUpdate_t>.Create(data =>
        {
            if (data.m_ulSteamIDLobby == data.m_ulSteamIDMember)
                pending.Remove(data.m_ulSteamIDLobby);
        });
        foreach (var friend in friends)
            if (SteamFriends.GetFriendGamePlayed(new CSteamID(friend), out var game) && game.m_steamIDLobby.IsValid())
            {
                lobbies[friend] = game.m_steamIDLobby;
                if (SteamMatchmaking.RequestLobbyData(game.m_steamIDLobby))
                    pending.Add(game.m_steamIDLobby.m_SteamID);
            }
        var tree = screen.GetTree();
        for (var frame = 0; frame < 180 && pending.Count > 0; frame++)
            await screen.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        return lobbies.Where(entry => SteamMatchmaking.GetLobbyData(entry.Value, LobbyKey) == LobbyValue)
            .Select(entry => entry.Key).ToList();
    }

    /// <summary>Tags a hosted Steam lobby so Quick PvP's Join lists it.</summary>
    internal static void TagLobby(CSteamID lobby)
    {
        var tagged = SteamMatchmaking.SetLobbyData(lobby, LobbyKey, LobbyValue);
        GD.Print($"[PvP Test] PvP lobby tag: {(tagged ? "set" : "failed")}");
    }
}
