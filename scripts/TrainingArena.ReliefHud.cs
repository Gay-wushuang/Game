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
        _stage.SetStoryScenery(scenery,_reliefArt.EnemyScenery(_act),_enemies);
        foreach (var slot in _allies.Concat(_enemies)) slot.UseStoryFraming();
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
        _leaveButton = Tool("ReliefLeave", "返回主菜单", ExitRelief);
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
        $"\n前两战，解除持令者的致命锁定后，点「交接军令」，点同伴预览，再点确认，花 {_relief!.HandoffCost} AP。持令者活着抵达钟楼，圣像就少 {_relief.SilentShield} 点盾。" +
        "\n三战相连。任一战全员倒下或超过时限都会抵达相应结局。确认前可自由改变选择，确认后可在战局树重试。";

    private void RefreshReliefHud()
    {
        if (_relief == null || _arrival is { Playing:true } || _allies.Count < 3 || _allies[2].Unit == null) return;
        bool over = _battle.IsFinished;
        bool simple = UseReliefOpening;
        RefreshReliefOpening(simple);
        RefreshReliefProps(over);
        bool freeLeft = !_passiveGate.Visible && !N<Button>("HeroBag").Visible;
        _tactics.OffsetLeft = freeLeft ? 26 : 224;
        _tactics.OffsetRight = freeLeft ? 424 : 582;
        // 详情放在手牌同一行，给第一格的血线、接防和减伤预告留出位置。
        var details = N<Control>("DetailView");
        details.AnchorTop = .796f;
        details.OffsetTop = 0;
        details.AnchorRight = _deck.Hand.Count <= 4 ? .26f : .184f;
        details.OffsetRight = 0;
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
        RefreshReliefTurnPreview();
        CoachRelief();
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
                "TP-009" => _allies.Count(s=>s.Unit?.Alive==true) < 2 ? "只有一人在场，没人能替他接防。"
                    : "再点一次盖入战门。等敌人出剑，再换人接防。",
                "TP-001" => "再点一次盖放。下次伤害会被抵消，自己出手吃到的反伤也会触发。",
                "TP-004" => "再点一次盖放。下一位倒下的同伴会立刻复活，本牌随即放逐。",
                "TA-013" => "再点一次，从抽牌堆和弃牌堆挑牌。用过的《背刺》也能找回来。",
                "TA-002" when _allyIndex >= 0 && _allies[_allyIndex].Unit is { } actor => actor.Star switch
                {
                    >=6 => "已达六星，换一名同伴。",
                    0 or 3 => $"再点{actor.Name}，选择攻击或生命成长。",
                    _ => $"再点{actor.Name}确认升星，或换人比较。"
                },
                "TA-002" => "点同伴预览升星。牌底星标表示稀有度。",
                "TA-027" => "全队回血。低星时本轮禁普攻，先看看还有谁要出手。",
                "TA-003" when _allyIndex>=0 && _allies[_allyIndex].Unit?.Id==IronId =>
                    "荆铁的甲在低血量时更硬。看看治疗后敌人会选谁。",
                "TA-003" => "点受伤的同伴预览治疗。再点确认，或拖牌到他身上。",
                "TA-005" => "点敌人预览，再点一次确认。用锦囊攻击不会吃反伤。",
                "TA-010" => "本轮多一次普攻。每次普攻仍耗 1 AP，也会反伤。",
                "TA-023" when !HasReliefLink => _allies.Any(s => s.Unit is { Alive:true, Id:PriestId } p && ReliefSkillReady(p,1))
                    ? "尚无绑定。右键放下牌，选神无月按 E，用共衰绑定敌人。"
                    : "场上没有绑定，这张牌暂时用不了。右键放下或换牌。",
                "TA-023" => "点同伴选择使用者。断开共衰后，双方都会受伤。",
                "TA-008" => $"花掉剩余 {_ap} AP，下轮起手 {_ap+Param(c.Definition,"next_turn_set_offset",1)} AP。",
                "TA-009" => "本轮攻击提高，自己受到的伤害也提高。看看反伤。",
                "TA-017" => "点同伴预览减费。用完再看手里定费主动牌的 AP 数字。",
                "TP-010" => "下次敌人进入战斗阶段时，阻止其普攻和技能。仍能打牌。",
                "TP-025" => "盖下后能挡住一次致命伤并加盾。每战限触发一次。",
                _ => passive ? "再点本牌盖放，满足条件时自动发动。" : "点目标预览，再点确认。Esc 取消。"
            };
            return $"{c.Definition.display_name}　{(passive ? "伏牌" : "主动")} {EffectiveCost(c)} AP\n{hint}";
        }
        if (_allyIndex >= 0 && _allies[_allyIndex].Unit is { } a)
        {
            if (_enemyIndex < 0 && a is { Id:IronId, TauntTurns:>0 } &&
                FirstThreat() is { } drawn && drawn.Victim == a && ReliefWard(drawn) is { } previous)
                return CoverAdvice(drawn, previous);
            if (!CanPreviewReliefAttack(a))
            {
                string why = PlayerHeroesRestricted ? "囚笼限制行动。" : !CanAttack(a)
                    ? $"{a.Name}本轮不能再普攻。" : "普攻需要 1 AP，当前不足。";
                if (a.Definition is HeroDefinition source && ReliefSkillReady(a))
                    return why + $"仍可按 Q 查看{source.SkillName(0)}。";
                return why + "右键取消，或换一名同伴。";
            }
            if (_enemyIndex >= 0 && _enemies[_enemyIndex].Unit is { } d)
            {
                int counter = PreviewHpDamage(a, Retaliation(a,d));
                string impact = counter > 0 && HasReliefPassive("CANCEL_DAMAGE") ? "反伤会消耗异议" : $"反伤 {counter}";
                string next = "再点敌人出手，右键取消。";
                if (counter >= a.Hp && !HasReliefPassive("CANCEL_DAMAGE") && !HasReliefPassive("SUBSTITUTION")
                    && !HasReliefPassive("REVIVE_WITH_PENALTY"))
                    next = $"反伤会击倒{a.Name}。可换人。";
                else if (_act==1 && _enemyIndex==0 && ProjectAction(out var ally, out var enemy) && enemy is { Alive:false } &&
                    FirstThreat(ally,enemy) is { } after && after.Target == _allies[_allyIndex] && FatalFirstHit(after))
                    next = $"门卫倒下后，圣像能击倒{a.Name}。";
                return $"{BattleRules.GetRelation(a.Type,d.Type)} · 1 AP · {impact}\n{next}";
            }
            if (a.Id == IronId && ReliefSkillReady(a) && !Caged && !CanRedirect &&
                FirstThreat() is { } threat && threat.Victim != a && (FatalFirstHit(threat) || _defenses == 2))
                return GuideStep(_allies[_allyIndex].GetNode<Button>("%ContextSkillButton"),
                    $"点「技能」或按 Q 查看嘲讽。\n能替{threat.Victim.Name}引开首攻。");
            if (a.Id == ScoutId && CourierCanFinishGuard)
                return GuideStep(_enemies[0],"点门卫看反伤。击倒他也会受伤，先看还剩多少血。");
            if (!ReliefSkillReady(a) || a.Id == ScoutId)
                return "点敌人预览普攻和反伤。\n每次普攻花 1 AP。";
            return a.Id switch
            {
                FanId => "点敌人预览普攻。血价能增攻，也会加重反伤。",
                PriestId => "点敌人预览普攻。按 Q 可削弱，按 E 可共衰。",
                _ => "点敌人预览普攻，或点「技能」查看嘲讽。"
            };
        }
        if (_pendingHero != null) return "点下方任一空格部署，右键可以收回。";
        if (CanRedirect && !Caged) return RedirectInstruction();
        if (_act == 1 && !Courier.Alive)
            return GuideStep(_treeButton, "传令兵已倒下。可继续击破圣像，或从战局树回到上一手。");
        var hit = FirstThreat();
        if (hit != null && FatalFirstHit(hit)) return ReliefRiskAdvice(hit);
        if (_act > 1)
        {
            if (_act == 3)
            {
                if (_battle.Passives.Any(p => p.OwnerId=="ai"))
                    return "敌方已盖伏牌。可先用小伤害试探，再让主力出手。";
                if (_turn == 1) return "对面每轮能打 1 张牌。先打追兵减压，或直取圣像。";
                return "敌方会加盾或设伏。敌人出牌后，首攻目标可能改变。";
            }
            if (RequiresHeroDeployment() && _turn == 1)
                return GuideStep(N<Button>("HeroBag"), "点左侧「待命英雄」，把椿偶拖进下方空格。也能留到下一战。");
            return "先击破谁，就走哪条路。另一人会追到钟楼。";
        }
        bool together = _allies.Take(3).All(s => s.Unit?.Alive == true);
        if (hit != null && ReliefWard(hit) is { } ward) return CoverAdvice(hit, ward);
        if (!together) return "剩下的人仍能击破圣像。战局树可以回到减员前。";
        if (Caged) return "敌人本轮不能普攻。趁机进攻，或准备下一轮。";
        if (_defenses == 2 && hit != null && CanDrawFirstHit(hit))
            return GuideStep(_allies[0],"神无月已接防。点荆铁查看嘲讽，试着换她挡一剑。");
        if (_defenses is 1 or 2 && ReliefHandTile("TA-013") is { } search &&
            _deck.DiscardPile.Any(c=>c.Definition.design_code=="TP-009"))
            return GuideStep(search,$"{(_defenses == 1 ? "荆铁" : "神无月")}已接防。《侦查》能从弃牌堆找回《背刺》。");
        if (_defenses is 1 or 2)
            return $"还差{(_defenses == 1 ? "神无月" : "荆铁")}替同伴接一剑。也可直接击破圣像。";
        if (CourierCanFinishGuard)
            return "传令兵能补刀。先点他，再点门卫，看看反伤后还剩多少血。";
        return _turn == 1 ? "轮初锁定的人还活着，荆铁或神无月替他挨剑，就算接防。"
            : $"每轮抽 {_rules.PlayerDraw} 张。鼠标移到「结束回合」查看首攻和弃牌。";
    }

    private string GuideStep(Control target, string instruction)
    {
        if (UseCompactReliefHud && _guide.ShowHints && _activePoses == 0) SetOpeningMarker(target);
        return instruction;
    }

    private bool CourierCanFinishGuard => _act == 1 && _enemies[0].Unit is { Alive:true } guard &&
        CanPreviewReliefAttack(Courier) && PreviewHpDamage(guard,BattleRules.CalculateAttackValue(Courier,guard)) >= guard.Hp;

    private string RedirectInstruction() => _allies.Count(s=>s.Unit?.Alive==true) > 2
        ? "结束回合，敌人出剑时点同伴接防。" : "只剩一位同伴能接防，出剑时会自动改向。";

    private string CoverAdvice(Threat hit, UnitState ward)
    {
        if (FatalFirstHit(hit)) return ReliefRiskAdvice(hit);
        bool last = _allies.Take(3).All(s => s.Unit?.Alive == true) && (_defenses | (1 << hit.Target.SlotIndex)) == 3;
        return $"{hit.Victim.Name}将替{ward.Name}接防。\n" +
            (last ? "结束回合，三人活下来就能换防。" : "结束回合，实际挡下这一剑才算。");
    }

    private bool CanDrawFirstHit(Threat hit) =>
        hit.Target != _allies[0] && _allies[0].Unit is { Alive:true, Id:IronId } iron && ReliefSkillReady(iron);

    private string ReliefRiskAdvice(Threat hit)
    {
        string danger = $"{hit.Victim.Name}只剩 {hit.Victim.Hp} 血。";
        if (CanDrawFirstHit(hit))
            return GuideStep(_allies[0],danger + "点荆铁，用嘲讽引走首攻。");
        if (ReliefHandTile("TP-001") is { } block)
            return GuideStep(block,danger + "《异议》能挡一次伤害，别让反伤先用掉它。");
        if (ReliefHandTile("TP-004") is { } revive)
            return GuideStep(revive,danger + "《杀出冥界》能救回下一位倒下的同伴。");
        return danger + "首攻可能致命。可先尝试击破攻击者。";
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
