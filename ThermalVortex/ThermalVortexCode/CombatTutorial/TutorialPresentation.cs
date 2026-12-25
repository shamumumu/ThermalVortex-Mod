using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;

namespace ThermalVortex.ThermalVortexCode.CombatTutorial;

internal enum TutorialChapter
{
    Cards = 0,
    Monsters = 1,
    Fusion = 2,
    Millennium,
    CyberDragon
}

internal static class TutorialText
{
    internal static string Choose(string chinese, string english) =>
        LocManager.Instance?.Language == "zhs" ? chinese : english;

    internal static string Title(TutorialChapter chapter) => chapter switch
    {
        TutorialChapter.Cards => Choose("查看卡牌", "Reading cards"),
        TutorialChapter.Monsters => Choose("怪兽与场地", "Monsters and the field"),
        TutorialChapter.Fusion => Choose("额外牌组", "Extra Deck"),
        TutorialChapter.Millennium => Choose("千年体系", "Millennium"),
        _ => Choose("电子龙体系", "Cyber Dragon")
    };

    internal static string Hint(TutorialChapter chapter) => chapter switch
    {
        TutorialChapter.Cards => Choose("看卡面上的「怪兽」和「生命」。召唤成功后，怪兽会进入场地。",
            "Look for Monster and HP on the card. A successful summon puts the monster on your field."),
        TutorialChapter.Monsters => Choose("敌人的攻击先扣格挡，剩下的由最右边能承伤的怪兽先承担。",
            "After Block, enemy attacks hit the rightmost monster that can take damage first."),
        _ => Choose("融合召唤需要符合条件的素材。", "Fusion Summons require matching materials.")
    };

    internal static string Instructions(TutorialChapter chapter) => chapter switch
    {
        TutorialChapter.Cards => Choose(
            "鼠标移到手牌或场上的怪兽上，左侧会放大这张牌。移开鼠标，左侧预览消失。\n\n在原牌旁可以看到黄字术语的解释，右键可以打开卡牌检视。",
            "Hover over a card in your hand or a monster on your field to enlarge it on the left. The preview disappears when you move the pointer away.\n\nGold terms are explained beside the original card. Right-click the card to inspect it."),
        TutorialChapter.Monsters => Choose(
            "敌人的攻击先经过格挡。剩余伤害由能承伤的怪兽从右往左承担，最后才轮到你的生命。怪兽生命归零时通常会离场。",
            "Block absorbs enemy attack damage first. Eligible monsters take the remaining damage from right to left before it reaches your HP. A monster usually leaves the field when its HP reaches zero."),
        _ => string.Empty
    };
}

internal static class TutorialStyle
{
    internal static readonly Color Window = new("172531");
    internal static readonly Color Inset = new("0e1924");
    internal static readonly Color Border = new("405365");
    internal static readonly Color Accent = new("f2c679");
    internal static readonly Color Bright = new("fff1d5");
    internal static readonly Color Text = new("e3eaf1");
    internal static readonly Color Muted = new("b6c9d7");
    internal static readonly Color Highlight = new("2b3d49");

    internal static Button Button(string text, ButtonGroup group = null)
    {
        var result = new Button
        {
            Text = text,
            ToggleMode = group is not null,
            ButtonGroup = group,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            CustomMinimumSize = new Vector2(0, 39)
        };
        result.AddThemeFontSizeOverride("font_size", 19);
        result.AddThemeColorOverride("font_color", Text);
        result.AddThemeColorOverride("font_hover_color", Bright);
        result.AddThemeColorOverride("font_pressed_color", Accent);
        result.AddThemeColorOverride("font_hover_pressed_color", Accent);
        result.AddThemeColorOverride("font_focus_color", Bright);
        if (group is not null)
        {
            result.AddThemeStyleboxOverride("normal", TabSurface(Colors.Transparent, Border));
            result.AddThemeStyleboxOverride("hover", TabSurface(Highlight, Muted));
            var active = TabSurface(new Color("343637"), Accent);
            result.AddThemeStyleboxOverride("pressed", active);
            result.AddThemeStyleboxOverride("hover_pressed", active);
            result.AddThemeStyleboxOverride("focus", Surface(Colors.Transparent, Accent, 4, 0));
            return result;
        }

        UseGameFont(result);
        result.AddThemeStyleboxOverride("normal", Surface(new Color("233443"), Border, 7, 12));
        result.AddThemeStyleboxOverride("hover", Surface(Highlight, Accent, 7, 12));
        result.AddThemeStyleboxOverride("pressed", Surface(Inset, Accent, 7, 12));
        result.AddThemeStyleboxOverride("focus", Surface(Colors.Transparent, Accent, 7, 0));
        return result;
    }

    private static StyleBoxFlat TabSurface(Color fill, Color rule)
    {
        var style = Surface(fill, rule, 4, 10);
        style.SetBorderWidthAll(0);
        style.BorderWidthBottom = 3;
        return style;
    }

    internal static void UseGameFont(Control control, bool bold = false) =>
        FontControlUtils.ApplyLocaleFontSubstitution(control, bold ? FontType.Bold : FontType.Regular, "font");

    internal static Label Label(string text, int fontSize, Color? tint = null)
    {
        var result = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        result.AddThemeFontSizeOverride("font_size", fontSize);
        result.AddThemeColorOverride("font_color", tint ?? Text);
        return result;
    }

    internal static Label Inline(string text, int fontSize, Color tint)
    {
        var label = Label(text, fontSize, tint);
        UseGameFont(label);
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.VerticalAlignment = VerticalAlignment.Center;
        return label;
    }

    internal static MarginContainer Margin(int horizontal, int vertical)
    {
        var result = new MarginContainer();
        result.AddThemeConstantOverride("margin_left", horizontal);
        result.AddThemeConstantOverride("margin_right", horizontal);
        result.AddThemeConstantOverride("margin_top", vertical);
        result.AddThemeConstantOverride("margin_bottom", vertical);
        return result;
    }

    internal static StyleBoxFlat Surface(Color fill, Color border, int radius, float horizontalPadding)
    {
        var result = new StyleBoxFlat
        {
            BgColor = fill,
            BorderColor = border,
            ContentMarginLeft = horizontalPadding,
            ContentMarginRight = horizontalPadding,
            ContentMarginTop = horizontalPadding * 0.6f,
            ContentMarginBottom = horizontalPadding * 0.6f
        };
        result.SetBorderWidthAll(1);
        result.SetCornerRadiusAll(radius);
        return result;
    }
}
