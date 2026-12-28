using Godot;
using System;
using System.Collections.Generic;

/// <summary>图文分支图。节点只负责浏览，确认按钮才会改动战斗与牌序。</summary>
public partial class ReliefTreeDialog : AcceptDialog
{
    private readonly ReliefMap _map = new() { Name = "ReliefMap", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly ReliefReview _review = new() { Name = "ReliefNodeDetail" };
    private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly VBoxContainer _side = new() { Name="ReviewPanel" };
    private Button _compare = null!, _developer = null!;
    private OptionButton _endings = null!;
    private Label _title = null!, _summary = null!, _zoom = null!;
    private Action<int>? _restore;
    private IReadOnlyList<ReliefMoment> _recorded = [];
    private int _current;
    private int _titleClicks;
    private ulong _lastTitleClick;
    private Action<int>? _restoreRecorded;
    private Func<(IReadOnlyList<ReliefMoment> Nodes, Action<int> Restore)>? _testGraph;

    internal void SetArt(ReliefArt art) => _map.Art = _review.Art = art;

    private static HBoxContainer Bar(Container parent, int gap=12)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation",gap);
        parent.AddChild(row);
        return row;
    }

    private static Label Caption(Container row, string text, int size, Color color, bool stretch=false)
    {
        var label = PeripheralLayout.Label(text,size,color);
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.MaxLinesVisible = 1;
        if (stretch)
        {
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        }
        row.AddChild(label);
        return label;
    }

    private static Button Tool(Container row,string name,string text, Action clicked)
    {
        var b = new Button { Text = text, Name = name, CustomMinimumSize = new Vector2(46,41) };
        AcademyStyle.Button(b,hud:true);
        b.Pressed += clicked;
        row.AddChild(b);
        return b;
    }

    public override void _Ready()
    {
        Title = "换防 · 战局树";
        Exclusive = true;
        Borderless = true;
        MinSize = new Vector2I(760,460);
        OkButtonText = "回到所选节点";
        GetOkButton().Name = "RestoreReliefNode";
        GetOkButton().Disabled = true;
        AddCancelButton("返回战斗").Name = "CancelReliefRestore";
        AcademyStyle.Dialog(this);

        var column = new VBoxContainer { Name = "ReliefBranches" };
        column.AddThemeConstantOverride("separation",16);
        AddChild(column);
        var top = Bar(column);
        top.AddChild(AcademyArt.Emblem("compass",38));
        var heading = Caption(top,"战局树",32,AcademyStyle.Paper);
        heading.Name = "ReliefTreeHeading";
        heading.MouseFilter = Control.MouseFilterEnum.Stop;
        heading.GuiInput += e =>
        {
            if (_developer.Visible || e is not InputEventMouseButton { Pressed:true, ButtonIndex:MouseButton.Left }) return;
            ulong now = Time.GetTicksMsec();
            if (now - _lastTitleClick > 900) _titleClicks = 0;
            _lastTitleClick = now;
            if (++_titleClicks == 5) _developer.Show();
            heading.AcceptEvent();
        };
        _summary = Caption(top,"",20,AcademyStyle.Muted,true);
        _developer = Tool(top,"ReliefDeveloper","开发者模式",ToggleDeveloper);
        _developer.ToggleMode = true;
        _developer.TooltipText = "显示全部剧情分支及结局测试节点";
        _developer.Hide();
        Tool(top,"ZoomOut","－",()=> _map.ScaleAt(_map.Size*.5f,-1));
        _zoom = Caption(top,"100%",19,AcademyStyle.Paper);
        _zoom.CustomMinimumSize = new(56,0);
        _zoom.HorizontalAlignment = HorizontalAlignment.Center;
        Tool(top,"ZoomIn","＋",()=> _map.ScaleAt(_map.Size*.5f,1));
        Tool(top,"AllRoutes","全图",_map.FitAll).TooltipText = "显示全部分支　Home";
        Tool(top,"LocateCurrent","定位当前",_map.LocateCurrent).TooltipText = "返回正在进行的节点　End";

        var body = Bar(column,18);
        body.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        var chart = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        chart.AddThemeConstantOverride("separation",10);
        body.AddChild(chart);
        chart.AddChild(_map);
        var key = Bar(chart,16);
        Caption(key,"→ 当前路线",18,AcademyStyle.Mint);
        Caption(key,"→ 预览路线",18,AcademyStyle.Gold);
        Caption(key,"滚轮缩放　拖动画布　单击预览　双击居中",18,AcademyStyle.Muted,true)
            .HorizontalAlignment = HorizontalAlignment.Right;

        body.AddChild(_side);
        _side.AddThemeConstantOverride("separation",12);
        _endings = new OptionButton { Name = "ReliefDeveloperEndings", FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, CustomMinimumSize = new(0,41) };
        AcademyStyle.Button(_endings,hud:true);
        _endings.ItemSelected += item => _map.LocateNode(_endings.GetItemId((int)item));
        _side.AddChild(_endings);
        _endings.Hide();
        var reviewBar = Bar(_side);
        _title = Caption(reviewBar,"",23,AcademyStyle.Paper,true);
        _compare = Tool(reviewBar,"BeforeAction","查看行动前",Compare);
        _compare.ToggleMode = true;
        _side.AddChild(_scroll);
        _scroll.AddChild(_review);
        _map.Selected += Preview;
        _map.ZoomChanged += z => _zoom.Text = $"{Mathf.RoundToInt(z*100)}%";
        SizeChanged += SizePanel;
        Confirmed += RestoreSelected;
        Canceled += () => _restore = null;
    }

    private void SizePanel()
    {
        _side.CustomMinimumSize = new(Mathf.Clamp(Size.X*.25f,310,492),0);
    }

    internal void OpenTree(IReadOnlyList<ReliefMoment> nodes, int current, Action<int> restore,
        Func<(IReadOnlyList<ReliefMoment> Nodes, Action<int> Restore)> testGraph)
    {
        _recorded = nodes;
        _titleClicks = 0;
        _current = current;
        _restoreRecorded = restore;
        _testGraph = testGraph;
        BindResults();
        PopupCenteredRatio(.95f);
        SizePanel();
        Callable.From(() =>
        {
            if (!Visible) return;
            _map.OpenAtCurrent();
            if (_developer.ButtonPressed) _map.FitAll();
        }).CallDeferred();
    }

    private void BindResults()
    {
        bool testing = _developer.ButtonPressed;
        var (nodes, restore) = testing ? _testGraph!.Invoke() : (_recorded, _restoreRecorded!);
        _restore = restore;
        _map.Bind(nodes, _current);
        _developer.Text = testing ? "返回实战图" : "开发者模式";
        _summary.Text = testing ? "开发测试　·　全部剧情分支" :
            $"第一章 · 换防　 /　 {nodes.Count} 幕　 {_map.Routes} 条路线";
        _endings.Visible = testing;
        _endings.Clear();
        if (!testing) return;
        _endings.AddItem("定位结局");
        _endings.SetItemDisabled(0,true);
        _endings.Select(0);
        for (int index = _recorded.Count; index < nodes.Count; index++)
        {
            var node = nodes[index];
            if (node.Outcome == BattleOutcome.Playing || node.Act < 3 && node.Outcome == BattleOutcome.PlayerVictory) continue;
            _endings.AddItem(node.Title,index);
        }
    }

    private void ToggleDeveloper()
    {
        BindResults();
        _map.OpenAtCurrent();
        if (_developer.ButtonPressed) _map.FitAll();
    }

    private void Preview(int index)
    {
        GetOkButton().Disabled = index == _map.CurrentIndex;
        _compare.SetPressedNoSignal(false);
        _compare.Disabled = _map.Moments[index].Parent < 0;
        _scroll.ScrollVertical = 0;
        Compare();
    }

    private void Compare()
    {
        var node = _map.Moments[_map.SelectedIndex];
        bool before = _compare.ButtonPressed && node.Parent >= 0;
        bool current = _map.SelectedIndex == _map.CurrentIndex;
        var frame = before ? _map.Moments[node.Parent] : node;
        _title.Text = (frame.IsTest ? "测试 · " : "") + ReliefChapter.ActName(frame.Act) + " · " +
            (before ? "行动前" : node.Parent < 0 ? "起手" : current ? "当前" : "行动后");
        _title.AddThemeColorOverride("font_color",current ? AcademyStyle.Mint : AcademyStyle.Gold);
        _compare.Text = before ? "查看行动后" : "查看行动前";
        _review.ShowFrame(node,node.Parent < 0 ? null : _map.Moments[node.Parent],before);
        // 回溯永远对应正在展示的战况，不要求玩家再去寻找上一个箭头。
        var target = before ? node.Parent : _map.SelectedIndex;
        var ok = GetOkButton();
        ok.Disabled = target == _map.CurrentIndex;
        ok.Text = frame.IsTest ? "载入测试局面" : before ? "回到行动前" : "回到所选节点";
    }

    private void RestoreSelected()
    {
        if (GetOkButton().Disabled || _restore == null) return;
        var restore = _restore;
        _restore = null;
        int index = _map.SelectedIndex;
        restore(_compare.ButtonPressed ? _map.Moments[index].Parent : index);
    }
}
