using Godot;

public partial class ChallengeUi : Control
{
    private VBoxContainer _details = null!;
    private Button _start = null!;
    private ChallengeDefinition _selected = ChallengeRun.Definitions[0];
    private readonly Button[] _choices = new Button[ChallengeRun.Definitions.Count];

    public override void _Ready()
    {
        var shell = PeripheralLayout.Build(this, "学院挑战", "完成规则各异的考核，打破个人纪录并取得奖牌。", "challenge", "archive");
        var body = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 24);
        shell.AddChild(body);

        var list = new VBoxContainer { CustomMinimumSize = new Vector2(418, 0) };
        list.AddThemeConstantOverride("separation", 16);
        body.AddChild(list);
        for (var i = 0; i < ChallengeRun.Definitions.Count; i++)
        {
            var challenge = ChallengeRun.Definitions[i];
            var medal = ChallengeRun.RecordFor(challenge.Id)?.Medal ?? 0;
            var button = PeripheralLayout.Button($"Challenge{i + 1}", $"{challenge.Name}\n{ChallengeRun.MedalName(medal)}", () => Select(challenge));
            button.ToggleMode = true;
            button.Alignment = HorizontalAlignment.Left;
            button.CustomMinimumSize = new Vector2(0, 100);
            list.AddChild(button);
            button.Owner = this;
            button.UniqueNameInOwner = true;
            _choices[i] = button;
        }

        var detailPanel = PeripheralLayout.Panel(body);
        detailPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        detailPanel.AddChild(scroll);
        _details = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _details.AddThemeConstantOverride("separation", 16);
        scroll.AddChild(_details);

        _start = PeripheralLayout.Button("StartChallenge", "确认卡组", Start, primary: true);
        _start.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        _start.CustomMinimumSize = new Vector2(260, 64);
        shell.AddChild(_start);
        _start.Owner = this;
        _start.UniqueNameInOwner = true;
        Select(_selected);
    }

    private void Select(ChallengeDefinition challenge)
    {
        _selected = challenge;
        for (var i = 0; i < _choices.Length; i++)
            _choices[i].SetPressedNoSignal(ChallengeRun.Definitions[i] == challenge);

        foreach (var child in _details.GetChildren()) { _details.RemoveChild(child); child.QueueFree(); }
        _details.AddChild(PeripheralLayout.Label(challenge.Name, 36, Colors.White));
        _details.AddChild(PeripheralLayout.Label(challenge.Description, 21, new(.83f, .84f, .89f)));
        _details.AddChild(PeripheralLayout.Label(challenge.Rules.Description, 23, new(.99f, .8f, .53f)));
        _details.AddChild(PeripheralLayout.Label(challenge.Tactic, 19, new(.75f, .79f, .86f)));
        EncounterPreview.AddTo(_details, challenge.Opponents);
        _details.AddChild(PeripheralLayout.Label(challenge.MedalGoal, 22, Colors.White));
        _details.AddChild(PeripheralLayout.Label("每项挑战的奖牌首次达成时发放补给。铜牌 8，银牌 12，金牌 18。", 19, new(.75f, .79f, .86f)));
        if (ChallengeRun.RecordFor(challenge.Id) is { } record && record.Attempts > 0)
        {
            var stats = record.BestRounds > 0 ? $"最佳 · {record.BestRounds} 回合 · {record.BestSurvivors} 名英雄存活 · {record.BestSeconds} 秒" : "尚未通关";
            _details.AddChild(PeripheralLayout.Label($"{stats}\n已胜 {record.Wins} / 尝试 {record.Attempts} 次", 20, new(.84f, .88f, .96f)));
        }
    }

    private void Start()
    {
        BattleScenarioSession.Start(ChallengeRun.ScenarioFor(_selected));
        SceneRouter.Instance.GoTo(SceneRouter.Scenes.Prepare);
    }
}
