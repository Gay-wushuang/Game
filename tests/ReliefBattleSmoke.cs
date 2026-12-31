using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

// 固定交战双方和牌序。实战出牌、指定目标、确认弹窗及回合切换均走训练场的控件事件。
public partial class ReliefBattleSmoke : Node
{
    private TrainingArena _arena = null!;
    private BattleState _battle = null!;
    private SubViewport _viewport = null!;
    private DeckState Player => _battle.PlayerDeck;
    private int Branch => Read<int>("_branch");
    private bool Resolving => Read<bool>("_resolvingAction");

    public override async void _Ready()
    {
        const string key = "RULE_EVOLUTION_PROFILE_PATH";
        var originalProfile = System.Environment.GetEnvironmentVariable(key);
        var profile = System.IO.Directory.CreateTempSubdirectory("rule-evolution-chapter-");
        System.Environment.SetEnvironmentVariable(key,profile.FullName);
        var speed = Engine.TimeScale;
        var code = 0;
        try
        {
            Engine.TimeScale = 2;
            await Run();
            GD.Print("RELIEF_BATTLE_SMOKE_OK");
        }
        catch (Exception error)
        {
            GD.PushError("RELIEF_BATTLE_SMOKE_FAILED: " + error);
            code = 1;
        }
        finally
        {
            System.Environment.SetEnvironmentVariable(key,originalProfile);
            profile.Delete(recursive:true);
            Engine.TimeScale = speed;
            GetTree().Quit(code);
        }
    }

    private async Task Run()
    {
        var viewport = new SubViewport
        {
            Size = new Vector2I(1920, 1080), GuiEmbedSubwindows = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        _viewport = viewport;
        AddChild(viewport);
        BattleScenarioSession.Clear();
        ReliefSession.Start();
        _arena = GD.Load<PackedScene>("res://scenes/training_arena.tscn").Instantiate<TrainingArena>();
        viewport.AddChild(_arena);
        viewport.NotifyMouseEntered();
        await Frame();
        Escape(viewport);
        await WaitUntil(()=>_arena.GetNode<HandFan>("%Hand").DealProgress>=1,"北门手牌入场");
        _battle = Read<BattleState>("_battle");
        var allies = Slots("%AllyRow");
        var iron = allies[0];
        var priest = allies[1];
        var courier = allies[2];
        var enemies = Slots("%EnemyRow");
        var ward = enemies[0];
        var statue = enemies[1];
        int opening = Branch;
        var original = DeckOrder();
        var backstab = Card("TP-009").InstanceId;
        Check(courier.Unit is { Id: "relief_courier", Definition: HeroDefinition, Type: "斥候", Hp: 12, MaxHp: 20, Attack: 6 }
            && _battle.PlayerUnits.Contains(courier.Unit), "传令兵没有进入第三个英雄槽");
        Check(ward.Unit is { Hp: 31, Attack: 13 } && statue.Unit is { Hp: 68, Attack: 10 }, "敌方开场数据错误");

        var advice = Read<Label>("_forecast");
        Check(advice.Text.Contains("传令兵"), "首攻预告应指向传令兵");
        var openingCue = Read<Label>("_openingInstruction");
        var lesson = Read<Label>("_lesson");
        var turnPreview = Read<Label>("_turnPreview");
        var endButton = _arena.GetNode<Button>("%EndTurnButton");
        Control? Marker() => Read<Control?>("_openingTarget");
        async Task HoverEnd(string expected, int hand, string shot)
        {
            int node = Branch;
            string order = DeckOrder();
            Move(endButton.GetGlobalRect().GetCenter(),false);
            await Frame();
            Check(turnPreview.IsVisibleInTree() && turnPreview.Text.Contains(expected) &&
                turnPreview.Text.Contains($"弃掉 {hand} 张") && turnPreview.MouseFilter == Control.MouseFilterEnum.Ignore,
                $"结束回合预告错误 {turnPreview.Visible} / {turnPreview.Text}");
            Check(_viewport.GetVisibleRect().Encloses(turnPreview.GetGlobalRect()),"回合预告超出屏幕");
            Check(advice.Text.Contains(expected=="致命" ? "传令兵" : expected), "结束回合时名条仍在预演未确认的牌");
            if (Read<CardInstance?>("_pendingCard") != null)
                Check(Read<Label>("_openingTitle").Text.Contains("尚未打出"), "结束回合时要同步撤下未确认的改选说明");
            await Shot(shot);
            Move(new Vector2(30,15),false);
            await Frame();
            Check(!turnPreview.Visible && node==Branch && order==DeckOrder(),"悬停离开后仍有预告或改变了实际战局");
        }
        var battleInfo = Read<Button>("_battleInfo");
        Check(openingCue.Visible && openingCue.Text.Contains("重甲") &&
            !advice.Visible && !Read<PassiveGate>("_passiveGate").Visible &&
            _arena.GetNode<Button>("%EndTurnButton").IsVisibleInTree() &&
            _arena.GetNode<Button>("%LogButton").Visible == false, "首屏引导或界面减法未生效");
        await Shot("onboarding-first");
        Check(Marker()==Tile(Card("TA-006")), "首轮箭头应指向可用的重甲");
        await HoverEnd("致命",4,"turn-preview-danger");
        Pick(ward);
        var status = Read<Label>("_status");
        Check(status.Text.Contains("先选我方") && status.SelfModulate.A>0 && Branch==opening,
            "先点敌人时应能看见如何发起普攻");
        battleInfo.ButtonPressed = true;
        Check(!openingCue.Visible && advice.Visible && _arena.GetNode<Button>("%LogButton").Visible,"完整战况无法随时展开");
        battleInfo.ButtonPressed = false;
        var handTiles = Player.Hand.Select(Tile).ToArray();
        var handPositions = handTiles.Select(tile => tile.GetGlobalTransformWithCanvas()).ToArray();
        foreach (var tile in handTiles)
        {
            Move(tile.GetGlobalTransformWithCanvas() * (tile.Size * .5f),false);
            await Delay(.18);
        }
        Check(handTiles.Select(tile => tile.GetGlobalTransformWithCanvas()).SequenceEqual(handPositions),
            "鼠标扫过原来的牌位时，手牌的点击区域发生位移");
        Move(Tile(Card("TA-006")).GetGlobalRect().GetCenter(),false);
        await Frame();
        Pointer(true); Pointer(false);
        await Frame();
        Check(handTiles.Select(tile => tile.GetGlobalTransformWithCanvas()).SequenceEqual(handPositions),
            "选牌时牌位发生位移");
        Check(openingCue.Text.Contains("右下方") && Marker()==courier,"选择重甲后应指出目标");
        Pick(ward);
        Check(status.SelfModulate.A > 0 && status.Text.Contains("下方同伴") && Marker()==courier &&
            Read<int>("_ap")==5 && Branch==opening,"误点敌人应保留选牌并说明正确目标");
        Move(new Vector2(30,15),false);
        Check(courier.GetNode<Button>("%InteractionArea").MouseDefaultCursorShape == Control.CursorShape.PointingHand &&
            ward.GetNode<Button>("%InteractionArea").MouseDefaultCursorShape == Control.CursorShape.Forbidden,
            "重甲的可选同伴与无效敌方目标没有区分");
        await Shot("combat-target-shield");
        Pick(courier);
        Check(openingCue.Text.Contains("再点传令兵") && openingCue.Text.Contains("改打神无月") &&
            Read<Label>("_openingTitle").Text.Contains("AP 5 → 4") &&
            Branch==opening,"预览应解释改选并提示确认，同时保留选择权");
        await Shot("onboarding-preview");
        await HoverEnd("传令兵",4,"turn-preview-unconfirmed");
        Check(turnPreview.Text.Contains("取消未确认") && turnPreview.Text.Contains("致命") &&
            advice.Text.Contains("改选") && advice.Text.Contains("神无月"),"预览不能当成已出的牌，移开后应恢复原试算");
        var cancel = Read<Button>("_cancelAction");
        Check(cancel.Visible, "选牌后应显示取消选择");
        await RightClickAt(Tile(Card("TA-006")));
        Check(!cancel.Visible && Read<object?>("_pendingCard")==null && courier.DisplayText.Length==0 &&
            Read<int>("_ap")==5 && DeckOrder()==original && Branch==opening,"在手牌上右键应取消预览且不改变战局");
        Pick(iron); Pick(ward);
        await RightClickAt(iron);
        Check(!cancel.Visible && Read<int>("_allyIndex")==-1 && Read<int>("_enemyIndex")==-1 &&
            ward.DisplayText.Length==0, "英雄和普攻预览未随右键取消");
        await RightClickAt(iron, doubleClick:true);
        var skill = _arena.GetNode<AcceptDialog>("%SkillDialog");
        Check(skill.Visible && iron.Unit!.Cooldown==0 && Read<int>("_ap")==5 && Branch==opening,
            "双击右键应打开技能确认，不能直接放技能");
        Press(skill.GetOkButton());
        await Settled("关闭技能列表");
        Press(cancel);
        await Frame();
        Check(!cancel.Visible && Read<int>("_allyIndex")==-1, "可见的取消按钮无法清除英雄选择");
        var fightSettings = _arena.GetNode<AcceptDialog>("%SettingsDialog");
        Press(_arena.GetNode<Button>("%SettingsButton"));
        await WaitUntil(()=>fightSettings.Visible,"打开快捷操作设置");
        var doubleRight = (CheckButton)fightSettings.FindChild("DoubleRightSkill",true,false);
        doubleRight.ButtonPressed = false;
        await Shot("battle-input-settings");
        Press(fightSettings.GetOkButton());
        await Frame();
        await RightClickAt(iron);
        await RightClickAt(iron, doubleClick:true);
        Check(!skill.Visible && Read<int>("_allyIndex")==-1 &&
            System.IO.File.ReadAllText(System.IO.Path.Combine(PlayerDataFile.Folder, "battle_input.json"))
                .Contains("\"DoubleRightSkill\": false"),"关闭双击右键后仍打开技能，或设置没有保存");
        doubleRight.ButtonPressed = true;
        await Delay(.45);
        await DragShieldTo(courier);
        Check(courier.Unit!.ShieldPoints == 4 && Read<int>("_ap") == 4 && !Player.Hand.Any(c=>c.Definition.design_code=="TA-006"),
            "拖动重甲到传令兵应通过正式投牌交互完成结算");
        Check(openingCue.Text.Contains("未打出的手牌会弃掉") && openingCue.Text.Contains("16 → 3") &&
            Read<Label>("_openingTitle").Text.Contains("神无月替传令兵接防") && Read<int>("_defenses")==0,
            "结束首轮前应说明谁接防、血量代价与手牌去向，且不提前记数");
        await Shot("onboarding-after");
        await HoverEnd("神无月",3,"turn-preview-covered");
        int armored = Branch;
        await EndTurn();
        int guarded = Branch;
        Check(!openingCue.Visible && !battleInfo.ButtonPressed && !advice.Visible &&
            !_arena.GetNode<Control>("%CommanderOverview").Visible && Read<CombatSpeech>("_speech").ActiveCount <= 2 &&
            priest.GetNode<Control>("Caption").IsVisibleInTree(), "第二轮应保留简明战况和生命条，并合并重复首攻");
        await Shot("combat-round-two");
        Check(Marker()==iron && lesson.Text.Contains("嘲讽") && lesson.Text.Contains("3 血"),
            "神无月遇到致命首攻时，应先指向就绪的荆铁");
        Pick(iron);
        await Frame();
        Check(Marker()==iron.GetNode<Button>("%ContextSkillButton") && lesson.Text.Contains("按 Q"),
            "点荆铁后应从角色移到技能键");
        await Shot("cover-skill");
        await RightClickAt(iron);
        Check(Marker()==iron,"放下技能选择后标记未还原");
        await Restore(opening);
        await PlayOn("TA-003", courier);
        Check(courier.Unit!.Hp == 15 && Read<int>("_ap") == 4 && advice.Text.Contains("神无月"),
            "治疗传令兵应改变 AI 首攻");
        await InspectRoutes(opening, armored, guarded);
        Check(courier.Unit is { Hp: 15, ShieldPoints: 0 } && priest.Unit!.Hp == 16, "浏览旧分支后取消不应改动战场");
        // 从另一条路线的《重甲》直接回到出牌之前，牌和血量均应恢复。
        var timeline = await OpenMap();
        await SelectNode(timeline, armored);
        var dialog = Read<ReliefTreeDialog>("_reliefTree");
        var before = (Button)dialog.FindChild("BeforeAction",true,false);
        Move((Vector2)dialog.Position + before.GetGlobalRect().GetCenter(),false);
        await Frame();
        Pointer(true); Pointer(false);
        await Frame();
        Check(before.ButtonPressed && dialog.GetOkButton().Text=="回到行动前","对照按钮没有指向前一幕");
        Press(dialog.GetOkButton());
        await Settled("回到行动前");
        Check(Branch == opening && courier.Unit is { Hp:12, ShieldPoints:0 } && DeckOrder()==original &&
            Read<int>("_ap")==5, "回到行动前却恢复了行动之后的场面");
        Pick(priest); Pick(ward);
        _arena.ExecuteSkill(0);
        await Settled("削弱标记");
        Check(ward.Unit!.Attack == 10 && advice.Text.Contains("神无月") && priest.Unit!.Hp == 20,
            $"门卫削弱、施法回春或动态选敌异常 {ward.Unit!.Attack} / {priest.Unit!.Hp} / {advice.Text}");
        await Restore(opening);
        // 留空一轮，门卫可直接击倒传令兵。回溯后必须重新取得场上的单位，不能沿用失效引用。
        await EndTurn();
        Check(courier.Unit?.Alive != true && iron.Unit!.Hp == 60 && priest.Unit!.Hp == 16 && !_battle.IsFinished,
            "未干预时应仅传令兵倒下，不应触发额外救援或结束战斗");
        int fallen = Branch;
        Check(Marker()==Read<Button>("_treeButton") && lesson.Text.Contains("继续"),"减员后应能继续或回溯");
        await Shot("guide-fallen");
        await Restore(opening);
        Check(courier.Unit is { Hp: 12, MaxHp: 20 } && _battle.PlayerUnits.Contains(courier.Unit)
            && DeckOrder() == original, "回到起手未恢复传令兵和原牌序");

        // 与其他英雄共用重甲的点选、预览和确认。切换目标不应消耗 AP 或创建节点。
        ClickCard(Card("TA-006"));
        Pick(iron);
        Check(iron.DisplayText.Contains("0 → 30"), $"荆铁重甲预览异常 {iron.DisplayText}");
        Pick(courier);
        Check(courier.DisplayText.Contains("0 → 4") && iron.DisplayText == "" && Branch == opening
            && courier.Unit!.ShieldPoints == 0 && Read<int>("_ap") == 5, $"传令兵重甲预览异常 {courier.DisplayText}");
        Check(advice.Text.Contains("传令兵 → 神无月"), "加盾预览应显示转移目标");
        await Shot("shieldpreview");
        await WaitUntil(()=>Read<CombatSpeech>("_speech").ActiveCount>0, "预览改选时的教学气泡");
        Check(Branch==opening && Read<int>("_ap")==5 && !Resolving,"教学气泡不能锁定操作或代打");
        await Shot("tutor-shield");
        Pick(iron);
        Check(Read<CombatSpeech>("_speech").ActiveCount==0,"换人后上一手的教学气泡没有撤下");
        Pick(courier);
        Pick(courier);
        await Settled("重甲");
        Check(Branch != opening && courier.Unit!.ShieldPoints == 4 && Read<int>("_ap") == 4, "传令兵未获得 4 点护盾");
        await Shot("shield");
        await EndTurn();
        Check(courier.Unit is { Hp: 12, ShieldPoints: 4 } && priest.Unit!.Hp == 3 && iron.Unit!.Hp == 60 && Read<int>("_defenses") == 2,
            $"加盾后敌方应改选神无月，实测传令兵 {courier.Unit?.Hp}，神无月 {priest.Unit?.Hp}");
        int covered = Branch;
        await Shot("covered");
        await UseFirstSkill(iron);
        Check(Read<int>("_defenses") == 2 && advice.Text.Contains("荆铁"), "嘲讽后预告应改选荆铁，出手前不应记数");
        Check(lesson.Text.Contains("荆铁将替神无月") && lesson.Text.Contains("三人活下来") && Marker()==null,
            $"嘲讽后应提示双人接防的实际条件，当前为 {lesson.Text}");
        await Shot("cover-ready");
        await EndTurn();
        Check(Read<int>("_defenses") == 3 && _battle.Outcome == BattleOutcome.PlayerVictory &&
            Read<string>("_route") == "双人岗哨", "加盾转移再嘲讽应在两次真实接防后完成换防");
        await Restore(covered);
        Check(Read<int>("_defenses") == 2 && !Read<bool>("_resolvingAction") && Read<int>("_watchTarget") == 1, "回溯丢失首攻原目标");
        await SetPassive("TP-004");
        await EndTurn();
        Check(priest.Unit!.Alive && priest.Unit.Hp == 32 && Player.ExilePile.Any(c=>c.Definition.design_code=="TP-004"),
            $"杀出冥界应按牌面复活神无月，实际剩余 {priest.Unit?.Hp}");
        await Restore(opening);
        Check(courier.Unit!.ShieldPoints == 0 && priest.Unit!.Hp == 16 && DeckOrder() == original, "起手仍残留盾或伤害");

        // 不带盾也可以反击。门卫剩余 6 血，传令兵正好击倒他，但反伤让圣像可以斩杀传令兵。
        await PlayOn("TA-005", ward);
        Check(ward.Unit!.Hp == 6 && Marker()==courier && openingCue.Text.Contains("反伤"),
            "门卫剩 6 血时应提示传令兵预览反伤");
        await Shot("guide-strike");
        Pick(courier);
        Check(Marker()==ward && !courier.GetNode<Button>("%ContextSkillButton").Visible && !openingCue.Text.Contains("技能"),
            "传令兵不能显示空白技能或引导玩家寻找不存在的技能");
        Pick(ward);
        Check(courier.DisplayText.Contains("12 → 9") && ward.DisplayText.Contains("6 → 0"),
            $"斥候克制先锋的普攻预览错误 {courier.DisplayText} / {ward.DisplayText}");
        Check(advice.Text.Contains("圣像") && advice.Text.Contains("传令兵") && ward.Unit.Hp == 6 && courier.Unit!.Hp == 12,
            "普攻预览应考虑击倒门卫后的反伤和圣像的下一击，不应改动战斗数值");
        await Shot("counter");
        Pick(ward);
        await Settled("传令兵普攻");
        Check(ward.Unit?.Alive != true && courier.Unit is { Hp: 9, HasAttackedThisTurn: true }
            && Read<int>("_ap") == 3, "门卫击倒或传令兵的反伤、出手次数、费用错误");
        int afterStrike = Branch;
        Check(Marker()==Tile(Card("TP-009")) && openingCue.Text.Contains("背刺"),
            "斥候破阵后圣像能击倒传令兵，提示应随进攻路线转向伏牌");
        await Shot("guide-redirect");
        Pick(courier); Pick(statue);
        Check(statue.DisplayText.Length==0 && courier.DisplayText.Length==0 && openingCue.Text.Contains("不能再普攻")
            && Branch==afterStrike,"已经普攻过的传令兵不应预演无法执行的攻击");
        Escape(_viewport);
        await SetPassive("TP-009");
        int held = Branch;
        Check(held != afterStrike && _battle.Passives.Single().Card.InstanceId == backstab && Read<int>("_ap") == 3,
            "背刺未盖入战门或费用错误");
        string heldOrder = DeckOrder();
        await EndTurnWithRedirect(iron, "choices");
        Check(Read<int>("_defenses") == 1 && courier.Unit!.Hp == 9 && iron.Unit!.Hp == 55 && priest.Unit!.Hp == 16,
            $"荆铁接防错误，接防 {Read<int>("_defenses")}，荆铁 {iron.Unit?.Hp}，传令兵 {courier.Unit?.Hp}");
        int secondRound = Branch;
        var next = DeckOrder();
        Check(Player.Hand.Count == 4 && Player.DiscardPile.Any(c => c.InstanceId == backstab)
            && !_battle.Passives.Any() && Read<int>("_turn") == 2, "背刺应留在弃牌堆，第二轮正常抽四张");
        await Shot("turn");
        await Search(backstab);
        Check(Card("TP-009").InstanceId == backstab && Player.DiscardPile.All(c => c.InstanceId != backstab)
            && Read<int>("_ap") == 4, "侦查未从弃牌堆取回原背刺");
        await SetPassive("TP-001");
        await SetPassive("TP-009");
        await EndTurnWithRedirect(priest);
        Check(_battle.Outcome == BattleOutcome.PlayerVictory && Read<string>("_route") == "双人岗哨"
            && Read<int>("_defenses") == 3 && priest.Unit!.Hp == 16 && courier.Unit!.Hp == 9,
            $"神无月接防并抵消伤害后未完成换防，结局 {Read<string>("_route")}，接防 {Read<int>("_defenses")}");
        int ending = Branch;
        await Shot("finish");

        await Restore(held, "branch", map =>
        {
            Check(map.Moments[held].CardIds.Contains("card_backstab") && map.Moments[held].Parent == afterStrike &&
                map.Moments[secondRound].Parent == held && map.Moments[secondRound].CardIds.Contains("card_backstab"),
                "背刺的设置、触发未记录到对应分支");
            var finish = map.Moments[ending];
            Check(finish.Outcome == BattleOutcome.PlayerVictory && finish.CardIds.Contains("card_backstab") &&
                finish.CardIds.Contains("card_objection"), "接防结局应同时展示背刺和异议");
        });
        Check(DeckOrder() == heldOrder && _battle.Passives.Single().Card.InstanceId == backstab
            && Read<int>("_ap") == 3 && Read<int>("_defenses") == 0 && !_battle.IsFinished
            && courier.Unit is { Hp: 9, HasAttackedThisTurn: true } && ward.Unit?.Alive != true
            && iron.Unit!.Hp == 60 && Read<object?>("_reliefPick") == null, "回溯没有还原已盖的牌、角色或接防记录");
        await EndTurnWithRedirect(iron);
        Check(DeckOrder() == next && Branch != secondRound && Read<int>("_defenses") == 1, "重走同一回合牌序改变或遗漏分支");

        // 检查嘲讽的技能冷却、普攻与击破圣像路线。承受转移的首攻后才计一次接防。
        await Restore(afterStrike);
        await UseFirstSkill(iron);
        int taunt = Branch;
        Check(taunt != afterStrike && iron.Unit is { Cooldown: > 0, TauntTurns: > 0 } && Read<int>("_ap") == 3,
            "嘲讽未记录节点或错误消耗 AP");
        await Restore(afterStrike);
        Check(iron.Unit is { Cooldown: 0, TauntTurns: 0 }, "回溯仍残留技能冷却或嘲讽");
        await Restore(taunt);
        Check(iron.Unit is { Cooldown: > 0, TauntTurns: > 0 }, "重进分支未恢复技能");
        for (var i = 0; i < 6 && !_battle.IsFinished; i++)
        {
            if (Player.Hand.Any(c => c.Definition.design_code == "TA-005")) await PlayOn("TA-005", statue);
            if (!_battle.IsFinished && iron.Unit is { Alive: true, HasAttackedThisTurn: false })
            {
                Pick(iron); Pick(statue); Pick(statue);
                await Settled("攻击圣像");
            }
            if (!_battle.IsFinished) await EndTurn();
        }
        Check(_battle.Outcome == BattleOutcome.PlayerVictory && statue.Unit?.Alive != true
            && Read<int>("_defenses") == 1, "击破圣像未获胜或荆铁接防次数异常");
        await Restore(ending);
        Check(_battle.IsFinished && Read<string>("_route") == "双人岗哨" && Read<int>("_defenses") == 3,
            "原接防结局未保留");
        await CheckChapter(ending,fallen);
        int lastResult = Branch;
        var settings = _arena.GetNode<AcceptDialog>("%SettingsDialog");
        Check(_arena.FindChild("ReliefReplay", true, false)==null && !_arena.GetNode<Button>("%ResetButton").IsVisibleInTree(),
            "重开入口仍显示在战场上");
        async Task RestartFromSettings()
        {
            Press(_arena.GetNode<Button>("%SettingsButton"));
            await WaitUntil(()=>settings.Visible,"打开战斗设置");
            var reset = _arena.GetNode<Button>("%ResetButton");
            Check(reset.IsVisibleInTree() && reset.Text=="洗牌重开本章","设置中缺少章节重开入口");
            Press(reset);
            await Frame();
        }
        await RestartFromSettings();
        Escape(viewport);
        await Settled("取消洗牌");
        Check(Branch==lastResult && _battle.IsFinished,"取消重开时不能清空战局树");
        await RestartFromSettings();
        Press(_arena.GetNode<ConfirmationDialog>("ReliefConfirmExit").GetOkButton());
        await Settled("再战");
        Escape(viewport);
        await WaitUntil(()=>!Read<ReliefArrival>("_arrival").Playing,"跳过重开的入场");
        Check(Branch == opening && !_battle.IsFinished && Player.Hand.Count == 4 && courier.Unit!.Hp == 12,
            "洗牌重试未重新开始");
        await CheckDeveloperGraph();
        viewport.QueueFree();
        AudioManager.Instance.QueueFree();
        await ToSignal(GetTree().CreateTimer(0.18, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
    }

    private UnitSlot[] Slots(string row) => _arena.GetNode<Container>(row).GetChildren().OfType<UnitSlot>().ToArray();
    private T Read<T>(string name) => (T)typeof(TrainingArena)
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_arena)!;
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    private async Task WaitUntil(Func<bool> ready, string operation)
    {
        var deadline = Time.GetTicksMsec() + 15000;
        // 即使同步结算也让本帧的 deferred 操作执行完毕。
        do
        {
            await Frame();
            if (ready()) return;
        } while (Time.GetTicksMsec() < deadline);
        throw new TimeoutException($"{operation} 超时，结算中={Resolving}");
    }

    private Task Settled(string operation) => WaitUntil(() => !Resolving && Read<int>("_activePoses") == 0 &&
        !_arena.GetChildren().OfType<Window>().Any(w => w.Visible), operation);
    private static void Press(Button button)
    {
        Check(button.IsVisibleInTree() && !button.Disabled, $"按钮不可用 {button.GetPath()}");
        button.EmitSignal(Button.SignalName.Pressed);
    }
    private static void Escape(Viewport viewport)
    {
        foreach (var down in new[] { true, false })
            viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = down }, true);
    }
    private static void Pick(UnitSlot slot) => Press(slot.GetNode<Button>("%InteractionArea"));
    private CardTile Tile(CardInstance card) => _arena.GetNode<HandFan>("%Hand")
        .GetChildren().OfType<CardTile>().Single(tile => tile.Card == card);
    private void ClickCard(CardInstance card) => Press(Tile(card));
    private CardInstance Card(string code) => Player.Hand.First(c => c.Definition.design_code == code);
    private async Task SetPassive(string code)
    {
        var card = Card(code);
        ClickCard(card); ClickCard(card);
        await Settled(code);
    }
    private string DeckOrder() => string.Join("|", new[] { Player.Hand, Player.DrawPile, Player.DiscardPile, Player.ExilePile }
        .Select(zone => string.Join(",", zone.Select(c => c.InstanceId))));
    private async Task PlayOn(string code, UnitSlot target)
    {
        ClickCard(Card(code));
        Pick(target); Pick(target);
        await Settled(code);
    }
    private async Task Search(string instanceId)
    {
        var search = Card("TA-013");
        ClickCard(search); ClickCard(search);
        var dialog = Read<AcceptDialog>("_cardChoiceDialog");
        var choices = Read<ItemList>("_cardChoiceList");
        await WaitUntil(() => dialog.Visible && choices.IsVisibleInTree(), "打开侦查选牌窗口");
        var index = Enumerable.Range(0, choices.ItemCount).Single(i => choices.GetItemMetadata(i).AsString() == instanceId);
        choices.Select(index, false);
        choices.EmitSignal(ItemList.SignalName.MultiSelected, index, true);
        await Frame();
        Press(dialog.GetOkButton());
        await Settled("侦查");
    }
    private async Task UseFirstSkill(UnitSlot slot)
    {
        Pick(slot);
        await Frame();
        Press(slot.GetNode<Button>("%ContextSkillButton"));
        await WaitUntil(() => _arena.GetNode<AcceptDialog>("%SkillDialog").Visible, "技能选择");
        Press(_arena.GetNode<VBoxContainer>("%SkillList").GetChildren().OfType<Button>().First());
        await Settled("技能");
    }
    private async Task EndTurnWithRedirect(UnitSlot receiver, string? shot = null)
    {
        Press(_arena.GetNode<Button>("%EndTurnButton"));
        await WaitUntil(() => Read<object?>("_reliefPick") != null, "背刺等待点选接防者");
        Check(Read<Label>("_lesson").Visible != Read<Label>("_openingInstruction").Visible,
            "背刺改向只需显示一条接防操作提示");
        Check(!_arena.GetChildren().OfType<Window>().Any(w => w.Visible), "背刺接防应在战场直接点选");
        if (shot != null) await Shot(shot);
        await Delay(.1);
        var center = receiver.GetGlobalRect().GetCenter();
        Move(center, false);
        Pointer(true); Pointer(false);
        await Frame();
        Check(Read<object?>("_reliefPick") == null, "鼠标未选中接防画格");
        Move(new Vector2(30,15), false);
        await Settled("背刺接防");
        Check(Read<object?>("_reliefPick") == null, "接防后仍处于点选状态");
    }
    private async Task EndTurn()
    {
        Press(_arena.GetNode<Button>("%EndTurnButton"));
        await Settled("回合结束");
    }
    private async Task<ReliefMap> OpenMap()
    {
        Press(Read<Button>("_treeButton"));
        var dialog = Read<ReliefTreeDialog>("_reliefTree");
        await WaitUntil(() => dialog.Visible, "战局树打开");
        var map = (ReliefMap)dialog.FindChild("ReliefMap", true, false);
        await Frame();
        Check(map.IsVisibleInTree() && map.CurrentIndex == Branch && map.SelectedIndex == Branch &&
            dialog.GetOkButton().Disabled, "重新打开时应定位当前节点并禁止重复回溯");
        return map;
    }

    private async Task SelectNode(ReliefMap map, int index)
    {
        var dialog = Read<ReliefTreeDialog>("_reliefTree");
        if (!new Rect2(Vector2.Zero, map.Size).Grow(-10).HasPoint(map.NodeCenter(index))) map.CenterOn(index);
        Move(map.GetGlobalTransformWithCanvas() * map.NodeCenter(index), false, dialog);
        Pointer(true, dialog); Pointer(false, dialog);
        await Frame();
        Check(map.SelectedIndex == index && map.CurrentIndex == Branch &&
            dialog.GetOkButton().Disabled == (index == Branch), $"鼠标点选 {index} 异常，实际选中 {map.SelectedIndex}");
    }

    private async Task InspectRoutes(int opening, int armored, int guarded)
    {
        int healed = Branch;
        var order = DeckOrder();
        var map = await OpenMap();
        var dialog = Read<ReliefTreeDialog>("_reliefTree");
        var nodes = map.Moments;
        Check(nodes[opening].Parent < 0 && nodes[armored].Parent == opening && nodes[guarded].Parent == armored &&
            nodes[healed].Parent == opening, "重甲与治疗应是同一起手下的两条分支");
        Check(nodes[armored].CardIds.Contains("card_heavy_armor") && nodes[armored].Save.PlayerSlots[2] is { ShieldPoints: 4, Hp: 12 } &&
            nodes[guarded].Save.PlayerSlots[1]?.Hp == 3 && nodes[healed].CardIds.Contains("card_miracle_heal") &&
            nodes[healed].Save.PlayerSlots[2] is { ShieldPoints: 0, Hp: 15 }, "历史牌面或结算快照被其他分支覆盖");
        Check(nodes[armored].Lines is [{ Speaker:"传令兵" }, { Speaker:"荆铁" }] &&
            nodes[armored].Changes.Any(c=>c.Contains("护盾 +4")) &&
            nodes[armored].Changes.Any(c=>c.Contains("传令兵 → 神无月")) &&
            nodes[guarded].Effect.Contains("16 → 3"), "出牌效果、改选、敌袭或角色对白与对应画格不一致");
        map.FitAll();
        await SelectNode(map, armored);
        await Shot("routes");
        var compare = (Button)dialog.FindChild("BeforeAction",true,false);
        var at = (Vector2)dialog.Position + compare.GetGlobalRect().GetCenter();
        Move(at, false);
        await Frame();
        Pointer(true); Pointer(false);
        await Frame();
        Check(compare.ButtonPressed && dialog.GetOkButton().Text == "回到行动前" && Branch == healed,
            $"对照前一幕应仅改变预览 {compare.ButtonPressed} {dialog.GetOkButton().Text} {Branch} {healed} {compare.GetGlobalRect()} {at} {dialog.GuiGetHoveredControl()?.Name}");
        await Shot("before");
        Move((Vector2)dialog.Position + compare.GetGlobalRect().GetCenter(), false);
        await Frame();
        Pointer(true); Pointer(false);
        await Frame();
        Check(!compare.ButtonPressed && dialog.GetOkButton().Text == "回到所选节点", "无法结束对照");

        // 在另一张画格上缩放和拖移，确保平移不误选节点，变换后的坐标仍能准确命中。
        var anchor = map.NodeCenter(healed);
        Move(map.GetGlobalTransformWithCanvas() * anchor, false, dialog);
        float zoom = map.Zoom;
        Pointer(true, dialog, MouseButton.WheelDown); Pointer(false, dialog, MouseButton.WheelDown);
        await Frame();
        Check(map.Zoom < zoom && map.NodeCenter(healed).DistanceTo(anchor) < 2, "缩小后光标指向的节点发生漂移");
        Pointer(true, dialog, MouseButton.WheelUp); Pointer(false, dialog, MouseButton.WheelUp);
        await Frame();
        Check(Mathf.IsEqualApprox(map.Zoom, zoom), "反向滚动未恢复缩放比例");
        var delta = new Vector2(43, -29);
        Pointer(true, dialog);
        Move(_cursor + delta, true, dialog);
        Pointer(false, dialog);
        await Frame();
        Check(map.SelectedIndex == armored && map.NodeCenter(healed).DistanceTo(anchor + delta) < 2,
            "左键从节点上拖动未平移画布，或误触了节点");
        await SelectNode(map, healed);
        await SelectNode(map, armored);
        Escape(_viewport);
        await Settled("取消回溯");
        Check(Branch == healed && DeckOrder() == order && Read<int>("_ap") == 4, "预览或取消改动了战斗进度");
    }

    private async Task Restore(int index, string? shot = null, Action<ReliefMap>? inspect = null)
    {
        int original = Branch;
        var map = await OpenMap();
        var dialog = Read<ReliefTreeDialog>("_reliefTree");
        inspect?.Invoke(map);
        if (shot != null)
        {
            map.FitAll();
            await Shot(shot + "-all");
        }
        await SelectNode(map, index);
        Check(Branch == original, "仅预览节点不应执行回溯");
        if (shot != null)
        {
            map.CenterOn(index);
            Move(map.GetGlobalTransformWithCanvas() * map.NodeCenter(index), false, dialog);
            for (int step = 0; step < 10 && map.Zoom < .9f; ++step)
            {
                Pointer(true, dialog, MouseButton.WheelUp);
                Pointer(false, dialog, MouseButton.WheelUp);
            }
            Check(map.SelectedIndex == index, "放大历史片段不应改变回溯目标");
            await Shot(shot);
        }
        Press(dialog.GetOkButton());
        await Settled("回溯");
        Check(Branch == index, "未回到指定节点");
    }
    private Vector2 _cursor;
    private async Task RightClickAt(Control target, bool doubleClick = false)
    {
        Move(target.GetGlobalTransformWithCanvas() * (target.Size * .5f), false);
        await Frame();
        foreach (bool pressed in new[] { true, false })
            _viewport.PushInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Right, ButtonMask = pressed ? MouseButtonMask.Right : 0,
                Pressed = pressed, DoubleClick = pressed && doubleClick, Position = _cursor, GlobalPosition = _cursor
            }, true);
        await Frame();
    }

    private async Task Delay(double time) => await ToSignal(GetTree().CreateTimer(time), SceneTreeTimer.SignalName.Timeout);
    private void Move(Vector2 to, bool held, Viewport? surface = null)
    {
        (surface ?? _viewport).PushInput(new InputEventMouseMotion { Position=to, GlobalPosition=to, Relative=to-_cursor,
            ButtonMask=held ? MouseButtonMask.Left : 0 }, true);
        _cursor = to;
    }

    private void Pointer(bool pressed, Viewport? surface = null, MouseButton button = MouseButton.Left) =>
        (surface ?? _viewport).PushInput(new InputEventMouseButton {
            Position=_cursor, GlobalPosition=_cursor, ButtonIndex=button, Pressed=pressed, Factor=1,
            ButtonMask=pressed && button == MouseButton.Left ? MouseButtonMask.Left : 0 }, true);

    private async Task DragShieldTo(UnitSlot receiver)
    {
        var tile = Tile(Card("TA-006"));
        Move(tile.GetGlobalTransform() * (tile.Size * .5f), false);
        await Delay(.15);
        Pointer(true);
        await Frame();
        Move(_cursor + Vector2.Up * 35, true);
        await Frame();
        Check(_viewport.GuiIsDragging(), "未能开始拖牌");
        Move(receiver.GetGlobalRect().GetCenter(), true);
        await Frame();
        Pointer(false);
        await Frame(); await Frame();
        await Settled("实拖重甲");
        Move(new Vector2(30,15), false);
    }

    private async Task Shot(string name, double settle = .24)
    {
        const string prefix = "--relief-shots=";
        var arg = OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith(prefix, StringComparison.Ordinal));
        if (arg == null) return;
        if (settle > 0) await ToSignal(GetTree().CreateTimer(settle, ignoreTimeScale:true), SceneTreeTimer.SignalName.Timeout);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = _viewport.GetTexture().GetImage();
        Check(image.SavePng(System.IO.Path.Combine(arg[prefix.Length..], name + ".png")) == Error.Ok, "截图失败");
    }
}
