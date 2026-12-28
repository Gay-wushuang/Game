using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class TrainingArena
{
    // 跨战只携带真实战果。每幕保存各自的一份记录，改走旧路线不会继承未来的分支。
    private sealed record Journey(int Act = 1, bool Crossed = false, bool ScoutBreak = false,
        bool Ledger = false, bool Joined = false, bool Rescued = false, bool Test = false,
        string OrderHolder = ScoutId, bool CourierLossReported = false, bool OrderDelivered = false);
    private Journey _journey = new();
    private int _act => _journey.Act;
    private BattleSave? _carry;
    private bool _restoringPoint;
    private bool _endingSaved;
    private const string IronId = "hero_role_1", PriestId = "hero_role_4", ScoutId = "relief_courier", FanId = "hero_role_2";
    private bool FinalScene => _act == 3 || _battle.Outcome != BattleOutcome.PlayerVictory;
    private static string ActHeading(int act) => $"第{("一二三"[act-1])}战 · {ReliefChapter.ActName(act)}";
    private bool Present(string id) => _allies.Any(s => s.Unit is { Alive:true } u && u.Id==id);
    private bool MessengerAlive => Present(ScoutId);
    private int LivingSlot(string id) => _allies.FindIndex(s=> s.Unit is { Alive:true } u && u.Id==id);

    private void Address(string id, string words, bool urgent=false)
    {
        int index = LivingSlot(id);
        if (index >= 0) Speak(index,words,urgent);
    }

    private void PrepareReliefReset()
    {
        if (_carry == null) _journey = new();
        _scenario = _relief!.Scenario(_act,_journey.Ledger);
        SetReliefBackdrop();
        _chapterResult.Hide();
        _arrival?.Skip();
        _speech.Clear();
        _moment = new();
        _reliefAction = null;
        _defenses = 0;
        _watchTarget = _lastDefender = -1;
        _endingSaved = false;
        ResetReliefCoach();
    }

    private void AdvanceChapter()
    {
        if (_resolvingAction || _activePoses>0 || !_battle.IsFinished) return;
        if (FinalScene)
        {
            if (_journey.Test)
            {
                RestoreReliefPoint(_reliefTestReturn);
                return;
            }
            if (!_endingSaved && !ReliefProgress.Complete(_route))
            {
                BattleHint = "结局仍未写入档案，可重试或从设置离开。";
                return;
            }
            LeaveChapter();
            return;
        }
        // 再次从同一战报出发时使用同一副牌序，保留全部旧画格。
        _carry = _points[_branch].Moment.Save;
        _journey = _journey with { Act = _act+1, OrderDelivered = _act == 2 && Present(_journey.OrderHolder) };
        ResetTraining();
    }

    private void LeaveChapter()
    {
        var target = ReliefSession.Story ? SceneRouter.Scenes.MainMenu : SceneRouter.Scenes.Prepare;
        ReliefSession.Clear();
        SceneRouter.Instance.ReturnTo(target);
    }

    private void PlaceSurvivors(BattleSave prior)
    {
        var book = _relief!;
        int rest = book.RestHp + (_act==3 && !_journey.Ledger ? book.ShortcutHp : 0);
        for (int i=0; i<prior.PlayerSlots.Count; i++)
        {
            if (prior.PlayerSlots[i] is not { } old || FindHero(old.DefinitionId) is not { } def) continue;
            // 以英雄定义和已领取的成长重新部署。临时增攻、沉默、绑定和护盾只在原战斗生效。
            var next = CreatePlayerHero(def).Deploy();
            next.Star = old.Star;
            next.Exp = old.Exp;
            if (old.StarRewards != null)
                foreach (var (tier,reward) in old.StarRewards)
                {
                    next.StarRewards[tier]=reward;
                    next.Attack += reward.Attack;
                    next.MaxHp += reward.MaxHp;
                }
            if (next.Star >= 6) next.Type = "无职业";
            next.Hp = old.Hp <= 0 ? 0 : Math.Min(next.MaxHp,old.Hp+rest);
            next.DeathHandled = next.Hp == 0;
            _allies[i].SetUnit(next);
        }
        if (!_journey.Joined)
        {
            _heroBag.Add(CreatePlayerHero(FindHero(FanId)!));
            _battle.SetReserveHeroCount("player",_heroBag.Count);
        }
        if (Present(PriestId))
        {
            _leaderId = PriestId;
            _leaderTurns = FindHero(PriestId)!.CustomValue("leader_duration",0).AsInt32();
        }
        else _leaderId = "on_watch"; // 队长已阵亡，增援不重复触发首发队长加成。
        var left = _enemies[0].Unit!;
        var right = _enemies[1].Unit!;
        SetLaterReliefEnemies(_journey, _journey.OrderDelivered, left, right);
        _route = _act==2 ? "无灯书库" : _journey.Ledger ? "携册登楼" : "沿近路登楼";
        _openingStats = string.Join("　",_allies.Where(s=>s.Unit is {Alive:true}).Select(s=>$"{s.Unit!.Name} {s.Unit.Hp}"));
        _changes = $"幸存者回复 {rest} 生命，保留站位、星级与经验。阵亡者不再入场。护盾、临时效果、技能冷却与牌组重置。\n" +
            $"入场生命　{_openingStats}。{(Present(PriestId)?"神无月担任队长。":"神无月已阵亡，本战无队长加成。")}\n" +
            $"敌方　{left.Name} {left.Hp} 生命、{left.Attack} 攻。{right.Name} {right.Hp} 生命、{right.Attack} 攻、{right.ShieldPoints} 盾。\n" +
            (_act==2 ? $"双人接防让门卫来不及架盾。若传令兵亲手击倒北门守卫，书记初始生命降低 {book.ScoutAdvantage}。"
                : $"敌方每轮抽一张防御锦囊。持令者未能抵达时，圣像有 {book.SilentShield} 点额外护盾。");
    }

    private void SetLaterReliefEnemies(Journey journey, bool orderArrived, UnitState left, UnitState right)
    {
        var book = _relief!;
        if (journey.Act == 2)
        {
            left.Hp = left.MaxHp = book.LibraryScribeHp - (journey.ScoutBreak ? book.ScoutAdvantage : 0);
            right.Hp = right.MaxHp = book.LibraryGuardHp;
            if (!journey.Crossed) right.ShieldPoints = book.LockedGateShield;
        }
        else
        {
            left.Hp = left.MaxHp = book.PursuerHp;
            right.Hp = right.MaxHp = book.BellHp;
            if (!orderArrived) right.ShieldPoints = book.SilentShield;
        }
    }

    private void StartNextEncounter()
    {
        string goal = _act == 2 ? "夺回名册，或开路救人" : "击破圣像，敲响晨钟";
        AddLog("[color=ffda95]" + ActHeading(_act) + "[/color] " + _changes);
        BattleHint = ActHeading(_act) + "　" + goal;
        _watchTarget = FirstThreat()?.Target.SlotIndex ?? -1;
        _moment.Event("转场", ReliefChapter.ActName(_act),goal,
            $"存活者回复 {_relief!.RestHp+(_act==3 && !_journey.Ledger ? _relief.ShortcutHp : 0)} 生命",
            _act==2 ? (_journey.Crossed ? "门卫未能架盾" : $"门卫带盾 {_relief.LockedGateShield}") :
                (_journey.OrderDelivered ? "换防令送达，圣像未能架盾" : $"换防令未达，圣像护盾 +{_relief.SilentShield}"));
        var first = _allies.First(s=>s.Unit is {Alive:true}).Unit!.Id;
        if (_act==2)
        {
            PlayReliefArrival(
                MessengerAlive
                    ? (ScoutId, _journey.ScoutBreak ? "我抄过这条走廊。名册就在里头。" : "名册上还有没撤走的人。")
                    : (first, Present(_journey.OrderHolder) ? "令还在。走这条廊，别惊动门卫。" : "军令丢在北门了。先找撤离的人。"),
                Present(PriestId) ? (PriestId,"别出声。里面有人在撕纸。") : (first,"等一下。前面有动静。"),
                (Present(IronId) ? IronId : first,"等等，门后有脚步。往后退！"));
        }
        else
        {
            PlayReliefArrival((first, _journey.Ledger ? "等钟响了，照名册点人。" : "伤员过桥了。就差这声钟。"),
                _journey.OrderDelivered
                    ? (_journey.OrderHolder,"令在这儿。楼梯上有人跟来了。")
                    : (Present(FanId) ? FanId : first,"听，楼梯上有人。"));
        }
        SaveReliefPoint(ActHeading(_act),arrival:true);
        RefreshReliefHud();
    }

    private void RecordReliefDeployment(UnitSlot slot)
    {
        var actor = slot.Unit!;
        _journey = _journey with { Joined = true };
        _moment.Event("部署",actor.Name+"入队",$"进入我方 {slot.SlotIndex+1} 号位",
            $"{actor.Name}　{actor.Hp} HP　攻击 {actor.Attack}");
        _moment.Focus(actor.Id);
        Speak(slot.SlotIndex,MessengerAlive ? "你带路。我来割断追兵的线。" : "他的信呢？交给我。");
        SaveReliefPoint($"{actor.Name}入队");
        RefreshReliefHud();
    }

    private void LaterStrike(bool ai,UnitSlot from,UnitSlot to,int damage,int counter,PassiveEventContext attack)
    {
        var a = from.Unit!;
        var d = to.Unit!;
        int origin = _watchTarget >= 0 ? _watchTarget : attack.AttackTargetSlot;
        var cover = ai && origin >= 0 && origin < _allies.Count && origin != to.SlotIndex &&
            _allies[origin].Unit is {Alive:true} ward ? ward : null;
        _moment.Strike(ai,a,d,damage,counter,cover);
        _reliefAction = $"{a.Name} → {d.Name}";
        if (ai)
        {
            _watchTarget = -1;
            if (cover != null)
            {
                _defenses |= d.Id switch { IronId => 1, PriestId => 2, _ => 0 };
                Speak(to.SlotIndex,"退后。轮到我了。",true);
            }
            else if (d.Alive && damage > 0 && d.Hp <= a.Attack) Speak(to.SlotIndex,"下一剑我接不住了。");
        }
        else if (a.Alive)
        {
            if (_act == 3 && to==_enemies[0] && !d.Alive) Speak(from.SlotIndex,"楼梯清了。去撞钟！");
            else if (a.Id==FanId && counter>0 && a.SkillTurns>0) Speak(from.SlotIndex,"啧。线绷得越紧，割得越深。");
            else if (_act==2 && d.Alive && _deck.Hand.Any(c=>c.Definition.design_code=="TA-005" &&
                c.CanPlay && EffectiveCost(c)<=_ap && PreviewHpDamage(d,Param(c.Definition,"damage",25))>=d.Hp))
                Speak(from.SlotIndex,"《暴力手段》够收尾了。");
        }
    }

    // 在阵亡响应（含复活）结算后才让还站着的人说话。只处理这次新倒下的同伴。
    private void MournReliefAlly(UnitState fallen)
    {
        if (fallen.Alive || (fallen.Id==ScoutId && _act==1)) return;
        var survivor = _allies.FirstOrDefault(s=>s.Unit is {Alive:true})?.Unit;
        if (survivor==null) return;
        var line = (fallen.Id,survivor.Id) switch
        {
            (IronId,PriestId) => "盾给我。她那一班，我接。",
            (PriestId,IronId) => "……说好一人半班的。",
            (ScoutId,IronId) => Present(_journey.OrderHolder) ? "军令还在。记下他的名字。" : "……把他的名字记下来。",
            (ScoutId,PriestId) => "他还没听见换班的钟呢。",
            (ScoutId,FanId) => Present(_journey.OrderHolder) ? "信还绑着。快走。" : "线断在他手边了。",
            (FanId,_) => "线断了。大家靠拢！",
            (IronId,_) => "盾留在这儿。我们接着走。",
            _ => "月杖的光灭了。跟紧我。"
        };
        Address(survivor.Id,line,true);
    }

    private void ResolveLaterDeaths()
    {
        // 待命援军可以留在场外，但不会替全灭的小队自动过关。
        if (!_allies.Any(s=>s.Unit?.Alive==true))
        {
            _battle.EndBattle(_enemies.Any(s=>s.Unit?.Alive==true) ? BattleOutcome.EnemyVictory : BattleOutcome.Draw);
            return;
        }
        if (_act==2 && _enemies.Take(2).Any(s=>s.Unit?.Alive==false))
        {
            _journey = _journey with { Ledger = _enemies[0].Unit!.Hp<=0 };
            _route = _journey.Ledger ? "夺回名册" : "近路开通";
            _battle.EndBattle(BattleOutcome.PlayerVictory);
        }
        if (_act==3 && _enemies[1].Unit is {Alive:false}) _battle.EndBattle(BattleOutcome.PlayerVictory);
    }
}
