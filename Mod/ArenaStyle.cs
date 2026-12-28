using Godot;

namespace StsPvp;

internal static class ArenaStyle
{
    internal static readonly Color Background = new("#14101c");
    internal static readonly Color Panel = new("#221b2d");
    internal static readonly Color Text = new("#f6ebd5");
    internal static readonly Color Muted = new("#c7b8cb");
    internal static readonly Color Gold = new("#efc786");
    internal static readonly Color Ruby = new("#ff9b9e");
    internal static readonly Color Slate = new("#b6c9f9");

    internal static Label Label(string text, int size = 19, Color? color = null)
    {
        var label = new Label { Text = text };
        label.AddThemeColorOverride("font_color", color ?? Text);
        label.AddThemeFontSizeOverride("font_size", size);
        return label;
    }

    internal static Button Button(string text, bool primary = false)
    {
        var button = new Button { Text = text };
        button.CustomMinimumSize = new Vector2(0, 42);
        button.AddThemeFontSizeOverride("font_size", 19);
        button.AddThemeColorOverride("font_color", primary ? Background : Text);
        button.AddThemeColorOverride("font_hover_color", primary ? Background : Gold);
        button.AddThemeColorOverride("font_pressed_color", Text);
        button.AddThemeColorOverride("font_disabled_color", Muted);
        button.AddThemeStyleboxOverride("normal", Box(primary ? Gold : Panel, new Color("#67576e")));
        button.AddThemeStyleboxOverride("hover", Box(primary ? new Color("#ffda99") : new Color("#362842"), Gold));
        button.AddThemeStyleboxOverride("pressed", Box(new Color("#422f4f"), Gold));
        button.AddThemeStyleboxOverride("disabled", Box(new Color("#251f2c"), new Color("#44394e")));
        return button;
    }

    internal static StyleBoxFlat Box(Color background, Color border, int padding = 10)
    {
        var box = new StyleBoxFlat
        {
            BgColor = background,
            BorderColor = border,
            ContentMarginLeft = padding,
            ContentMarginRight = padding,
            ContentMarginTop = padding,
            ContentMarginBottom = padding
        };
        box.SetBorderWidthAll(1);
        box.SetCornerRadiusAll(8);
        return box;
    }

    internal static void Space(BoxContainer container, int pixels = 10) =>
        container.AddThemeConstantOverride("separation", pixels);

    internal static PanelContainer Framed(Control content, Color? border = null, int padding = 12)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Box(Panel, border ?? new Color("#493b54"), padding));
        panel.AddChild(content);
        return panel;
    }

    internal static TextureRect Picture(Texture2D? texture, int size) => new()
    {
        Texture = texture,
        CustomMinimumSize = new Vector2(size, size),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        MouseFilter = Control.MouseFilterEnum.Ignore
    };
}
