using Godot;
using System.Linq;

public partial class MapUi : Control
{
    private CampaignSave? _save;
    private StoryStage _stage = StoryRun.Stages[0];
    private VBoxContainer _details = null!;
    private Button _prepare = null!;
    private Button[] _stageButtons = null!;
    private OptionButton _chapterPicker = null!;

    public override void _Ready()
    {
        foreach (var control in GetChildren().OfType<Control>()) control.Hide();
        _save = StoryRun.ActiveSlot > 0 ? StoryRun.ReadSlot(StoryRun.ActiveSlot) : null;
        var title = StoryRun.ActiveSlot > 0 ? $"故事档案 {StoryRun.ActiveSlot} · 已通关 {_save?.ClearedStages.Count ?? 0}/{StoryRun.Stages.Count} · 功勋 {_save?.Merit ?? 0}" : "选择故事档案以保存进度";
        var layout = PeripheralLayout.Build(this, "星轨考核", title, "story", AcademyArt.Chapter(StoryRun.PreviewStage?.ChapterId ?? 1));
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 24);
        layout.AddChild(body);

        var stages = new VBoxContainer { CustomMinimumSize = new Vector2(410, 0) };
        stages.AddThemeConstantOverride("separation", 16);
        body.AddChild(stages);
        stages.AddChild(PeripheralLayout.Label("章节", 26, Colors.White));
        _chapterPicker = new OptionButton { Name = "ChapterPicker", CustomMinimumSize = new Vector2(0, 58) };
        PeripheralLayout.StyleButton(_chapterPicker);
        stages.AddChild(_chapterPicker);
        _chapterPicker.Owner = this;
        _chapterPicker.UniqueNameInOwner = true;
        foreach (var chapter in StoryRun.Chapters)
        {
            var cleared = _save?.ClearedStages.Count(id => id >= chapter.FirstStageId && id <= chapter.LastStageId) ?? 0;
            _chapterPicker.AddItem($"{chapter.Id:D2}  {chapter.Name} · {cleared}/{chapter.LastStageId - chapter.FirstStageId + 1}");
        }
        _chapterPicker.ItemSelected += index => OpenChapter(StoryRun.Chapters[(int)index]);
        _stageButtons = new Button[StoryRun.Stages.Count];
        for (var i = 0; i < StoryRun.Stages.Count; i++)
        {
            var stage = StoryRun.Stages[i];
            var status = _save?.ClearedStages.Contains(stage.Id) == true ? "已通关" :
                StoryRun.IsUnlocked(_save, stage.Id) ? "可挑战" : "未解锁";
            var button = PeripheralLayout.Button($"Stage{stage.Id}", $"{stage.Id:D2}  {stage.Name}\n{status}", () => Preview(stage));
            button.ToggleMode = true;
            button.Alignment = HorizontalAlignment.Left;
            button.CustomMinimumSize = new Vector2(0, 112);
            stages.AddChild(button);
            button.Owner = this;
            button.UniqueNameInOwner = true;
            _stageButtons[i] = button;
        }

        var panel = PeripheralLayout.Panel(body);
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        panel.AddChild(scroll);
        _details = new VBoxContainer();
        _details.AddThemeConstantOverride("separation", 21);
        _details.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(_details);

        _prepare = GetNode<Button>("%PrepareButton");
        _prepare.Reparent(layout, false);
        _prepare.Text = "确认卡组";
        _prepare.CustomMinimumSize = new Vector2(260, 62);
        _prepare.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _prepare.FocusMode = FocusModeEnum.All;
        AcademyStyle.Button(_prepare, primary: true);
        _prepare.Show();
        _prepare.Pressed += Prepare;
        Preview(StoryRun.PreviewStage ?? StoryRun.Stages[0]);
    }

    private void OpenChapter(StoryChapter chapter)
    {
        var stages = StoryRun.Stages.Where(stage => stage.ChapterId == chapter.Id).ToArray();
        var nextStage = stages.FirstOrDefault(stage =>
            StoryRun.IsUnlocked(_save, stage.Id) && _save?.ClearedStages.Contains(stage.Id) != true);
        Preview(nextStage ?? stages[0]);
    }

    private void Preview(StoryStage stage)
    {
        _stage = stage;
        StoryRun.SetPreview(stage.Id);
        var chapter = StoryRun.ChapterFor(stage);
        GetNode<TextureRect>("AcademyBackground").Texture = AcademyArt.Scenery(AcademyArt.Chapter(chapter.Id));
        _chapterPicker.Selected = chapter.Id - 1;
        for (var i = 0; i < _stageButtons.Length; i++)
        {
            _stageButtons[i].Visible = StoryRun.Stages[i].ChapterId == chapter.Id;
            _stageButtons[i].SetPressedNoSignal(StoryRun.Stages[i].Id == stage.Id);
        }

        foreach (var child in _details.GetChildren()) { _details.RemoveChild(child); child.QueueFree(); }
        _details.AddChild(PeripheralLayout.Label(stage.Name, 40, Colors.White));
        _details.AddChild(PeripheralLayout.Label($"{chapter.Name} · {chapter.Synopsis}", 19, new Color(.66f, .70f, .82f)));
        _details.AddChild(PeripheralLayout.Label(stage.Description, 25, new Color(.83f, .84f, .9f)));
        EncounterPreview.AddTo(_details, stage.Enemies);
        if (!string.IsNullOrWhiteSpace(stage.Rules?.Description))
            _details.AddChild(PeripheralLayout.Label(stage.Rules.Description, 22, new Color(.99f, .8f, .53f)));
        _details.AddChild(PeripheralLayout.Label(stage.Recommendation, 21, new Color(.75f, .79f, .86f)));
        var cleared = _save?.ClearedStages.Contains(stage.Id) == true;
        _details.AddChild(PeripheralLayout.Label(cleared ? "首通奖励已领取" : $"首通奖励 · {stage.FirstClearPoints} 功勋", 23, new Color(.94f, .77f, .45f)));
        if (_save?.BestRounds.TryGetValue(stage.Id, out var best) == true)
            _details.AddChild(PeripheralLayout.Label($"最佳通关 · {best} 回合", 21, new Color(.75f, .79f, .86f)));

        var unlocked = StoryRun.IsUnlocked(_save, stage.Id) && StoryRun.ActiveSlot > 0;
        _prepare.Disabled = !unlocked;
        _prepare.Text = unlocked ? "确认卡组" : "尚未解锁";
        _prepare.TooltipText = unlocked ? "进入备战，确认卡组后出发。" : "通关上一关后解锁。";
    }

    private void Prepare()
    {
        if (!StoryRun.SelectStage(_stage.Id)) { SystemNotice.Instance.Show("请先通关前一关"); return; }
        SceneRouter.Instance.GoTo(SceneRouter.Scenes.Prepare);
    }
}
