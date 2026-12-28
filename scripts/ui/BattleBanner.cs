using Godot;
using static BattleDecoration;

// 保留 Title 的原始文本供主题布局和辅助功能使用，标题和回合共用一张斜切纸签。
public partial class BattleBanner : Control
{
    private Font _display = null!;
    private Texture2D? _sword;
    private string _location = "", _round = "";
    private bool _enemyPhase;

    public static BattleBanner Attach(Label title)
    {
        var banner = new BattleBanner
        {
            Name = "BattleBanner", MouseFilter = MouseFilterEnum.Ignore,
            TextureFilter = TextureFilterEnum.Nearest,
            _sword = BattleGlyph.Create("attack", AcademyStyle.HudIcon)
        };
        title.SelfModulate = Colors.Transparent;
        title.AddChild(banner);
        banner.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        banner._display = new FontVariation
        {
            BaseFont = title.GetThemeFont("font"), VariationEmbolden = .6f,
            VariationTransform = new Transform2D(1, 0, .12f, 1, 0, 0)
        };
        return banner;
    }

    public void SetRound(string location, string round)
    {
        _location = location;
        _round = round;
        float length = _display.GetStringSize(location, fontSize: 25).X + _display.GetStringSize(round, fontSize: 26).X;
        GetParent<Label>().CustomMinimumSize = new(Mathf.Max(300, length + 174), 54);
        QueueRedraw();
    }

    public void SetEnemyPhase(bool enemy)
    {
        _enemyPhase = enemy;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var color = _enemyPhase ? Foe : Ally;
        float fold = Mathf.Max(126, _display.GetStringSize(_location, fontSize: 25).X + 42);
        float digits = _display.GetStringSize(_round, fontSize: 26).X;
        float tip = fold + digits + 130;
        void Print(string text, float x, float y, float w, int size, Color ink) =>
            DrawString(_display, new(x,y), text, HorizontalAlignment.Center, w, size, ink);

        DrawColoredPolygon([new(-24,8),new(tip-24,-2),new(tip-36,7),new(tip,3),
            new(tip-51,52),new(-24,62)], Ink);
        DrawColoredPolygon([new(-24,10),new(fold,4),new(fold-15,50),new(-24,56)], Paper);
        DrawColoredPolygon([new(-24,43),new(fold-11,37),new(fold-15,50),new(-24,56)], new Color("e5d2b3"));
        DrawColoredPolygon([new(fold+5,4),new(fold+12,4),new(fold-3,50),new(fold-10,50)], color);
        Print(_location, -10, 37, fold-6, 25, Ink);
        Print("第", fold+13, 33, 24, 18, Paper);
        Print(_round, fold+38, 34, digits+2, 26, color);
        Print("回合", fold+44+digits, 33, 44, 18, Paper);

        DrawColoredPolygon([new(4,56),new(194,52),new(172,76),new(196,69),
            new(158,97),new(-12,100)], Ink);
        DrawColoredPolygon([new(8,57),new(177,54),new(163,92),new(-4,95)], color);
        DrawColoredPolygon([new(-3,92),new(166,85),new(163,92),new(-4,95)], new Color(Ink,.15f));
        DrawColoredPolygon([new(-1,57),new(4,57),new(-8,95),new(-13,95)], color);
        DrawColoredPolygon([new(166,84),new(199,58),new(187,76)], color);
        if (_sword != null) DrawTexture(_sword, new(19,63), Ink);
        Print(_enemyPhase ? "敌方回合" : "我方回合", 44, 83, 110, 21, Ink);
    }
}
