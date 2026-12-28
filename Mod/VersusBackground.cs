using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using StsPvp.Combat;

namespace StsPvp;

// Fighting-game versus backdrop for the PvP character select. A divider
// slanted toward the top right splits the screen; each player's native
// animated character art is clipped to its half and shifted so the
// character sits in the middle of that half. The native single-art
// container (AnimatedBg) stays hidden.
//
// Each half renders its art into its own SubViewport and shows it through a
// textured polygon. (clip_children on the art hid it entirely.)
internal sealed class VersusBackground
{
    internal const float SlantDegrees = 8f;

    // Test tour: show art unclipped and unshifted to measure its placement.
    internal static bool Measure;

    // Where each native art draws its character: horizontal offset from the
    // screen center in screen heights (the art is laid out from the center
    // and scales with height). Measured from rendered captures.
    private static readonly Dictionary<string, float> Focus = new()
    {
        ["IRONCLAD"] = 0.38f,
        ["SILENT"] = 0.45f,
        ["REGENT"] = 0.10f,
        ["NECROBINDER"] = 0.48f,
        ["DEFECT"] = 0.05f,
        ["FOOL"] = 0.29f,
    };

    private readonly Control root = new() { Name = "PvpVersusBg", MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Half[] halves;
    private readonly Control divider = new() { Name = "Divider", MouseFilter = Control.MouseFilterEnum.Ignore };

    internal VersusBackground(NCharacterSelectScreen screen)
    {
        var native = screen.GetNode<Control>("AnimatedBg");
        native.Visible = false;
        screen.AddChild(root);
        screen.MoveChild(root, native.GetIndex() + 1);
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        halves = [new Half(this, PlayerSide.One), new Half(this, PlayerSide.Two)];
        root.AddChild(divider);
        divider.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        divider.Draw += DrawDivider;
        root.Resized += () =>
        {
            foreach (var half in halves)
                half.Layout();
            divider.QueueRedraw();
        };
    }

    // Semi-opaque plate behind the character buttons, drawn over the divider
    // (the native buttons draw above this layer), so the line passes behind them.
    private Panel? plate;
    private Control? buttonRow;

    internal void AttachButtonPlate(Control row)
    {
        if (plate is not null)
            return;
        buttonRow = row;
        plate = new Panel { Name = "ButtonPlate", MouseFilter = Control.MouseFilterEnum.Ignore };
        var style = new StyleBoxFlat
        {
            BgColor = new Color("#0b0812", 0.62f),
            BorderColor = new Color("#efc786", 0.3f),
            ShadowColor = new Color(0, 0, 0, 0.35f),
            ShadowSize = 8
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(10);
        plate.AddThemeStyleboxOverride("panel", style);
        root.AddChild(plate);
        row.ItemRectChanged += FitPlate;
        row.VisibilityChanged += FitPlate;
        root.Resized += FitPlate;
        Callable.From(FitPlate).CallDeferred();
    }

    internal Rect2? PlateRect => plate?.GetGlobalRect();

    private void FitPlate()
    {
        if (plate is null || buttonRow is null || !GodotObject.IsInstanceValid(buttonRow))
            return;
        Rect2? bounds = null;
        foreach (var child in buttonRow.GetChildren().OfType<Control>())
            if (child.Visible)
                bounds = bounds is { } union ? union.Merge(child.GetGlobalRect()) : child.GetGlobalRect();
        if (bounds is not { } area)
            return;
        // Room for the hover scale (1.1) and the selection outline.
        var padding = new Vector2(14, 10);
        var inverse = root.GetGlobalTransform().AffineInverse();
        plate.Position = inverse * (area.Position - padding);
        plate.Size = area.Size + padding * 2;
    }

    internal Control Root => root;
    internal string? ArtId(PlayerSide side) => halves[(int)side].Id;

    internal void Show(PlayerSide side, CharacterModel character) => halves[(int)side].Show(character);

    internal void Clear()
    {
        foreach (var half in halves)
            half.Clear();
    }

    internal void Clear(PlayerSide side) => halves[(int)side].Clear();

    // Divider x at height y: through the screen center, leaning right toward the top.
    private float DividerX(float y)
    {
        var size = root.Size;
        return size.X * 0.5f + (size.Y * 0.5f - y) * Mathf.Tan(Mathf.DegToRad(SlantDegrees));
    }

    private Vector2[] Region(PlayerSide side)
    {
        var size = root.Size;
        if (Measure)
            return [Vector2.Zero, new Vector2(size.X, 0), size, new Vector2(0, size.Y)];
        var top = new Vector2(DividerX(0), 0);
        var bottom = new Vector2(DividerX(size.Y), size.Y);
        return side == PlayerSide.One
            ? [Vector2.Zero, top, bottom, new Vector2(0, size.Y)]
            : [top, new Vector2(size.X, 0), size, bottom];
    }

    private void DrawDivider()
    {
        if (Measure)
            return;
        var size = root.Size;
        var top = new Vector2(DividerX(-8), -8);
        var bottom = new Vector2(DividerX(size.Y + 8), size.Y + 8);
        var scale = size.Y / 1080f;
        // Dark shadow, warm glow, bright core.
        divider.DrawLine(top, bottom, new Color(0, 0, 0, 0.55f), 22f * scale, true);
        divider.DrawLine(top, bottom, new Color("#efc786", 0.35f), 12f * scale, true);
        divider.DrawLine(top, bottom, new Color("#fff1d0"), 4f * scale, true);
    }

    private sealed class Half
    {
        private readonly VersusBackground owner;
        private readonly PlayerSide side;
        private readonly SubViewport stage = new()
        {
            TransparentBg = true,
            Disable3D = true,
            GuiDisableInput = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        private readonly Control shift = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
        private readonly Polygon2D view = new() { Antialiased = true };
        private Control? art;

        internal Half(VersusBackground versus, PlayerSide player)
        {
            owner = versus;
            side = player;
            var name = player == PlayerSide.One ? "PlayerOne" : "PlayerTwo";
            stage.Name = name + "Stage";
            view.Name = name + "Art";
            owner.root.AddChild(stage);
            stage.AddChild(shift);
            shift.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            owner.root.AddChild(view);
            view.Texture = stage.GetTexture();
        }

        internal string? Id { get; private set; }

        internal void Show(CharacterModel character)
        {
            if (Id == character.Id.Entry && art is not null)
                return;
            Clear();
            art = PreloadManager.Cache.GetScene(character.CharacterSelectBg).Instantiate<Control>(PackedScene.GenEditState.Disabled);
            art.Name = character.Id.Entry + "_bg";
            shift.AddChild(art);
            Id = character.Id.Entry;
            Layout();
        }

        internal void Clear()
        {
            if (art is not null && GodotObject.IsInstanceValid(art))
            {
                shift.RemoveChild(art);
                art.QueueFree();
            }
            art = null;
            Id = null;
        }

        internal void Layout()
        {
            var size = owner.root.Size;
            if (size.X < 1 || size.Y < 1)
                return;
            stage.Size = new Vector2I(Mathf.CeilToInt(size.X), Mathf.CeilToInt(size.Y));
            // Move the character from its native spot to the middle of this half.
            var focus = Id is not null && Focus.TryGetValue(Id, out var value) ? value : 0f;
            var target = side == PlayerSide.One ? size.X * 0.25f : size.X * 0.75f;
            var offset = Measure ? 0 : target - (size.X * 0.5f + focus * size.Y);
            shift.OffsetLeft = offset;
            shift.OffsetRight = offset;
            var region = owner.Region(side);
            var texel = new Vector2(stage.Size.X / size.X, stage.Size.Y / size.Y);
            view.Polygon = region;
            view.UV = region.Select(point => point * texel).ToArray();
            owner.divider.Visible = !Measure;
        }
    }
}
