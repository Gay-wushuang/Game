using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using static ReliefArt;

/// <summary>结算占据敌方分镜，仍能在右侧打开手册与战局树。</summary>
public partial class ReliefResult : Control
{
    private readonly Button _action = new() { Name = "ReliefResultAction" };
    private readonly Label _summary = new()
    {
        Name = "ReliefResultSummary", MouseFilter = MouseFilterEnum.Ignore,
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        VerticalAlignment = VerticalAlignment.Center
    };
    private Action? _onAction;
    internal void SetBusy(bool busy) => _action.Disabled = busy;
    private ReliefArt? _art;
    private int _act;
    private Texture2D? _emblem;
    private string _heading = "", _title = "";
    private (HeroDefinition Hero, bool Alive)[] _cast = [];
    private string[] _ids = [];
    private bool _final;
    private Color _tone;

    public override void _Ready()
    {
        Hide();
        AnchorLeft = .20f;
        AnchorRight = .80f;
        AnchorTop = .085f;
        AnchorBottom = .383f;
        TextureFilter = TextureFilterEnum.Nearest;
        MouseFilter = MouseFilterEnum.Stop;
        AddChild(_summary);
        _summary.AnchorLeft = .034f;
        _summary.AnchorRight = .471f;
        _summary.AnchorTop = .366f;
        _summary.AnchorBottom = .692f;
        _summary.AddThemeColorOverride("font_color", new Color("e2ebf6"));
        _summary.AddThemeFontSizeOverride("font_size", 22);
        _summary.AddThemeConstantOverride("line_spacing", 4);

        AddChild(_action);
        _action.AnchorLeft = .031f;
        _action.AnchorRight = .255f;
        _action.AnchorTop = .746f;
        _action.AnchorBottom = .925f;
        AcademyStyle.Button(_action, primary: true);
        _action.Pressed += () => _onAction?.Invoke();
        Resized += QueueRedraw;
    }

    internal void ShowResult(ReliefArt art, int act, bool final, bool won, string heading, string title, string summary,
        IEnumerable<(HeroDefinition Hero, bool Alive)> cast, string action, Action onAction)
    {
        _final = final;
        _tone = !won ? Red : final ? Gold : Teal;
        _emblem = AcademyArt.Icon(!won ? "defeat" : final ? "victory" : "story");
        _heading = heading;
        _title = title;
        _summary.Text = summary;
        _cast = cast.ToArray();
        _ids = _cast.Select(entry => entry.Hero.id.ToString()).ToArray();
        _art = art;
        _act = act;
        _action.Text = action;
        _onAction = onAction;
        Show();
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_art == null || _emblem == null || Size.X <= 0 || Size.Y <= 0) return;
        float w = Size.X, h = Size.Y, x = w * .034f;
        DrawRect(new Rect2(6, 9, w, h), new Color("040916bf"));
        DrawRect(new Rect2(Vector2.Zero, Size).Grow(4), Dark);
        DrawRect(new Rect2(Vector2.Zero, Size), AcademyStyle.Ink);
        DrawRect(new Rect2(0, 0, 7, h), _tone);
        DrawRect(new Rect2(x, h * .053f, 38, 38), AcademyStyle.Slate);
        DrawTextureRect(_emblem, new Rect2(x + 3, h * .053f + 3, 32, 32), false);
        Text(this, _heading, new Rect2(x + 48, h * .053f, w * .279f, 38), 21, _tone);
        DrawLine(new(w * .351f, h * .113f), new(w * .468f, h * .113f), new Color(_tone, .46f), 2);
        Text(this, _title, new Rect2(x, h * .185f, w * .438f, h * .18f), 43, Cream);
        Text(this, "战局树可回溯", new Rect2(w * .278f, h * .746f, w * .18f, h * .179f), 18, Soft);
        DrawCast(new Rect2(w * .49f, 0, w * .51f, h));
    }

    private void DrawCast(Rect2 r)
    {
        if (_cast.Length == 0) return;
        var art = _art!;
        art.Background(this, r, new Color("99a3be"), _act);
        art.Strip(this, r, _ids);
        float width = r.Size.X / _cast.Length, height = r.Size.Y;
        // 与战局树使用同一裁切斜率，阵亡阴影止于对应人物的分镜边界。
        float cut = Mathf.Min(height * .15f, width * .22f) / 2;
        for (int i = 0; i < _cast.Length; i++)
        {
            float x = r.Position.X + i * width;
            var (hero, alive) = _cast[i];
            if (!alive)
            {
                float l = i == 0 ? 0 : cut, t = i == _cast.Length - 1 ? 0 : cut;
                DrawColoredPolygon([new(x + l, 0), new(x + width + t, 0),
                    new(x + width - t, height), new(x - l, height)], new Color("081222ae"));
            }
            var mark = alive ? Teal : Red;
            var tab = new Rect2(x + 2, height * .754f, width - 4, height * .246f);
            DrawRect(tab, new Color("091424ed"));
            Text(this, hero.display_name, new Rect2(tab.Position, new Vector2(tab.Size.X, tab.Size.Y * .56f)),
                24, alive ? Cream : Soft, HorizontalAlignment.Center);
            Text(this, !alive ? "阵亡" : _final ? "生还" : "健在",
                new Rect2(x + 2, height * .884f, width - 4, height * .093f), 18, mark, HorizontalAlignment.Center);
            DrawRect(new Rect2(x + 2, height - 4, width - 4, 4), mark);
        }
        DrawLine(r.Position, new Vector2(r.Position.X, height), Cream, 4);
    }
}
