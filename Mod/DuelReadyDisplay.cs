using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.addons.mega_text;
using StsPvp.Combat;

namespace StsPvp;

/// <summary>
/// Online readiness on the native End Turn button, as in co-op: once this PC is ready the button
/// darkens and reads "Undo" (while that is possible), and each ready player's character icon (the
/// native vote icon) sits above it, so both PCs see who is waiting.
/// </summary>
internal static class DuelReadyDisplay
{
    private const string IconPrefix = "PvpReady";
    private const string SavedLabel = "pvp_end_turn_label";
    private static readonly Color Dark = new(0.5f, 0.5f, 0.5f);

    /// <summary>
    /// <paramref name="dark"/>: this PC is ready; <paramref name="undo"/>: the label offers undo;
    /// <paramref name="ready"/>: the sides whose icon shows (Player 1 first).
    /// </summary>
    internal static void Apply(NEndTurnButton button, bool dark, bool undo, IReadOnlyList<(PlayerSide Side, CharacterModel Character)> ready,
        bool animate = true)
    {
        if (!GodotObject.IsInstanceValid(button))
            return;
        if (button.GetNodeOrNull<Control>("Visuals") is { } visuals)
            visuals.Modulate = dark ? Dark : Colors.White;
        if (button.GetNodeOrNull<MegaLabel>("Visuals/Label") is { } label)
        {
            if (undo)
            {
                if (!button.HasMeta(SavedLabel))
                    button.SetMeta(SavedLabel, label.Text);
                label.SetTextAutoSize(new LocString("gameplay_ui", "UNDO_END_TURN_BUTTON").GetFormattedText());
            }
            else if (button.HasMeta(SavedLabel))
            {
                label.SetTextAutoSize(button.GetMeta(SavedLabel).AsString());
                button.RemoveMeta(SavedLabel);
            }
        }
        if (button.GetNodeOrNull<Control>("PlayerIconContainer") is not { } container)
            return;
        foreach (var side in new[] { PlayerSide.One, PlayerSide.Two })
        {
            var name = $"{IconPrefix}{(int)side + 1}";
            var icon = container.GetNodeOrNull<TextureRect>(name);
            var wanted = ready.FirstOrDefault(entry => entry.Side == side).Character;
            if (wanted is not null && (icon is null || icon.IsQueuedForDeletion() || icon.HasMeta("leaving")))
                Add(container, name, wanted, side, animate);
            else if (wanted is null && icon is not null && !icon.HasMeta("leaving"))
                Remove(icon, animate);
        }
    }

    internal static bool ShowsIcon(NEndTurnButton button, PlayerSide side) =>
        button.GetNodeOrNull<TextureRect>($"PlayerIconContainer/{IconPrefix}{(int)side + 1}") is { } icon &&
        !icon.HasMeta("leaving") && icon.IsVisibleInTree();

    // The native vote icon (character icon with its outline), animated in as natively.
    private static void Add(Control container, string name, CharacterModel character, PlayerSide side, bool animate)
    {
        if (container.GetNodeOrNull<TextureRect>(name) is { } old)
        {
            container.RemoveChild(old);
            old.QueueFree();
        }
        var icon = SceneHelper.Instantiate<TextureRect>("ui/multiplayer_vote_icon");
        icon.Name = name;
        icon.Texture = character.IconTexture;
        icon.GetNode<TextureRect>("Outline").Texture = character.IconOutlineTexture;
        container.AddChild(icon);
        // Player 1 left of Player 2.
        if (side == PlayerSide.One)
            container.MoveChild(icon, 0);
        if (container is not Container)
            icon.Position = new Vector2((int)side * (icon.Size.X + 4f), icon.Position.Y);
        icon.PivotOffset = icon.Size * 0.5f;
        if (!animate)
            return;
        var tween = icon.CreateTween().SetParallel();
        tween.TweenProperty(icon, "modulate:a", 1f, 0.2).From(0f);
        tween.TweenProperty(icon, "position:y", 0f, 0.3).From(20f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
    }

    private static void Remove(TextureRect icon, bool animate)
    {
        icon.SetMeta("leaving", true);
        if (!animate)
        {
            icon.GetParent()?.RemoveChild(icon);
            icon.QueueFree();
            return;
        }
        var tween = icon.CreateTween().SetParallel();
        tween.TweenProperty(icon, "modulate:a", 0f, 0.1).SetDelay(0.15);
        tween.TweenProperty(icon, "position:y", 20f, 0.25).SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.In);
        tween.Chain().TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(icon))
                icon.QueueFree();
        }));
    }
}
