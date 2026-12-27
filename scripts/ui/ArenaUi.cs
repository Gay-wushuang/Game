using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class ArenaUi : Control
{
    private static readonly Color Gold = new(.93f, .76f, .47f);
    private static readonly Color Muted = new(.69f, .72f, .82f);
    private readonly List<Button> _opponentButtons = [];
    private VBoxContainer _details = null!;
    private Button _enter = null!;
    private ArenaProfile _profile = null!;
    private ArenaOpponent _selected = null!;
    private Dictionary<string, HeroDefinition> _heroes = null!;
    private Dictionary<string, CardDefinition> _cards = null!;

    public override void _Ready()
    {
        _profile = ArenaLadder.Read();
        _heroes = GD.Load<TrainingContent>("res://data/training_content.tres").heroes.ToDictionary(hero => hero.id.ToString());
        _cards = CardCatalog.Load().ToDictionary(card => card.design_code);
        var layout = PeripheralLayout.Build(this, "学院竞技场", "单人积分赛 · 挑战学院队伍，晋升星冠", "arena", "arena");
        layout.AddChild(PeripheralLayout.Label($"当前积分 {_profile.Rating} · {ArenaLadder.Rank(_profile.Rating)}　　最高 {_profile.PeakRating}　　战绩 {_profile.Wins} 胜 {_profile.Losses} 负 {_profile.Draws} 平", 24, Gold));
        var lanes = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        lanes.AddThemeConstantOverride("separation", 22);
        layout.AddChild(lanes);
        var choices = new VBoxContainer { CustomMinimumSize = new(385, 0) };
        choices.AddThemeConstantOverride("separation", 12);
        lanes.AddChild(choices);
        foreach (var opponent in ArenaLadder.Opponents)
        {
            var unlocked = ArenaLadder.IsUnlocked(_profile, opponent);
            var button = PeripheralLayout.Button($"Opponent_{opponent.Id}",
                opponent.Name + (unlocked ? "\n可挑战" : $"\n最高积分达到 {opponent.UnlockAt} 解锁"), () => Select(opponent));
            button.CustomMinimumSize = new Vector2(0, 92);
            button.Alignment = HorizontalAlignment.Left;
            button.ToggleMode = true;
            choices.AddChild(button);
            _opponentButtons.Add(button);
        }

        var panel = PeripheralLayout.Panel(lanes);
        panel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var detailColumn = new VBoxContainer();
        detailColumn.AddThemeConstantOverride("separation", 16);
        panel.AddChild(detailColumn);
        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        detailColumn.AddChild(scroll);
        _details = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _details.AddThemeConstantOverride("separation", 15);
        scroll.AddChild(_details);
        _enter = PeripheralLayout.Button("EnterArena", "确认卡组", StartMatch, primary: true);
        _enter.CustomMinimumSize = new(235, 62);
        _enter.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        detailColumn.AddChild(_enter);
        var summary = _profile.Recent.Count == 0 ? "最近战绩 · 暂无对局" : "最近战绩 · " + string.Join("　",
            _profile.Recent.Take(4).Select(match => $"{match.Opponent} {OutcomeText(match.Outcome)} {match.RatingChange:+0;-0;0}"));
        layout.AddChild(PeripheralLayout.Label(summary, 18, Muted));
        Select(ArenaLadder.Opponents.Last(opponent => ArenaLadder.IsUnlocked(_profile, opponent)));
    }

    private void Select(ArenaOpponent opponent)
    {
        _selected = opponent;
        for (var i = 0; i < _opponentButtons.Count; i++)
            _opponentButtons[i].SetPressedNoSignal(ArenaLadder.Opponents[i] == opponent);
        foreach (var child in _details.GetChildren()) { _details.RemoveChild(child); child.QueueFree(); }
        _details.AddChild(PeripheralLayout.Label(opponent.Name, 38, Colors.White));
        _details.AddChild(PeripheralLayout.Label(opponent.Rules.Description, 22, Muted));
        _details.AddChild(PeripheralLayout.Label(opponent.Tactic, 21, Muted));
        EncounterPreview.AddTeam(_details, opponent.Heroes.Select(id => _heroes[id]), opponent.Rules.EnemyHeroHealthPercent);
        if (opponent.Rules.EnemyHeroHealthPercent != 100)
            _details.AddChild(PeripheralLayout.Label($"本队按基础生命的 {opponent.Rules.EnemyHeroHealthPercent}% 出战。", 20, Muted));
        if (opponent.Heroes.Contains("hero_role_1"))
            _details.AddChild(PeripheralLayout.Label("敌方竞技护甲的减伤上限为 42%。", 20, Muted));
        var deck = string.Join("、", opponent.Rules.EnemyCardCodes.Select(code => _cards.TryGetValue(code, out var card) ? card.display_name : code));
        _details.AddChild(PeripheralLayout.Label("锦囊 · " + deck, 20, Colors.White));
        var top = ArenaLadder.Opponents.Last(candidate => ArenaLadder.IsUnlocked(_profile, candidate));
        var rankInfo = opponent == top ? $"胜利 +{opponent.WinPoints}，连胜额外加分" : "已晋级队伍按陪练分结算";
        _details.AddChild(PeripheralLayout.Label($"{rankInfo}　　失败 −{opponent.LossPoints}　　研发加成停用", 20, Gold));
        _enter.Disabled = !ArenaLadder.IsUnlocked(_profile, opponent);
        _enter.Text = _enter.Disabled ? $"需达到 {opponent.UnlockAt} 积分" : "确认卡组";
    }

    private void StartMatch()
    {
        var current = ArenaLadder.Read();
        if (!ArenaLadder.IsUnlocked(current, _selected)) return;
        BattleScenarioSession.Start(ArenaLadder.Queue(_selected, current));
        SceneRouter.Instance.GoTo(SceneRouter.Scenes.Prepare);
    }

    private static string OutcomeText(BattleOutcome outcome) => outcome == BattleOutcome.PlayerVictory ? "胜" :
        outcome == BattleOutcome.EnemyVictory ? "负" : "平";
}
