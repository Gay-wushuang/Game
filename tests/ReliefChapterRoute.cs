using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class ReliefBattleSmoke
{
    private async Task AdvanceAct(string expect, bool watchArrival = false)
    {
        int last = Branch;
        var action = (Button)_arena.FindChild("ReliefResultAction",true,false);
        Check(_battle.IsFinished && action.Text == expect,$"战报错误 {action.Text}，应为 {expect}");
        Press(action);
        await Settled(expect);
        var arrival = Read<ReliefArrival>("_arrival");
        Check(arrival.Playing && arrival.Reveal==0 && !_arena.GetNode<HandFan>("%Hand").Visible,
            "转场先呈现无分割线的我方全景，手牌暂不入场");
        if (watchArrival)
        {
            Check(arrival.Shot.Style==BattleCameraDirector.EntranceStyle.Ambush,"书库应使用伏击预设");
            await Shot("arrival-study",0);
            int initial = Branch;
            _arena.GetNode<Button>("%EndTurnButton").EmitSignal(Button.SignalName.Pressed);
            await Frame();
            Check(Branch==initial && Read<int>("_turn")==1,"开场期间不能误结束回合");
            await WaitUntil(()=>arrival.Reveal>=.28f && arrival.Playing,"横线落下时露出书库内侧");
            Check(arrival.Reveal<1 && arrival.Shot.AllySeams is >0 and <1 &&
                arrival.Shot.AllySeam(1)<arrival.Shot.AllySeams && arrival.Shot.EnemySeams==0 &&
                arrival.Shot.EnemyOpacity==0,"横线下降期间只展开我方竖分镜，上方先露空景");
            await Shot("arrival-slice",0);
            await WaitUntil(()=>arrival.Shot.EnemySeams>0,"敌方竖线与敌人同时切入");
            Check(arrival.Reveal==1 && arrival.Shot.EnemySeams==1 && arrival.Shot.EnemyOpacity==1 &&
                arrival.Shot.Impact>0 && arrival.PanelReveal==0,"伏击落线时敌方直接入画，短停后才收稳");
            await WaitUntil(()=>arrival.PanelReveal>=.36f,"斜向竖分镜切开，镜头推近敌人");
            Check(arrival.Playing && arrival.Reveal==1 && arrival.Shot.EnemySeams>0 &&
                arrival.Shot.EnemyOpacity>0 && !_arena.GetNode<HandFan>("%Hand").Visible,
                "敌方随分镜入画，镜头定位期间不应发牌");
            await Shot("arrival-focus",0);
            await WaitUntil(()=>!arrival.Playing,"正常播放至战斗");
        }
        else
        {
            Escape(_viewport);
            await WaitUntil(()=>!arrival.Playing,"跳过转场");
        }
        await WaitUntil(()=>_arena.GetNode<HandFan>("%Hand").DealProgress>=1,"手牌入场");
        Check(!_battle.IsFinished && !action.IsVisibleInTree() && Branch > last && Read<int>("_turn")==1, "跨战丢失分支或战斗未启动");
    }

    private async Task Strike(UnitSlot actor, UnitSlot target)
    {
        int last = Branch;
        Pick(actor); Pick(target); Pick(target);
        await Settled(actor.Unit!.Name+"出手");
        Check(Branch>last,$"{actor.Unit!.Name}没有完成一次普攻");
    }

    private async Task CheckChapter(int gate,int fallen)
    {
        var allies = Slots("%AllyRow");
        var enemies = Slots("%EnemyRow");
        var fan = allies[4];
        var scribe = enemies[0];
        var guardian = enemies[1];
        await AdvanceAct("进入书库", watchArrival:true);
        int library = Branch;
        Check(guardian.Unit is { Id:"archive_warder", ShieldPoints:0 } && scribe.Unit is { Id:"archive_scribe",Hp:70 } &&
            allies[2].Unit?.Hp == 17 && _arena.RequiresHeroDeployment(),"接防与斥候破阵没有带入书库");
        await Delay(.4);
        float EyeHeight(UnitSlot slot)
        {
            var sprite = slot.GetNode<TextureRect>("%CharacterSprite");
            var hero = (HeroDefinition)slot.Unit!.Definition!;
            return sprite.GlobalPosition.Y + sprite.Size.Y * hero.portrait_eye_y;
        }
        Check(Mathf.Abs(EyeHeight(allies[1])-EyeHeight(allies[0])) < allies[0].Size.Y*.2f,
            "书库分镜应按实际可见轮廓取景，微透明边缘不应把神无月推到手牌后");
        await Shot("library");
        Check(Read<Control>("_openingTarget")==_arena.GetNode<Button>("%HeroBag") &&
            Read<Label>("_exitTag").Text.Contains("10") && Read<Label>("_ledgerTag").Text.Contains("名册"),
            "书库应显示待命英雄与两条路线的实际收益");
        ClickCard(Card("TA-023"));
        Check(Read<Label>("_lesson").Text.Contains("尚无绑定") && Read<Control?>("_openingTarget")==null,
            "未施放共衰时不应提示直接断开绑定，也不应继续指向援军");
        Escape(_viewport);
        // 不出牌也不放援军，保留误判和挨打的后果。
        await EndTurn();
        Check(Read<int>("_turn")==2 && _arena.RequiresHeroDeployment() && fan.Unit==null, "引导不应强迫部署");
        await Restore(library);
        var bag = Read<List<HeroCardInstance>>("_heroBag");
        _arena.SelectHero(bag.Single());
        await Frame();
        Check(Read<Control?>("_openingTarget")==null && Read<Label>("_lesson").Text.Contains("空格"),
            "选中椿偶后应将注意力转向部署空位");
        Pick(fan);
        await Settled("部署在第五格");
        Check(fan.Unit is { Id:"hero_role_2",Alive:true } && !_arena.RequiresHeroDeployment(), "部署或战局树记录错误");
        await Shot("fan-arrives");
        Check(EyeHeight(fan) < fan.GlobalPosition.Y + fan.Size.Y*.45f, "椿偶的牵线将眼睛挤到名条下方");
        int deployed = Branch;
        await Restore(library);
        Check(_arena.RequiresHeroDeployment() && fan.Unit==null,"部署回溯未还原待命");
        await Restore(deployed);
        Check(fan.Unit?.Id=="hero_role_2" && !_arena.RequiresHeroDeployment(),"重进分支未还原第五格");
        ClickCard(Card("TA-002"));
        Pick(fan); Pick(fan);
        var star = _arena.GetNode<ConfirmationDialog>("%StarChoiceDialog");
        await WaitUntil(()=>star.Visible,"选择升星强化");
        Press(star.GetOkButton());
        await Settled("升星");
        Check(fan.Unit!.Star==1 && fan.Unit.Attack>20,"椿偶未升星");
        int growth = fan.Unit.Attack;
        await SetPassive("TP-010");
        Check(Read<Label>("_forecast").Text.Contains("囚笼"),"盖好囚笼后仍预报敌方普攻");
        int fork = Branch;
        async Task LibraryRoute(UnitSlot target)
        {
            // 一星不再暴增 25 攻。用血价覆盖两次普攻，配合直伤击破门卫。
            await UseFirstSkill(fan);
            await Strike(fan,target);
            await EndTurn();
            Check(!allies.Any(s=>s.Unit?.Hp==0) && Player.Hand.Any(c=>c.Definition.design_code=="TA-005"),"囚笼/抽牌失败");
            await PlayOn("TA-005",target);
            if (!_battle.IsFinished) await Strike(fan,target);
            Check(_battle.Outcome==BattleOutcome.PlayerVictory,"未按优先击破的目标结束书库战");
        }
        await LibraryRoute(guardian);
        int shortPath = Branch;
        Check(Read<string>("_route")=="近路开通","书库未按击破门卫分流");
        int hp = allies[0].Unit!.Hp;
        await AdvanceAct("登上钟楼");
        Check(enemies[0].Unit?.Id=="archive_scribe" && allies[0].Unit!.Hp==hp+18 &&
            fan.Unit!.Attack==growth && fan.Unit.Star==1,"近路治疗、追兵或升星没有跨战保留");
        await Restore(fork);
        Check(_arena.GetNode<TextureRect>("BackgroundLayer/AcademyBackground").Texture.ResourcePath.EndsWith("archive.png"),
            "跨战回溯未恢复书库背景");
        Check(enemies[0].Unit?.Hp==70 && enemies[1].Unit?.Hp==96 && _battle.Passives.Count==1 && fan.Unit!.Star==1,
            "跨战回溯未恢复书库");
        await LibraryRoute(scribe);
        Check(Read<string>("_route")=="夺回名册","先击破书记未抢下名册");
        await Shot("ledger");
        hp = allies[0].Unit!.Hp;
        await AdvanceAct("登上钟楼");
        Check(enemies[0].Unit?.Id=="archive_warder" && allies[0].Unit!.Hp==hp+8 &&
            enemies[1].Unit is { Id:"archive_regent",ShieldPoints:0 } && fan.Unit!.Attack==growth,"名册线、生命或追兵错误");
        await Delay(.45);
        await Shot("bell");
        Check(Read<Label>("_lesson").Text.Contains("每轮"),"进入钟楼时应提醒敌方可以使用锦囊");
        int tower = Branch;
        // 第一回合需要两人集火追兵。
        await Strike(allies[0],enemies[0]);
        await UseFirstSkill(fan);
        await Strike(fan,enemies[0]);
        Check(enemies[0].Unit!.Hp==0 && !_battle.IsFinished,"先清追兵不应直接获胜");
        await PlayOn("TA-005",enemies[1]);
        await SetPassive("TP-025");
        await EndTurn();
        Check(_battle.EnemyDeck.DiscardPile.Count>0 || _battle.Passives.Any(p=>p.OwnerId=="ai"),"钟楼敌人没有打出锦囊");
        for (int i=0; i<8 && !_battle.IsFinished; i++)
        {
            bool Has(string code) => Player.Hand.Any(c=>c.Definition.design_code==code);
            if (Has("TP-010")) await SetPassive("TP-010");
            if (Has("TA-005")) await PlayOn("TA-005",enemies[1]);
            if (!_battle.IsFinished && allies[0].Unit?.Alive==true) await Strike(allies[0],enemies[1]);
            if (!_battle.IsFinished && fan.Unit?.Alive==true) await Strike(fan,enemies[1]);
            if (!_battle.IsFinished) await EndTurn();
        }
        string ending = Read<string>("_route");
        Check(_battle.Outcome==BattleOutcome.PlayerVictory && ReliefProgress.Endings.Contains(ending), $"终局未收录 {ending}");
        await Shot("chapter-ending");
        int complete = Branch;
        await Restore(shortPath,"chapter-tree", map => {
            Check(map.Moments[gate].Act==1 && map.Moments[gate].Parent>=0 && map.Moments[library].Parent==gate &&
                map.Moments[tower].Act==3 && map.Moments[complete].Act==3,"战局树未衔接完整章节");
        });
        await AdvanceAct("登上钟楼");
        Check(enemies[0].Unit?.Id=="archive_scribe","返回旧战报后追兵被未来路线覆盖");
        await Restore(complete);
        Check(_battle.IsFinished && Read<string>("_route")==ending && ReliefProgress.Endings.Count==1,"重进终局重复结算");
        int handedOff = await HandOffBeforeLoss();
        await CostlyWin(handedOff, orderPreserved:true);
        await CostlyWin(fallen);
        CheckOutcomes();
        GD.Print($"RELIEF_CHAPTER_OK {ending}");
    }

    // 从真实的第一轮空过路线继续，援军复用传令兵的空位也不能把换防令送到钟楼。
    private async Task CostlyWin(int fallen, bool orderPreserved = false)
    {
        if (Branch != fallen) await Restore(fallen);
        var allies = Slots("%AllyRow");
        var iron = allies[0];
        var fan = allies[2];
        var enemies = Slots("%EnemyRow");
        var idol = enemies[1];
        bool Has(string code) => Player.Hand.Any(c=>c.Definition.design_code==code);
        for(int i=0; i<7 && !_battle.IsFinished; i++)
        {
            if (Has("TA-005")) await PlayOn("TA-005",idol);
            if (!_battle.IsFinished && iron.Unit is { Alive:true }) await Strike(iron,idol);
            if (!_battle.IsFinished) await EndTurn();
        }
        Check(_battle.Outcome==BattleOutcome.PlayerVictory,"减员后也应能击破圣像");
        await AdvanceAct("进入书库");
        Check(fan.Unit?.Alive!=true && enemies[0].Unit!.Hp==82 && idol.Unit!.ShieldPoints==12,"减员路线的书库开局错误");
        _arena.SelectHero(Read<List<HeroCardInstance>>("_heroBag").Single());
        await Frame();
        Pick(fan);
        await Settled("援军填补第三格");
        Check(fan.Unit?.Id=="hero_role_2","未能补位");
        ClickCard(Card("TA-002")); Pick(fan); Pick(fan);
        var star = _arena.GetNode<ConfirmationDialog>("%StarChoiceDialog");
        await WaitUntil(()=>star.Visible,"减员路线升星");
        Press(star.GetOkButton());
        await Settled("援军成长");
        await SetPassive("TP-010");
        await Strike(fan,enemies[0]);
        await EndTurn();
        await PlayOn("TA-005",enemies[0]);
        if (!_battle.IsFinished) await Strike(fan,enemies[0]);
        await AdvanceAct("登上钟楼");
        Check(idol.Unit!.ShieldPoints==(orderPreserved ? 0 : 20) && fan.Unit?.Id=="hero_role_2",
            "圣像护盾应取决于实际持令者，援军补位不能代替交接");
        if (orderPreserved)
        {
            Check(Read<Label>("_orderResult").Text.Contains("军令已到"),"结局前的战场证据未反映军令送达");
            await Shot("story-order-arrival");
            GD.Print("RELIEF_ORDER_OK");
            return;
        }
        for (int i=0; i<9 && !_battle.IsFinished; i++)
        {
            if (Has("TP-010")) await SetPassive("TP-010");
            if (Has("TA-005")) await PlayOn("TA-005",idol);
            if (!_battle.IsFinished && iron.Unit is { Alive:true }) await Strike(iron,idol);
            if (!_battle.IsFinished && fan.Unit is { Alive:true }) await Strike(fan,idol);
            if (!_battle.IsFinished) await EndTurn();
        }
        string result = Read<string>("_route");
        Check(_battle.Outcome==BattleOutcome.PlayerVictory && result.StartsWith("惨胜") &&
            ReliefProgress.Endings.Count==2 && ReliefProgress.Endings.Contains(result), $"减员结局没有独立收录 {result}");
        await Shot("costly");
        GD.Print($"RELIEF_COSTLY_OK {result}");
    }

    private async Task<int> HandOffBeforeLoss()
    {
        await Restore(0);
        var order = Read<Button>("_orderButton");
        var allies = Slots("%AllyRow");
        var iron = allies[0];
        var courier = allies[2];
        Check(order.GetParent()==courier && order.Disabled,"开局被致命锁定时不应直接交令");
        ClickCard(Card("TA-006")); Pick(courier);
        Check(order.Disabled && Branch==0,"加盾预览不应提前开放交令");
        Pick(courier);
        await Settled("用重甲打开交令机会");
        Check(!order.Disabled && courier.Unit!.ShieldPoints>0,"重甲结算后应开放交令");
        await Restore(0);

        await UseFirstSkill(iron);
        Check(order.Visible && !order.Disabled,"荆铁引走敌人后应出现交令机会");
        int before = Branch;
        int ap = Read<int>("_ap");
        Press(order);
        Pick(iron);
        Check(order.GetParent()==courier && Branch==before && Read<int>("_ap")==ap,
            "预览交令不应移动军令或扣点");
        await Shot("story-order-preview");
        await RightClickAt(iron);
        Check(!Read<bool>("_choosingOrder") && Branch==before,"右键应能取消交令预览");
        Press(order); Pick(iron); Pick(iron);
        await Settled("交接军令");
        int handed = Branch;
        Check(handed!=before && order.GetParent()==iron && Read<int>("_ap")==ap-1,"交令没有移动军令或支付行动点");
        await Shot("story-order-handoff");
        await Restore(before);
        Check(order.GetParent()==courier && Read<int>("_ap")==ap,"回溯没有还原军令和行动点");
        await Restore(handed, inspect:map =>
        {
            var node = map.Moments[handed];
            Check(node.Kind=="交接" && node.Changes.Any(text=>text.Contains("传令兵 → 荆铁")),
                "军令交接没有被记录进战局树");
        });
        Check(order.GetParent()==iron,"重新进入交令分支没有恢复持令者");

        for (int rounds=0; rounds<4 && courier.Unit!.Alive && !_battle.IsFinished; rounds++) await EndTurn();
        Check(courier.Unit?.Alive==false && iron.Unit?.Alive==true && !_battle.IsFinished && order.GetParent()==iron,
            "已交给荆铁的军令随传令兵一起消失，或测试未走到减员局面");
        return Branch;
    }

    private async Task CheckDeveloperGraph()
    {
        int original = Branch;
        var order = DeckOrder();
        var earned = ReliefProgress.Endings.ToArray();
        var map = await OpenMap();
        var dialog = Read<ReliefTreeDialog>("_reliefTree");
        var developer = (Button)dialog.FindChild("ReliefDeveloper",true,false);
        var endings = (OptionButton)dialog.FindChild("ReliefDeveloperEndings",true,false);
        Check(!developer.Visible && map.Moments.Count==1,"开发者按钮或测试分支提前显示");
        var heading = (Label)dialog.FindChild("ReliefTreeHeading",true,false);
        Move(heading.GetGlobalRect().GetCenter(),false,dialog);
        for (int click = 1; click <= 5; click++)
        {
            Pointer(true,dialog);
            Pointer(false,dialog);
            if (click < 5) Check(!developer.Visible,"开发者入口提前出现");
        }
        await Frame();
        Check(developer.Visible && !endings.Visible, "连续点击标题五次应显示开发者按钮");
        developer.ButtonPressed = true;
        Press(developer);
        await Frame();
        Check(endings.Visible && endings.ItemCount==21 && Branch==original && DeckOrder()==order,
            "总图应展示20个结局，且预览不改变战局");
        int resultItem = Enumerable.Range(1,20).Single(i=>endings.GetItemText(i)=="覆灭 · 钟下长眠");
        endings.Select(resultItem);
        endings.EmitSignal(OptionButton.SignalName.ItemSelected,(long)resultItem);
        Check(map.SelectedIndex==endings.GetItemId(resultItem) && dialog.GetOkButton().Text=="载入测试局面",
            "结局列表没有定位可载入的测试节点");
        await Shot("developer-tree");
        Press(dialog.GetOkButton());
        await Settled("载入结局测试");
        var result = (Button)_arena.FindChild("ReliefResultAction",true,false);
        Check(_battle.IsFinished && Read<string>("_route")=="覆灭 · 钟下长眠" &&
            result.Text=="返回原战局" && ReliefProgress.Endings.SequenceEqual(earned),"测试结局误入正式进度");
        await Shot("developer-ending");
        Press(result);
        await Settled("返回原战局");
        Check(!_battle.IsFinished && Branch==original && DeckOrder()==order,"测试返回时未恢复真实起手");

        map = await OpenMap();
        int library = Enumerable.Range(0,map.Moments.Count).First(i=>map.Moments[i] is
            { IsTest:true, Act:2, Outcome:BattleOutcome.Playing });
        map.LocateNode(library);
        Press(dialog.GetOkButton());
        await Settled("载入书库测试");
        Check(Read<int>("_turn")==1 && Player.Hand.Any(card=>card.Definition.design_code=="TP-010"),"书库测试手牌错误");
        await SetPassive("TP-010");
        _battle.EndBattle(BattleOutcome.EnemyVictory);
        await Settled("测试支线自然结算");
        Check(result.Text=="返回原战局" && ReliefProgress.Endings.SequenceEqual(earned),"从测试局继续游玩写入了正式结局");
        Press(result);
        await Settled("返回原战局");
        map = await OpenMap();
        developer.ButtonPressed = false;
        Press(developer);
        Check(!endings.Visible && map.Moments.All(node=>node.Title!="失守 · 书库封闭") && DeckOrder()==order,
            "关闭总图后仍显示未载入的测试节点");
        Escape(_viewport);
        await Settled("关闭战局树");
        GD.Print("RELIEF_DEVELOPER_OK");
    }

    private static void CheckOutcomes()
    {
        var lostOrder = ReliefEnding.Resolve(BattleOutcome.PlayerVictory,3,true,false,false,true,true,true,false,false,false);
        var keptOrder = ReliefEnding.Resolve(BattleOutcome.PlayerVictory,3,true,false,false,true,true,true,false,false,false,true);
        Check(lostOrder.Title==keptOrder.Title && lostOrder.Story!=keptOrder.Story,"谢幕应反映是否保住了军令");
        var results = new HashSet<string>();
        for (int mask = 0;mask<8;mask++)
        {
            var result = ReliefEnding.Resolve(mask==0?BattleOutcome.EnemyVictory:BattleOutcome.PlayerVictory,3,
                (mask&1)!=0,(mask&2)!=0,(mask&4)!=0,false,false,true,true,true,false);
            Check(results.Add(result.Title),"三人的不同存亡组合应有不同的落幕");
        }
        Check(results.Any(name=>name.StartsWith("覆灭")) && results.Any(name=>name.StartsWith("大获全胜")) &&
            results.Count(name=>name.StartsWith("惨胜"))>=4,"不同损失没有影响结局");
        // 对照三处失守/覆灭与终战全部有效布尔组合，检查每个标题均可进入且附带正文。
        var endings = new HashSet<string>();
        for(int act=1;act<=3;act++)
        foreach(bool alive in new[]{false,true})
            endings.Add(ReliefEnding.Resolve(BattleOutcome.EnemyVictory,act,alive,false,false,
                false,false,false,false,false,false).Title);
        for(int flags=1; flags<512; flags++)
        {
            bool Has(int bit) => (flags & (1<<bit))!=0;
            if (Has(4) && !Has(3) || (flags&7)==0 && !Has(4)) continue;
            var result = ReliefEnding.Resolve(BattleOutcome.PlayerVictory,3,Has(0),Has(1),Has(2),
                Has(3),Has(4),Has(5),Has(6),Has(7),Has(8));
            Check(!string.IsNullOrWhiteSpace(result.Story),"结局缺少正文");
            endings.Add(result.Title);
        }
        Check(endings.Count==20,$"结局分支有遗漏，只见到 {endings.Count} 种");
        GD.Print($"RELIEF_OUTCOMES_OK {endings.Count}");
    }
}
