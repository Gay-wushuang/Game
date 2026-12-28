using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

public partial class TrainingArena
{
    // 回溯时同一组对手会反复离场和入场。章内持有资源，避免在释放旧敌人时重新加载。
    private readonly Dictionary<string,MonsterDefinition> _reliefFoes = [];
    private ReliefArt _reliefArt = null!;
    private void SetReliefBackdrop()
    {
        var scenery = _reliefArt.Scenery(_act);
        GetNode<TextureRect>("BackgroundLayer/AcademyBackground").Texture = scenery;
        _stage.SetEnemyLandscape(_reliefArt.EnemyScenery(_act));
    }
    private ReliefTreeDialog _reliefTree = null!;
    private ReliefGuide _guide = null!;
    private CombatSpeech _speech = null!;
    private Button _treeButton = null!, _guideButton = null!, _leaveButton = null!, _returnFromTest = null!;
    private Label _objective = null!, _lesson = null!, _forecast = null!;
    private string _changes = "", _openingStats = "";
    private VBoxContainer _tactics = null!;

    private void BuildReliefHud(Control fx)
    {
        _speech = new CombatSpeech { Name = "CombatSpeech" };
        fx.AddChild(_speech);
        _reliefTree = new ReliefTreeDialog { Name = "ReliefTreeDialog" };
        foreach (var path in _relief!.Monsters.Append(_relief.Scribe))
            _reliefFoes[path] = MonsterDefinition.ForPath(path);
        _reliefArt = new ReliefArt(content.cards, content.heroes.Append(_relief.Courier), _reliefFoes.Values);
        _reliefTree.SetArt(_reliefArt);
        _guide = new ReliefGuide { Name = "ReliefGuide" };
        _guide.HintsChanged += _ =>
        {
            RefreshReliefHud();
            RefreshBattleInfo();
        };
        AddChild(_reliefTree);
        AddChild(_guide);
        var overlay = new Control { Name = "ReliefHud", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        BuildReliefOpening(overlay);
        BuildReliefProps(overlay);
        VBoxContainer Column(string name, float anchor, float x, float y, float width)
        {
            var box = new VBoxContainer { Name = name, MouseFilter = MouseFilterEnum.Ignore };
            overlay.AddChild(box);
            box.AnchorLeft = box.AnchorRight = anchor;
            box.OffsetLeft = x;
            box.OffsetRight = x + width;
            box.OffsetTop = box.OffsetBottom = y;
            box.AddThemeConstantOverride("separation", 5);
            return box;
        }
        var buttons = Column("ReliefTools", 1, -187, 136, 167);
        _tactics = Column("ReliefTactics", 0, 224, 104, 358);
        _chapterResult = new ReliefResult { Name="ReliefResult" };
        overlay.AddChild(_chapterResult);
        Button Tool(string name, string title, Action onClick)
        {
            var b = new Button { Name = name, Text = title, FocusMode = FocusModeEnum.None, CustomMinimumSize = new(0,43) };
            AcademyStyle.Button(b, compact:true, hud:true, accent:AcademyStyle.Mint);
            b.Pressed += onClick;
            buttons.AddChild(b);
            return b;
        }
        _treeButton = Tool("ReliefTreeButton", "战局树", ShowReliefTree);
        _guideButton = Tool("ReliefGuideButton", "战术手册", () => _guide.OpenGuide(ReliefRules(),ResolveSelectedDeck(),_rules,
            _allies.Where(s => s.Unit?.Definition is HeroDefinition)
                .Select(s => ((HeroDefinition)s.Unit!.Definition,s.Unit.Star))
                .Concat(_heroBag.Select(h => (h.Definition,h.State.Star)))));
        _returnFromTest = Tool("ReliefReturnFromTest", "返回原战局", () => RestoreReliefPoint(_reliefTestReturn));
        _returnFromTest.Hide();
        _leaveButton = Tool("ReliefLeave", ReliefSession.Story ? "返回主菜单" : "返回备战", ExitRelief);
        var strip = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        var style = BattleDecoration.Panel(new Color("081323ed"), 5);
        style.BorderWidthLeft = 5;
        style.BorderColor = AcademyStyle.Mint;
        style.ContentMarginLeft = style.ContentMarginRight = 16;
        style.ContentMarginTop = style.ContentMarginBottom = 8;
        strip.AddThemeStyleboxOverride("panel", style);
        _tactics.AddChild(strip);
        var lines = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        strip.AddChild(lines);
        lines.AddThemeConstantOverride("separation", 10);
        Label Row(string name, int size, Color color)
        {
            var label = new Label { Name = name, MouseFilter = MouseFilterEnum.Ignore,
                HorizontalAlignment = HorizontalAlignment.Left, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            label.AddThemeFontSizeOverride("font_size",size);
            label.AddThemeColorOverride("font_color",color);
            lines.AddChild(label);
            return label;
        }
        _objective = Row("ReliefObjective", 21, AcademyStyle.Mint);
        _forecast = Row("ReliefIntent", 19, AcademyStyle.Gold);
        _lesson = Row("ReliefTutor", 18, AcademyStyle.Paper);
        _openingTitle = Row("ReliefOpeningTitle", 25, AcademyStyle.Mint);
        _openingInstruction = Row("ReliefOpeningInstruction", 22, AcademyStyle.Paper);
        _arrival = new ReliefArrival { Name = "ReliefArrival" };
        AddChild(_arrival);
    }

    private string ReliefRules() => $"{ActHeading(_act)}　限 {_rules.RoundLimit} 轮\n{_scenario!.Rules.Description}\n{_changes}\n" +
        (_act == 1 ? "首攻时，若同伴代替本轮最初的目标挨打，原目标仍存活，就记一次接防。传令兵亲手击破门卫也会影响下一战。" :
         _act==2 ? "左侧的椿偶可随时部署。先击破书记，名册在手，门卫追来。先击破门卫，全队多回复 " + _relief!.ShortcutHp + " 生命，书记追来。" :
         "先清追兵或直取圣像都可以。敌方每轮抽一张《重甲》或《异议》，留意伏牌。") +
        "\n三战相连。任一战全员倒下或超过时限都会抵达相应结局。确认前可自由改变选择，确认后可在战局树重试。";

    private void RefreshReliefHud()
    {
        if (_relief == null || _arrival is { Playing:true } || _allies.Count < 3 || _allies[2].Unit == null) return;
        bool over = _battle.IsFinished;
        bool simple = UseReliefOpening;
        RefreshReliefOpening(simple);
        RefreshReliefProps(over);
        _tactics.OffsetLeft = simple ? 26 : 224;
        _tactics.OffsetRight = simple ? 424 : 582;
        _treeButton.Disabled = _guideButton.Disabled = _resolvingAction || _activePoses > 0;
        _returnFromTest.Visible = _journey.Test && !over;
        _returnFromTest.Disabled = _treeButton.Disabled;
        _treeButton.Text = $"战局树　{_points.Count}";
        _tactics.Visible = !over;
        _leaveButton.Visible = over && !FinalScene;
        _leaveButton.Disabled = _treeButton.Disabled;
        _chapterResult.SetBusy(_treeButton.Disabled);
        foreach (var slot in _allies.Concat(_enemies)) slot.SetBattleIntent("", Colors.Transparent);
        _objective.Visible = _forecast.Visible = !over && !simple;
        _lesson.Visible = !simple && _guide.ShowHints;
        if (over) return;
        if (_reliefPick != null) { DrawReliefPick(_reliefPick); return; }
        bool together = _allies.Take(3).All(s => s.Unit?.Alive == true);
        _objective.Text = _act switch
        {
            2 => "先破书记夺名册，或破门救人",
            3 => "敲响晨钟　·　击破圣像",
            _ => together ? "击破圣像　或　双人接防 " + (_defenses == 0 ? "0/2" : "1/2") : "击破圣像"
        };
        if (_journey.Test) _objective.Text = "测试　·　" + _objective.Text;
        if (_turn>=_rules.RoundLimit-1) _objective.Text += $"　余{_rules.RoundLimit-_turn+1}轮";
        if (_resolvingAction)
        {
            _forecast.Visible = _lesson.Visible = false;
            return;
        }
        DrawReliefThreat();
        if (_choosingOrder && !simple) _lesson.Visible = true;
        if (_lesson.Visible) _lesson.Text = _choosingOrder ? OrderHandoffHint() : ReliefLesson();
        CoachRelief();
    }

    private string ReliefLesson()
    {
        if (_skillAim is { } aim && aim.Actor.Definition is HeroDefinition hero)
            return $"选中{hero.SkillName(aim.Skill)}。点亮起的敌人，再确认施放。";
        if (_pendingCard is { } c)
        {
            bool passive = c.Definition.card_kind == CardDefinition.CardKind.Passive;
            string hint = c.Definition.design_code switch
            {
                "TA-006" when _allyIndex >= 0 => "看敌方的首攻标记。再点同一人确认，或换一人比较。",
                "TA-006" => "点下方任一人看护盾。给被锁定的人加盾，敌人还会追他吗？",
                "TP-009" => "再点一次盖入战门。敌人出手时，直接点同伴接防。",
                "TP-001" => "再点一次盖放。下次伤害会被抵消，自己出手吃到的反伤也会触发。",
                "TP-004" => "再点一次盖放。下一位倒下的同伴会立刻复活，本牌随即放逐。",
                "TA-013" => "再点一次，从抽牌堆和弃牌堆挑牌。用过的《背刺》也能找回来。",
                "TA-002" => "点一位同伴升星。英雄星级会改变能力，牌底的星标代表稀有度。",
                "TA-027" => "全队回血。低星时本轮禁普攻，先看看还有谁要出手。",
                "TA-003" when _allyIndex>=0 && _allies[_allyIndex].Unit?.Id==IronId =>
                    "荆铁的甲在低血量时更硬。看看治疗后敌人会选谁。",
                "TA-003" => "点受伤的同伴预览治疗。再点确认，或拖牌到他身上。",
                "TA-005" => "点敌人预览，再点一次确认。用锦囊攻击不会吃反伤。",
                "TA-010" => "本轮多一次普攻。每次普攻仍耗 1 AP，也会反伤。",
                "TA-023" => "神无月可以与敌人共衰。现在断开绑定，双方都会受伤。",
                "TA-008" => $"花掉剩余 {_ap} AP，下轮起手 {_ap+1} AP。",
                "TA-009" => "本轮攻击提高，自己受到的伤害也提高。看看反伤。",
                "TA-017" => "下一张主动锦囊少付 1 AP。可先看看手里还能打哪张。",
                "TP-010" => "下次敌人进入战斗阶段时，阻止其普攻和技能。仍能打牌。",
                "TP-025" => "盖下后能挡住一次致命伤并加盾。每战限触发一次。",
                _ => passive ? "再点本牌盖放，满足条件时自动发动。" : "点目标预览，再点确认。Esc 取消。"
            };
            return $"{c.Definition.display_name}　{(passive ? "伏牌" : "主动")} {EffectiveCost(c)} AP\n{hint}";
        }
        if (_allyIndex >= 0 && _allies[_allyIndex].Unit is { } a)
        {
            if (_enemyIndex >= 0 && _enemies[_enemyIndex].Unit is { } d)
            {
                var counter = PreviewHpDamage(a, Retaliation(a,d));
                if (!CanAttack(a)) return $"{a.Name}本轮不能再普攻。";
                string hint = $"普攻 1 AP，反伤 {counter}。再点敌人出手。";
                if (_act==1 && _enemyIndex == 0 && ProjectAction(out var ally, out var enemy) && enemy is { Alive:false } &&
                    FirstThreat(ally,enemy) is { } after && after.Target == _allies[_allyIndex] &&
                    !CanRedirect && PreviewHpDamage(after.Victim,after.Attacker.Attack) >= after.Victim.Hp)
                    hint = $"反伤 {counter}。击倒门卫后，圣像能一击击倒{a.Name}。";
                return $"{a.Type} 对 {d.Type} · {BattleRules.GetRelation(a.Type,d.Type)}\n{hint}";
            }
            if (!CanAttack(a))
            {
                if (a.Definition is HeroDefinition { skill_ids.Length: > 0 } source &&
                    HeroSkillError(a, 0, false, checkTarget: false).Length == 0)
                    return $"{a.Name}本轮已不能普攻，还能按 Q 使用{source.SkillName(0)}。";
                return $"{a.Name}本轮已不能普攻。还可以使用手牌或选择其他同伴。";
            }
            if (a.Id==FanId) return "椿偶的血价能增加攻击，也会增加反伤。选敌时比较自己的剩余生命。";
            if (_act>1 && a.Id==ScoutId) return "斥候克制先锋和祭司，遇到刺客要留意反伤。";
            if (a == Courier) return _enemies[0].Unit?.Alive == true ?
                "传令兵是斥候，克制先锋。点门卫和圣像，比较两次预览的反伤。" :
                "斥候克制祭司。点圣像，看这次出手会承受多少反伤。";
            return a.Id == "hero_role_1" ? "点敌人可预览普攻。点荆铁旁的技能键，可用嘲讽把敌人引过来。"
                : "点敌人预览普攻。选好目标，再点神无月旁的技能键可以削弱敌人。";
        }
        if (_act>1)
        {
            if (_pendingHero!=null) return "五格里选一个空位部署椿偶。阵亡者的空位也可以用。";
            if (RequiresHeroDeployment() && _turn==1) return "左侧待命的椿偶可以拖进下方空格。也可以留到以后。";
            if (_act==2) return _turn==1 ? "先击破的目标决定路线。另一人会追来，开近路可多恢复生命。"
                : "先击破书记保住名册，先击破门卫让伤员走近路。";
            return _enemies[0].Unit?.Alive==true ? "追兵也会出手。先清追兵能减轻压力，先打圣像能提早敲钟。"
                : "敌方也会加盾和设伏。可以用小伤害试探，再投入主力。";
        }
        if (!Courier.Alive) return "传令兵已经倒下。可继续击破圣像，或从战局树回到他倒下之前。";
        if (CanRedirect) return _allies.Count(s=>s.Unit?.Alive == true) > 2
            ? "背刺已盖好。结束回合，等敌人出剑时点同伴接防。"
            : "背刺已盖好。场上只剩一位同伴可以接防，会自动改向。";
        if (_defenses is 1 or 2 && _deck.Hand.Any(c=>c.Definition.design_code=="TA-013") &&
            _deck.DiscardPile.Any(c=>c.Definition.design_code=="TP-009"))
            return $"{(_defenses == 1 ? "荆铁" : "神无月")}已经接过一剑。《侦查》能从弃牌堆找回《背刺》。";
        if (_defenses == 1)
            return "荆铁已接防。下一次让神无月替别人接一剑，就能完成交接。也可直接击破圣像。";
        if (_enemies[0].Unit is { Alive:true } g && CanAttack(Courier) && _ap > 0 &&
            PreviewHpDamage(g, BattleRules.CalculateAttackValue(Courier,g)) >= g.Hp)
            return "门卫已经露出破绽。点传令兵，再点门卫，看看能否补上最后一击。";
        if (_branch <= 0)
            return _deck.Hand.Any(c=>c.Definition.design_code=="TA-006")
                ? "把《重甲》交给传令兵，看看敌人会改打谁。"
                : "传令兵有危险。选荆铁，再点她身旁的「技能」，可以引走敌人。";
        if (_defenses == 2 && _allies[0].Unit is { Alive:true, Cooldown:0, CeasefireTurns:0 } && _watchTarget != 0)
            return "神无月已经接过一剑。这次可以点荆铁，再点技能键，把敌人引到盾前。";
        if (_watchTarget >= 0 && FirstThreat() is { } incoming && incoming.Target.SlotIndex != _watchTarget &&
            _allies[_watchTarget].Unit is { Alive:true } ward && incoming.Target.SlotIndex < 2)
            return $"现在结束回合，{incoming.Victim.Name}会替{ward.Name}接防。试试能否再减轻伤害。";
        if (FirstThreat() is { } next && next.Target == _allies[2])
            return "传令兵正被瞄准。试试护盾、治疗或让队友接防。";
        return _turn == 1 ? "留意敌人的首攻标记。点击己方角色再点敌人，可先看普攻和反伤。"
            : $"每轮抽 {_rules.PlayerDraw} 张，余牌回合末弃掉。留意血线变化和敌方选敌。";
    }

    private void ExitRelief() => ConfirmReliefExit(restart:false);

    private void ConfirmReliefExit(bool restart)
    {
        if (_resolvingAction) return;
        var confirm = new ConfirmationDialog {
            Name = "ReliefConfirmExit", Title = restart ? "洗牌重开本章" : "离开第一章",
            DialogText = (restart ? "将从北门重新洗牌，" : "离开后，") + "本次战局树会清空。已收录的结局保留。",
            OkButtonText = restart ? "重新开始" : "离开", CancelButtonText = "继续查看"
        };
        AddChild(confirm);
        AcademyStyle.Dialog(confirm);
        confirm.Confirmed += () => {
            confirm.QueueFree();
            if (!restart) { LeaveChapter(); return; }
            _reliefShuffle = true;
            ResetTraining();
        };
        confirm.Canceled += confirm.QueueFree;
        confirm.PopupCentered();
    }
}
