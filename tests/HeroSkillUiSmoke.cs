using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

public partial class HeroSkillUiSmoke : Node
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private TrainingArena _arena = null!;
    private SubViewport _view = null!;
    private AcceptDialog Dialog => _arena.GetNode<AcceptDialog>("%SkillDialog");
    private Button[] Options => _arena.GetNode<VBoxContainer>("%SkillList").GetChildren().OfType<Button>().ToArray();
    private T Read<T>(string name) => (T)typeof(TrainingArena).GetField(name, Private)!.GetValue(_arena)!;
    private void Write(string name, object value) => typeof(TrainingArena).GetField(name, Private)!.SetValue(_arena, value);
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private static void Press(Button button) => button.EmitSignal(Button.SignalName.Pressed);
    private async Task Hit(Key key)
    {
        _view.PushInput(new InputEventKey { Keycode = key, Pressed = true }, true);
        _view.PushInput(new InputEventKey { Keycode = key, Pressed = false }, true);
        await Frame();
    }
    private UnitSlot Place(int role, int index, bool enemy = false)
    {
        var slot = _arena.GetNode<HBoxContainer>(enemy ? "%EnemyRow" : "%AllyRow").GetChild<UnitSlot>(index);
        var definition = _arena.content.heroes.Single(h => h.character_number == role);
        slot.SetUnit(new HeroCardInstance(definition, enemy ? "ai" : "player").Deploy());
        return slot;
    }

    public override async void _Ready()
    {
        var code = 0;
        try
        {
            StoryRun.StartTraining();
            BattleScenarioSession.Clear();
            _view = new SubViewport { Size = new(1280, 720), GuiEmbedSubwindows = true };
            AddChild(_view);
            _arena = GD.Load<PackedScene>("res://scenes/training_arena.tscn").Instantiate<TrainingArena>();
            _view.AddChild(_arena);
            _view.NotifyMouseEntered();
            await Frame();
            await Run();
            GD.Print("HERO_SKILL_UI_SMOKE_OK");
        }
        catch (Exception error)
        {
            GD.PushError("HERO_SKILL_UI_SMOKE_FAILED " + error);
            code = 1;
        }
        if (IsInstanceValid(_view)) _view.QueueFree();
        await Frame();
        GetTree().Quit(code);
    }

    private async Task Run()
    {
        _arena.GetNode<CheckButton>("%DummyMode").SetPressedNoSignal(false);
        _arena.ResetTraining();
        Write("_playerDeployedThisTurn", true);
        var battle = Read<BattleState>("_battle");
        battle.PlayerDeck.Setup([], "player");
        var priest = Place(4, 0);
        var caster = priest.Unit!;
        var hero = (HeroDefinition)caster.Definition;
        var scout = Place(3, 1);
        var foe = Place(2, 1, true);
        var target = foe.Unit!;
        int attack = target.Attack, hp = target.Hp, ap = Read<int>("_ap");
        var skill = priest.GetNode<Button>("%ContextSkillButton");
        var paid = scout.GetNode<Button>("%ContextSkillButton");
        var end = _arena.GetNode<TurnControl>("%TurnControl");
        _arena.RefreshAll();
        await Hit(Key.Tab);
        Check(skill.Visible && paid.Visible && !skill.Disabled && skill.TooltipText.Contains(hero.SkillName(0))
              && !foe.GetNode<Button>("%ContextSkillButton").Visible, "战况未显示己方技能，或泄露敌方技能");
        await Hit(Key.Tab);
        Check(!skill.Visible, "收起战况后仍保留未选中的技能入口");

        priest.Activate();
        await Hit(Key.Q);
        Check(!Dialog.Visible && foe.DisplayText.Contains(hero.SkillName(0)) && skill.Text.Contains("取消"),
            "先按 Q 时应高亮可选择的敌方，不应弹出空窗口");
        await Hit(Key.Escape);
        Check(foe.DisplayText.Length == 0 && skill.Visible && Read<int>("_allyIndex") == 0, "Esc 应仅取消瞄准，保留施法者");
        Press(skill);
        await Frame();
        Check(Dialog.Visible && Dialog.Size.X <= _view.Size.X && Dialog.Size.Y <= _view.Size.Y && Options.Length == 2 &&
              Options[1].Text.Contains(hero.SkillName(1)) && Options[1].Text.Contains("费") && Options[1].Text.Contains("冷却"),
            "技能列表缺少第二招、费用或冷却，或超出小屏");
        Press(Options[1]);
        await Frame();
        Check(!Dialog.Visible && foe.DisplayText.Contains(hero.SkillName(1)), "鼠标选技后没有进入指定敌人流程");
        foe.Activate();
        await Frame();
        Check(Dialog.Visible && Options.Length == 1 && Options[0].Text.Contains("2 号位") && Options[0].Text.Contains(target.Name)
              && caster.Cooldown == 0 && target.Hp == hp && Read<int>("_ap") == ap, "确认前提前付费、攻击，或目标描述缺失");
        Press(Dialog.GetOkButton());
        await Frame();
        foe.Activate();
        await Frame();
        Check(!Dialog.Visible && target.Hp == hp && !caster.HasAttackedThisTurn && Read<int>("_enemyIndex") == 1,
            "取消技能后单击敌人误触了普攻或技能");

        await Hit(Key.E);
        Check(Dialog.Visible && Options.Single().Text.Contains(hero.SkillName(1)) && Options.Single().Text.Contains(target.Name),
            "按 E 未保留普攻预览目标");
        foe = Place(2, 1, true);
        target = foe.Unit!;
        Press(Options.Single());
        await Frame();
        Check(!Dialog.Visible && target.LinkTurns == 0 && caster.Cooldown == 0 && Read<int>("_ap") == ap,
            "确认时错误地将技能转移给了新上场的单位");

        caster.Cooldown = 2;
        _arena.RefreshAll();
        Check(skill.Disabled && skill.Text.Contains("冷却") && skill.Text.Contains('2'), "没有明确显示冷却回合");
        caster.Cooldown = 0;
        caster.CeasefireTurns = 1;
        _arena.RefreshAll();
        Check(skill.Disabled && skill.Text.Contains("沉默"), "沉默期间仍可使用技能");
        caster.CeasefireTurns = 0;
        battle.RestrictHeroActions("player");
        _arena.RefreshAll();
        await Hit(Key.Q);
        Check(skill.Disabled && skill.Text.Contains("囚笼") && !Dialog.Visible && foe.DisplayText.Length == 0,
            "囚笼期间仍可通过快捷键进入技能选择");
        battle.EndBattlePhase("player");
        Write("_ap", 0);
        _arena.RefreshAll();
        scout.Activate();
        await Hit(Key.Q);
        Check(paid.Disabled && paid.Text.Contains("行动力不足") && !Dialog.Visible, "费用不足时未说明原因或仍能施放");
        await Hit(Key.Escape);
        Check(!end.Suggested && skill.Visible && !skill.Disabled, "仍有免费技能时错误提示结束回合");

        foreach (string key in new[] { "jade_stacks", "jade_turns", "sunburn", "dormant", "weakened", "venom", "private_key" })
            target.RuntimeInts[key] = 2;
        var publicText = BattleReadout.Unit(target, true);
        Check(new[] { "磐石 2 层", "结界 2 回合", "灼烧 2 层", "沉寂 2 回合", "普攻减半 2 回合", "鸩毒 2 层" }.All(publicText.Contains)
              && !publicText.Contains("private_key"), "公开状态遗漏或泄露其他运行时键");
        target.RuntimeInts.Clear();

        priest.Activate();
        await Hit(Key.Q);
        foe.Activate();
        await Frame();
        Check(Dialog.Visible && !Options.Single().Disabled, "零行动力时无法确认免费技能");
        Press(Options.Single());
        for (int i = 0; i < 180 && (Read<bool>("_resolvingAction") || Read<int>("_activePoses") > 0); i++) await Frame();
        Check(target.Attack < attack && !caster.HasAttackedThisTurn && caster.Cooldown == hero.CooldownAt(caster.Star, false)
              && target.Hp == hp && Read<int>("_ap") == 0 && !Dialog.Visible,
            "免费技能未命中指定敌人、误触普攻或没有正确结算冷却");
        Check(end.Suggested, "已无技能、手牌、部署与行动力时应提示结束回合");

        // 同一英雄的两招分别需要敌方单体和全体范围，费用和冷却也不相同。
        _arena.ResetTraining();
        var sun = Place(8, 0);
        var sunHero = (HeroDefinition)sun.Unit!.Definition;
        var venom = Place(6, 1);
        foe = Place(2, 0, true);
        Write("_ap", 0);
        _arena.RefreshAll();
        sun.Activate();
        Press(sun.GetNode<Button>("%ContextSkillButton"));
        await Frame();
        Check(Options.Length == 2 && !Options[0].Disabled && Options[1].Disabled &&
              Options[0].Text.Contains($"冷却 {sunHero.CooldownAt(0, false, 0)} 回合") &&
              Options[1].Text.Contains($"冷却 {sunHero.CooldownAt(0, false, 1)} 回合"),
            "两招的技能费用、冷却或可用性没有单独判断");
        Press(Dialog.GetOkButton());
        await Frame();
        Write("_ap", 2);
        _arena.RefreshAll();
        await Hit(Key.Q);
        Check(foe.DisplayText.Contains(sunHero.SkillName(0)), "日轮初灼应指定敌人");
        await Hit(Key.E);
        Check(Dialog.Visible && Options.Single().Text.Contains(sunHero.SkillName(1)) && foe.DisplayText.Length == 0,
            "切换日轮共焚时仍要求指定敌人");
        // 窗口打开后资源发生改变，确认不能沿用旧状态。
        Write("_ap", 0);
        _arena.RefreshAll();
        Press(Options.Single());
        await Frame();
        Check(Read<int>("_ap") == 0 && sun.Unit!.Cooldown == 0 && !foe.Unit!.RuntimeInts.ContainsKey("sunburn"),
            "确认时未按实际行动力复核费用");
        Write("_ap", 2);
        venom.Unit!.HasAttackedThisTurn = true;
        _arena.RefreshAll();
        venom.Activate();
        await Hit(Key.Q);
        Check(!Dialog.Visible && foe.DisplayText.Length == 0 && venom.GetNode<Button>("%ContextSkillButton").Disabled,
            "已普攻仍能选择消耗普攻的技能");
    }
}
