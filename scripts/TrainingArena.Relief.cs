using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class TrainingArena
{
    private ReliefChapter? _relief;
    private bool _reliefShuffle;
    private int _dealSeed;
    private string? _reliefAction;
    private string _route = "";
    private int _defenses, _lastDefender = -1;
    // 在回合开始时记住敌方首攻目标。中途出牌只更新预告，保留最初遭遇危险的同伴。
    private int _watchTarget = -1;
    private UnitState Courier => _allies[2].Unit!;
    private const string Crossing = "军令在途";

    // 三人的状态、费用和所有牌区由同一份 BattleSave 管理。额外记录已经见证的接防和战况。
    private sealed record ReliefPoint(ReliefMoment Moment, string Label, string ThreatName,
        int WatchTarget, int LastDefender, (int Turn, string Entry)[] Logs, Journey Story, int Seed, string Changes);
    private ReliefMomentBuilder _moment = new();
    private readonly List<ReliefPoint> _points = [];
    private int _branch = -1;

    private void SetReliefUnits()
    {
        var chapter = _relief!;
        if (_carry is { } previous)
        {
            PlaceSurvivors(previous);
            _carry = null;
            return;
        }
        _points.Clear();
        _branch = -1;
        _route = Crossing;
        var guard = _enemies[0].Unit!;
        guard.Hp = guard.MaxHp = chapter.GuardHp;
        guard.Attack = chapter.GuardAttack;
        var statue = _enemies[1].Unit!;
        statue.Hp = statue.MaxHp = chapter.StatueHp;
        statue.Attack = chapter.StatueAttack;
        UnitState Post(int index, HeroDefinition definition, int start)
        {
            var unit = CreatePlayerHero(definition).Deploy();
            unit.Hp = Math.Clamp(start, 1, unit.MaxHp);
            _allies[index].SetUnit(unit);
            return unit;
        }
        var iron = Post(0, FindHero("hero_role_1")!, chapter.IronStart);
        var priest = Post(1, FindHero("hero_role_4")!, chapter.PriestStart);
        var courier = Post(2, chapter.Courier, chapter.CourierStart);
        _leaderId = priest.Id;
        _leaderTurns = ((HeroDefinition)priest.Definition).CustomValue("leader_duration", 0).AsInt32();
        _battleInfo.SetPressedNoSignal(false);
        var warder = (MonsterDefinition)guard.Definition;
        var regent = (MonsterDefinition)statue.Definition;
        _openingStats = $"荆铁 {iron.MaxHp}→{iron.Hp}　神无月 {priest.MaxHp}→{priest.Hp}　传令兵 {courier.MaxHp}→{courier.Hp}";
        _changes = $"初始生命　{_openingStats}。上限不变，神无月任队长。\n" +
            $"门卫生命 {warder.max_hp}→{guard.MaxHp}，攻击 {warder.attack}→{guard.Attack}。圣像生命 {regent.max_hp}→{statue.MaxHp}，攻击 {regent.attack}→{statue.Attack}。\n" +
            $"三人共用 {chapter.Deck.Length} 张牌，每轮 {chapter.ActionPoints} AP，抽 {chapter.DrawCount} 张。本场不应用研发加成，敌方不抽锦囊。";
    }

    private void BeginRelief()
    {
        if (_act > 1) { StartNextEncounter(); return; }
        AddLog("[color=ffda95]本场独立参数[/color] " + _changes);
        BattleHint = "北门第三夜　·　护送换防令";
        _watchTarget = FirstThreat()?.Target.SlotIndex ?? -1;
        PlayReliefArrival((ScoutId,"天亮前得把令送到钟楼！"),(IronId,"站到我盾后面。"));
        SaveReliefPoint("第三夜 · 换防令到了");
        RefreshReliefHud();
    }

    private void Speak(int index, string text, bool urgent = false)
    {
        var slot = _allies[index];
        if (slot.Unit is not { Alive: true } unit) return;
        _moment.Quote(unit.Name,text);
        _speech.Say(slot, text, urgent);
        AddLog($"[color=8cebdd]{unit.Name}[/color]　{text}");
    }

    // 对白读已经结算的攻守结果，不改选敌、伤害、目标或牌区。
    private void RecordReliefAttack(bool ai, PassiveEventContext attack, UnitSlot from, UnitSlot to, int damage, int counter)
    {
        if (_act>1) { LaterStrike(ai,from,to,damage,counter,attack); return; }
        var a = from.Unit!;
        var d = to.Unit!;
        if (!ai)
        {
            _moment.Strike(false, a, d, damage, counter);
            _reliefAction = $"{a.Name}普攻 → {d.Name}";
            if (a == Courier && a.Alive && !d.Alive && to == _enemies[0])
            {
                _journey = _journey with { ScoutBreak = true };
                _route = "斥候破阵";
                Speak(2, "门开了！我来守。", true);
                Speak(0, counter > 0 ? "你的手还在流血。" : "好。你守左边。");
            }
            else if (a == Courier && counter > 0 && a.Alive)
                Speak(2, "信还在，没沾血。");
            else if (to == _enemies[0] && !d.Alive && Courier.Alive)
                Speak(2, "我往里跑。别关门！");
            return;
        }
        // 首攻转移或后续背刺真正改向才算。若原目标已经倒下，改打别人不能记作救援。
        int original = _watchTarget >= 0 ? _watchTarget : attack.AttackTargetSlot;
        _watchTarget = -1;
        var ally = original != to.SlotIndex ? _allies[original].Unit : null;
        _moment.Strike(true, a, d, damage, counter, ally is { Alive: true } ? ally : null);
        if (ally is { Alive:true } protectedUnit)
        {
            if (to.SlotIndex is 0 or 1)
            {
                _defenses |= 1 << to.SlotIndex;
                _lastDefender = to.SlotIndex;
            }
            _reliefAction = $"{d.Name}替{protectedUnit.Name}接防";
            AddLog($"[color=ffda95]接防[/color] {d.Name}替{protectedUnit.Name}接下{a.Name}的普攻，损失 {damage} 生命。");
            Speak(to.SlotIndex, to.SlotIndex switch
            {
                0 => "听好。敲两声，就换防。",
                1 => damage == 0 ? "没事。你看，手没抖。" : "它转向我了。快走。",
                _ => "你守了三夜，该轮到我了。"
            }, true);
            if (protectedUnit == Courier && _route == Crossing)
                _route = to.SlotIndex == 1 ? "月下掩护" : d.TauntTurns > 0 ? "引敌开路" : "盾下送令";
        }
        else if (d == Courier && d.Alive)
        {
            _route = "带伤送令";
            Speak(2, damage == 0 ? "甲挡住了！" : "还能跑。把门撑住！");
        }
    }

    private void RecordReliefSkill(UnitState unit, int skill)
    {
        if (unit.Id==FanId)
        {
            _moment.Skill(unit,"血价");
            Address(FanId,"多借一分力，就多还一分血。");
            SaveReliefPoint("椿偶 · 血价");
            return;
        }
        if (unit.Id==IronId)
        {
            _moment.Skill(unit, "嘲讽");
            Speak(0, "看这里。我才是守将。");
            SaveReliefPoint("荆铁 · 嘲讽");
            return;
        }
        var target = _enemies[_enemyIndex].Unit!;
        var name = skill == 0 ? "削弱标记" : "共衰";
        _moment.Skill(unit, name, target, link: skill == 1);
        if (skill == 0 && target == _enemies[0].Unit && MessengerAlive)
            Speak(1, "他的剑慢了。趁现在。");
        else if (skill == 1) Speak(1, "离我越近，越握不住剑。");
        SaveReliefPoint($"神无月 · {name} → {target.Name}");
    }

    private void ReliefCardPlayed(CardInstance card, UnitState? target, int? previousHp, bool cancelled)
    {
        _moment.Play(card, target, previousHp, cancelled);
        _reliefAction = card.Definition.display_name + (target == null ? "" : " → " + target.Name);
        if (cancelled) return;
        if (_act>1)
        {
            switch (card.Definition.design_code)
            {
                case "TA-010" when target?.Id==FanId: Address(FanId,"两刀。留意第二次反伤。"); break;
                case "TA-023": Address(PriestId,"线断了。你疼，我也疼。"); break;
                case "TA-017": Address(ScoutId,"下一张主动牌，能省一点。"); break;
                case "TA-008": Address(PriestId,"今晚欠的，天亮再还。"); break;
                case "TP-010": Address(IronId,_act==3 ? "笼子拦不住锦囊。" : "这轮它们挥不了剑。"); break;
                case "TA-002" when target?.Id==ScoutId: Address(ScoutId,"下次点名，念我的名字吧。"); break;
                case "TA-003" when target?.Id==PriestId: Address(PriestId,"这回，轮到我被照顾了。"); break;
                case "TP-025": Address(FanId,"替身只够挡一回。"); break;
            }
            return;
        }
        switch (card.Definition.handler_key)
        {
            case "APPLY_SHIELD" when target == Courier:
                Speak(2, "信封也要裹上吗？");
                Speak(0, "先护住你自己。");
                break;
            case "HEAL_PERCENT" when target == Courier && target.Hp > previousHp:
                Speak(1, "过来。只碰一下就好。");
                Speak(2, "我能握住剑了！");
                break;
            case "HEAL_PERCENT" when target == _allies[0].Unit && target != null &&
                 previousHp * 5 <= target.MaxHp * 2 && target.Hp * 5 > target.MaxHp * 2:
                Speak(0, "别再治了。甲要松了。");
                Speak(1, "那就让我接下一剑。");
                break;
            case "DEAL_DAMAGE" when target == _enemies[0].Unit && target?.Alive == true &&
                CanAttack(Courier) && PreviewHpDamage(target, BattleRules.CalculateAttackValue(Courier, target)) >= target.Hp:
                Speak(2, "他抬剑时，左边有空隙！");
                break;
            case "SELECT_FROM_PILES" when _deck.Hand.Any(c => c.Definition.handler_key == "REDIRECT_ATTACK") && _defenses == 1:
                Speak(1, "听见了。两声，换我。", true);
                break;
            case "STAR_UP" when target == Courier:
                Speak(2, "我的名字也在轮值簿上了？");
                break;
        }
    }

    private void ResolveReliefDeaths()
    {
        if (_battle.IsFinished) return;
        if (_act>1) { ResolveLaterDeaths(); return; }
        if (!Courier.Alive && !_journey.CourierLossReported)
        {
            _journey = _journey with { CourierLossReported = true };
            _route = Present(_journey.OrderHolder) ? "带令接防" : "未送达的军令";
            Speak(_allies[0].Unit!.Alive ? 0 : 1, "……把他的名字写下来。", true);
            AddLog("[color=ffd28e]传令兵倒下。[/color] 仍可击破圣像，也可从战局树回到这次攻击前。");
        }
        if (_defenses == 3 && _allies.Take(3).All(slot => slot.Unit?.Alive == true))
        {
            _journey = _journey with { Crossed=true };
            _route = "双人岗哨";
            _battle.EndBattle(BattleOutcome.PlayerVictory);
        }
        else if (_allies.Any(s => s.Unit?.Alive == true) && _enemies[1].Unit is { Alive: false })
        {
            if (_route == Crossing) _route = "北门换防";
            _battle.EndBattle(BattleOutcome.PlayerVictory);
        }
    }

    private void BeforeReliefDraw()
    {
        _reliefAction = _reliefAction == null ? $"抽牌 · {_route}" : _reliefAction + " · 抽牌";
        _battle.ResetRandom(unchecked(_dealSeed + _turn));
        _watchTarget = FirstThreat()?.Target.SlotIndex ?? -1;
    }

    private void AfterReliefDraw(IReadOnlyList<CardInstance> drawn)
    {
        _moment.Draw(drawn);
        if (_act > 1)
        {
            if (_turn >= _rules.RoundLimit-1)
            {
                var watcher = _allies.FirstOrDefault(s=>s.Unit?.Alive==true);
                if (watcher != null) Speak(watcher.SlotIndex,_turn==_rules.RoundLimit ? "最后一轮。来不及再等了！" : "还有两轮。抓紧！");
            }
            else if (_act==2 && drawn.Any(c=>c.Definition.design_code=="TA-005"))
                Address(Present(ScoutId)?ScoutId:FanId,"先倒下的那个，决定我们走哪条路。");
            else if (_act==3 && drawn.Any(c=>c.Definition.design_code=="TA-013"))
                Address(Present(PriestId)?PriestId:IronId,"《侦查》能找回弃掉的牌。");
            return;
        }
        if (_defenses == 1 && drawn.Any(c => c.Definition.handler_key == "SELECT_FROM_PILES") &&
            _deck.DiscardPile.Any(c => c.Definition.handler_key == "REDIRECT_ATTACK"))
            Speak(1, "我靠近你，你也会变弱。");
        else if (_defenses == 2 && _watchTarget == 1 && _allies[0].Unit is { Alive:true } iron &&
            ReliefSkillReady(iron) && FirstThreat() is { } hit && FatalFirstHit(hit))
            Speak(0, "神无月，退到盾后。换我。");
        else if (Courier.Alive && drawn.Any(c => c.Definition.design_code == "TP-004") && Courier.Hp <= _relief!.StatueAttack)
            Speak(2, "要是我倒了，先把信送进去。");
    }

    private void EndRelief()
    {
        if (!_restoringPoint)
        {
            _reliefAction ??= "敌方回合";
            if (_act==1 && _battle.Outcome==BattleOutcome.PlayerVictory && _journey.Crossed)
            {
                bool ironLast = _lastDefender==0;
                Speak(0, ironLast ? "盾下还有地方。靠过来。" : "……轮到你了。", true);
                Speak(1, ironLast ? "那你把盾分我一半。" : "好重。你就这么举了三天？", true);
            }
            else if (!FinalScene)
            {
                var survivor = _allies.First(s=>s.Unit?.Alive==true);
                Speak(survivor.SlotIndex,_act==2 ? (_journey.Ledger?"名字都在。去钟楼！":"门开了！扶伤员走。") :
                    MessengerAlive ? "书库里还有人！" : "他的那一班，我替他守。",true);
            }
            else if (_battle.Outcome==BattleOutcome.PlayerVictory)
            {
                if (DisplayServer.GetName() != "headless") AudioManager.Instance?.PlaySfx(GameSfx.RingBell);
                if (MessengerAlive) Address(ScoutId,"最后一次点名。我来念。",true);
                else Address(Present(IronId)?IronId:Present(PriestId)?PriestId:FanId,"留个位置。给送信的那孩子。",true);
            }
        }
        ShowChapterResult();
        RefreshAll();
    }
}
