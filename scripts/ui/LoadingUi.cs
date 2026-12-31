using Godot;

public partial class LoadingUi : Control
{
    private LoadingRing _ring = null!;
    private Label _progress = null!;
    private string _pending = "";
    private bool _cached = false, _loading = false, _finishing = false;
    private PackedScene? _loaded = null;

    public override void _Ready()
    {
        _ring = GetNode<LoadingRing>("%Ring");
        var background = GetNode<TextureRect>("Bg");
        background.Texture = AcademyArt.Scenery(AcademyArt.Encounter());
        background.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
        background.TextureFilter = TextureFilterEnum.Nearest;
        background.SelfModulate = new Color(.54f, .59f, .71f);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _ring.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var panel = PeripheralLayout.Panel(center, "panel_inner");
        var content = new VBoxContainer { CustomMinimumSize = new Vector2(160, 0) };
        panel.AddChild(content);
        content.AddChild(AcademyArt.Emblem("energy"));
        _progress = PeripheralLayout.Label("加载中　0%", 22, Colors.White);
        _progress.HorizontalAlignment = HorizontalAlignment.Center;
        content.AddChild(_progress);
        _ring.AttachMeter(content);

        var name = ReliefSession.Active ? "第一章 · 换防" : BattleScenarioSession.Current?.Name ?? "训练场";
        var title = PeripheralLayout.Label(name, 34, Colors.White);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        AddChild(title);
        title.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        title.AnchorTop = .69f;
        title.AnchorBottom = .79f;
        _pending = SceneRouter.Instance.ConsumePendingLoad();
        if (string.IsNullOrEmpty(_pending)) return;
        if (ResourceLoader.HasCached(_pending))
        {
            _cached = true;
            _loaded = ResourceLoader.Load(_pending) as PackedScene;
        }
        else
        {
            if (ResourceLoader.LoadThreadedRequest(_pending) != Error.Ok)
            {
                CallDeferred(MethodName.Fail);
                return;
            }
        }
        _loading = true;
    }

    public override void _Process(double delta)
    {
        if (!_loading) return;
        if (_cached)
        {
            Progress(1f);
            if (_loaded != null) Finish(_loaded);
            else Fail();
            return;
        }
        var progress = new Godot.Collections.Array();
        var status = ResourceLoader.LoadThreadedGetStatus(_pending, progress);
        var percent = progress.Count > 0 ? progress[0].AsSingle() : 0f;
        Progress(percent);
        if (status == ResourceLoader.ThreadLoadStatus.Loaded)
        {
            _loaded = ResourceLoader.LoadThreadedGet(_pending) as PackedScene;
            _cached = true;
        }
        else if (status is ResourceLoader.ThreadLoadStatus.Failed or ResourceLoader.ThreadLoadStatus.InvalidResource)
            Fail();
    }

    private void Progress(float value)
    {
        _ring.SetProgress(value);
        _progress.Text = $"加载中　{Mathf.RoundToInt(_ring.Progress * 100)}%";
    }

    private void Finish(PackedScene scene)
    {
        if (_finishing) return;
        _finishing = true;
        var tween = CreateTween();
        tween.TweenInterval(0.4);
        tween.TweenCallback(Callable.From(() => SceneRouter.Instance.DoTransition(scene)));
    }

    private void Fail()
    {
        _loading = false;
        GameSaveManager.Instance.PendingLoadSlot = 0;
        SystemNotice.Instance.Show("战斗场景加载失败，请返回后重试");
        SceneRouter.Instance.Back();
    }
}
