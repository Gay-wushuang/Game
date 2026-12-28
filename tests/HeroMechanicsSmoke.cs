using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

// 在训练场场景中固定双方阵容和牌库。技能、普攻、伏牌和回合结算均走实战入口。
public partial class HeroMechanicsSmoke : Node
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private TrainingArena _arena = null!;
    private BattleState Battle => Read<BattleState>("_battle");
    private DeckState Player => Battle.PlayerDeck;
    private DeckState Enemy => Battle.EnemyDeck;
    private List<UnitSlot> Row(bool ai) => Read<List<UnitSlot>>(ai ? "_enemies" : "_allies");
    private int _checks;

    private T Read<T>(string name) => (T)typeof(TrainingArena).GetField(name, Private)!.GetValue(_arena)!;
    private object? InvokeArena(string name, params object[] args) =>
        typeof(TrainingArena).GetMethod(name, Private | BindingFlags.Static)!.Invoke(_arena, args);
    private Task Run(string name, params object[] args) => (Task)InvokeArena(name, args)!;
    private void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
        _checks++;
    }

    public override async void _Ready()
    {
        int code = 0;
        try
        {
            StoryRun.StartTraining();
            BattleScenarioSession.Clear();
            _arena = GD.Load<PackedScene>("res://scenes/training_arena.tscn").Instantiate<TrainingArena>();
            AddChild(_arena);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            _arena.GetNode<CheckButton>("%DummyMode").SetPressedNoSignal(false);
            await OriginalHeroes();
            await Venom();
            await Sunburn();
            await Mirage();
            await Jade();
            await TrainingDecisions();
            ArmorSelection();
            Fatigue();
            Formation();
            GD.Print($"HERO_MECHANICS_SMOKE_OK {_checks} checks");
        }
        catch (Exception ex)
        {
            GD.PushError("HERO_MECHANICS_SMOKE_FAILED " + ex);
            code = 1;
        }
        if (IsInstanceValid(_arena)) _arena.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Quit(code);
    }

    private void Formation()
    {
        HeroDefinition[] Team(params int[] roles) => roles.Select(n =>
            _arena.content.heroes.Single(h => h.character_number == n)).ToArray();
        Check(BattleRules.FormationDamage(Team(1, 2, 3, 4)) == 0 &&
              BattleRules.FormationDamage(Team(5, 6, 7, 8)) == 0, "均衡队不应改变普攻");
        Check(BattleRules.FormationDamage(Team(2, 3, 4, 8)) == 8 &&
              BattleRules.FormationDamage(Team(2, 3, 4)) == 0, "无先锋双祭司与不完整队伍补偿异常");
        var original = GameSaveManager.SelectedHeroIds.ToArray();
        try
        {
            GameSaveManager.SelectedHeroIds.Clear();
            GameSaveManager.SelectedHeroIds.AddRange(Team(1, 5, 3, 6).Select(h => h.id.ToString()));
            Reset();
            Check(Battle.RuntimeInts.GetValueOrDefault("player_formation") == -8 &&
                  Battle.RuntimeInts.GetValueOrDefault("enemy_formation") == -8, "镜像双方都应按初始四人计算");
            var actor = Place(1).Unit!;
            var defender = Place(3, true).Unit!;
            int counter = BattleRules.CalculateRetaliation(defender, actor);
            int attack = actor.Attack;
            InvokeArena("ApplyEntryBonus", actor, false);
            InvokeArena("ApplyEntryBonus", defender, true);
            Check(BattleRules.CalculateAttackValue(actor, defender) == Math.Max(0, attack - 8) &&
                  actor.Attack == attack && BattleRules.CalculateRetaliation(defender, actor) == counter,
                  "阵容修正只能影响普攻，不能改变面板和反伤");
            Check(defender.RuntimeInts.GetValueOrDefault("formation_damage") == -8,
                  "敌方入场应套用同一规则");
            actor.RuntimeInts["venom"] = 10;
            Check(BattleRules.CalculateAttackValue(actor, defender) == 0, "减攻与中毒叠加不得产生负伤害");
            _arena.GetNode<CheckButton>("%DummyMode").SetPressedNoSignal(true);
            Reset();
            Check(!Battle.RuntimeInts.ContainsKey("player_formation") && !Battle.RuntimeInts.ContainsKey("enemy_formation"),
                  "练习木桩不应继承上一局阵容修正");
        }
        finally
        {
            GameSaveManager.SelectedHeroIds.Clear();
            GameSaveManager.SelectedHeroIds.AddRange(original);
            _arena.GetNode<CheckButton>("%DummyMode").SetPressedNoSignal(false);
        }
    }

    private void Reset()
    {
        _arena.ResetTraining();
        Player.Setup([], "player");
        Enemy.Setup([], "ai");
    }

    private UnitSlot Place(int role, bool ai = false, int index = 0, int star = 0)
    {
        var slot = Row(ai)[index];
        var def = _arena.content.heroes.Single(h => h.character_number == role);
        var unit = new HeroCardInstance(def, ai ? "ai" : "player").Deploy();
        unit.Star = star;
        slot.SetUnit(unit);
        InvokeArena("SynchronizeBattleState");
        return slot;
    }

    private void Give(DeckState deck, int count, bool draw = true)
    {
        var card = _arena.content.cards.First(c => c.card_kind == CardDefinition.CardKind.Active && c.cost_mode == "FIXED");
        deck.Setup(Enumerable.Repeat(card, count), deck.OwnerId);
        if (draw) deck.Draw(count);
    }

    private void SetTrap(DeckState deck, string code)
    {
        var card = new CardInstance(_arena.content.cards.Single(c => c.design_code == code), deck.OwnerId)
        {
            Zone = CardInstance.ZoneKind.Hand
        };
        deck.Hand.Add(card);
        Check(Battle.TryPlacePassive(deck.OwnerId, 0, card) && deck.SetPassive(card), $"无法布置 {code}");
    }

    private void Points(int value)
    {
        typeof(TrainingArena).GetField("_ap", Private)!.SetValue(_arena, value);
        Battle.PlayerActionPoints = Battle.EnemyActionPoints = value;
    }

    private async Task Cast(UnitSlot actor, int skill, int target, int cost, int cooldown)
    {
        bool ai = actor.Side == "enemy";
        int before = ai ? Battle.EnemyActionPoints : Battle.PlayerActionPoints;
        int other = ai ? Battle.PlayerActionPoints : Battle.EnemyActionPoints;
        await Run("CastHeroSkill", actor, skill, target, ai);
        int paid = before - (ai ? Battle.EnemyActionPoints : Battle.PlayerActionPoints);
        Check(paid == cost && actor.Unit!.Cooldown == cooldown,
            $"{actor.Unit!.Name} 第 {skill + 1} 招费用/冷却应为 {cost}/{cooldown}，实际 {paid}/{actor.Unit.Cooldown}");
        Check(Read<int>("_ap") == Battle.PlayerActionPoints &&
              other == (ai ? Battle.PlayerActionPoints : Battle.EnemyActionPoints), "技能错扣对方行动点或界面与战斗状态不一致");
    }

    private Task<bool> Hit(UnitSlot from, UnitSlot to) =>
        (Task<bool>)InvokeArena("ResolveAttack", from, to, from.Side == "enemy", false)!;
    private Task End(bool ai) => Run("FinishTurn", Row(ai), ai ? Enemy : Player);
    private Task Open(bool ai) => Run("DrawOpeningHand", Row(ai), ai ? Enemy : Player, Row(!ai), ai ? Player : Enemy);
    private Task Start(bool ai)
    {
        InvokeArena(ai ? "TickTrainingAiSkills" : "TickStatuses");
        InvokeArena("ResetAttackFlags", Row(ai));
        return Run("TickOwnerStartStatuses", ai ? "ai" : "player");
    }
    private static int Status(UnitState u, string key) => u.RuntimeInts.GetValueOrDefault(key);

    private async Task OriginalHeroes()
    {
        Reset();
        var guard = Place(1);
        var ally = Place(3, index: 1);
        var blade = Place(2, true);
        await Cast(guard, 0, -1, 0, 4);
        await Cast(blade, 0, -1, 0, 4);
        Check(guard.Unit!.TauntTurns == 2 && blade.Unit!.SkillTurns == 2, "嘲讽或血价持续时间错误");
        int before = guard.Unit.Hp;
        Check(await Hit(blade, ally) && ally.Unit!.Hp == ally.Unit.MaxHp &&
            guard.Unit.Hp == before - (blade.Unit!.Attack + 5 + 8), "血价主动攻击未被嘲讽截击，或攻击加成不符");

        Reset();
        var scout = Place(3);
        Place(2, true);
        Give(Player, 2, false);
        Give(Enemy, 2);
        var first = Enemy.Hand[0];
        await Cast(scout, 0, -1, 1, 3);
        Check(Player.Hand.Count == 1 && Enemy.Hand.Count == 1 && Enemy.DiscardPile.Contains(first),
            "鸦之视野没有弃置敌方首张并为己方抽牌");
        Reset();
        scout = Place(3);
        var foe = Place(2, true);
        await Cast(scout, 0, -1, 1, 3);
        Check(await Hit(scout, foe) && scout.Unit!.Hp == scout.Unit.MaxHp &&
              !scout.Unit.RuntimeFlags.Contains("feather_guard"), "空手分支应只保护下一次普攻免反伤");

        Reset();
        var priest = Place(4);
        var caster = priest.Unit!;
        var victim = Place(2, true).Unit!;
        caster.Hp -= 10;
        int hp = caster.Hp, attack = victim.Attack;
        await Cast(priest, 0, 0, 0, 3);
        await Cast(priest, 1, 0, 0, 3);
        Check(victim.Attack == attack - 3 && caster.Hp == hp + 4 && caster.LinkTurns == 0,
            "神无月削弱、自疗或共用冷却错误");
        await Start(false);
        await Start(false);
        Check(victim.Attack == attack && caster.Cooldown == 1, "削弱期满后攻击未还原或冷却计时错误");
        await Start(false);
        var weakest = Place(3, index: 1).Unit!;
        weakest.Hp = 8;
        var other = Place(5, index: 2).Unit!;
        await Cast(priest, 1, 0, 0, 4);
        Check(weakest.ShieldPoints == 14 && other.ShieldPoints == 0 && caster.ShieldPoints == 0, "共衰只应给最低血比的队友加盾");
        int own = caster.Attack;
        await Start(false);
        await Start(false);
        Check(caster.Attack == own - 2 && victim.Attack == attack - 2 && caster.LinkedEnemy == -1, "共衰的双向减攻或解绑错误");
        caster.LinkTurns = 2;
        caster.LinkedEnemy = 0;
        victim.Hp = 0;
        await Run("MarkDefeated");
        Check(caster.LinkTurns == 0 && caster.LinkedEnemy == -1, "绑定不能待在空位上影响补位英雄");
    }

    private async Task Venom()
    {
        Reset();
        var slot = Place(6);
        var attacker = slot.Unit!;
        var target = Place(3, true);
        var victim = target.Unit!;
        int hp = victim.Hp;
        victim.ShieldPoints = 4;
        Points(0);
        await Cast(slot, 0, 0, 0, 0);
        Points(1);
        await Cast(slot, 0, 4, 0, 0);
        attacker.HasAttackedThisTurn = true;
        attacker.ExtraAttacksRemaining = 1;
        await Cast(slot, 0, 0, 0, 0);
        Check(victim.Hp == hp && Status(victim, "venom") == 0, "费用不足、空位或已普攻时不应穿透");
        attacker.HasAttackedThisTurn = false;
        attacker.ExtraAttacksRemaining = 0;
        await Cast(slot, 0, 0, 1, 4);
        Check(attacker.HasAttackedThisTurn && victim.Hp == hp - 12 && victim.ShieldPoints == 4 &&
              Status(victim, "venom") == 2 && BattleRules.CalculateAttackValue(victim, attacker) == victim.Attack - 2,
            "剧毒穿透应消耗普攻、造成 12 点穿盾真伤并附两层毒");
        await End(false);
        Check(victim.Hp == hp - 12 && attacker.Cooldown == 4, "施法者回合末提前结算毒伤或冷却");
        await End(true);
        Check(victim.Hp == hp - 14 && victim.ShieldPoints == 0 && Status(victim, "venom") == 2,
            "首个受害者回合末应结算两次 3 点毒伤并扣除护盾");
        await Start(false);
        Check(attacker.Cooldown == 3 && Status(attacker, "dormant") == 1 &&
              !(bool)InvokeArena("CanAttack", attacker)! && BattleRules.CalculateRetaliation(victim, attacker) == 0,
            "夜鸩下一回合未沉寂，或仍可普攻、反伤");
        await End(true);
        await Start(false);
        Check(victim.Hp == hp - 20 && Status(victim, "venom") == 0 && Status(attacker, "dormant") == 0,
            "毒伤应在受害者第二个回合末消失，沉寂应只持续一个回合");

        Reset();
        slot = Place(6, true, star: 5);
        victim = Place(3).Unit!;
        await Cast(slot, 0, 0, 1, 4);
        await Start(true);
        attacker = slot.Unit!;
        Check(Status(attacker, "dormant") == 0 && Status(attacker, "weakened") == 1 &&
              BattleRules.CalculateAttackValue(attacker, victim) == 9 && attacker.Cooldown == 3, "五星敌方夜鸩应改为一回合普攻减半");
        await Start(true);
        Check(Status(attacker, "weakened") == 0, "五星夜鸩虚弱没有按期解除");

        Reset();
        slot = Place(6, true, star: 2);
        InvokeArena("ApplyEntryBonus", slot.Unit!, true);
        target = Place(3);
        victim = target.Unit!;
        victim.ShieldPoints = 17;
        Check(await Hit(slot, target) && victim.Hp == victim.MaxHp && Status(victim, "venom") == 0,
            "普攻全被护盾吸收时不能上毒");
        await Start(true);
        Check(await Hit(slot, target) && Status(victim, "venom") == 2, "夜鸩队长首次实际扣血的普攻应叠两层毒");
        await End(false);
        await Start(true);
        await Cast(slot, 0, 0, 1, 4);
        Check(Status(victim, "venom") == 4, "二星夜鸩的鸩毒上限应增至四层");
        await End(false);
        Check(Status(victim, "venom") == 2 && victim.Hp == victim.MaxHp - 47, "四层毒结算后仅首批两层应过期");
        await End(false);
        Check(Status(victim, "venom") == 0 && victim.Hp == victim.MaxHp - 53, "后加的两层毒必须独立计时");

        // 实战 0212 第四轮。留意主动免死和战门里的《替身术》是两种不同规则。
        Reset();
        slot = Place(6);
        victim = Place(8, true).Unit!;
        victim.Hp = 10;
        victim.RuntimeInts["cicada_rounds"] = 2;
        victim.RuntimeInts["cicada_heal_pct"] = 15;
        Points(1);
        await Cast(slot, 0, 0, 1, 4);
        Check(victim.Hp == 22 && !victim.RuntimeInts.ContainsKey("cicada_rounds") && Status(victim, "venom") == 2,
            "金蝉脱壳应挡下致命穿透，回血后保留附毒");
        Check(Read<List<(int Turn, string Entry)>>("_logs").Any(l => l.Entry.Contains("金蝉脱壳挡下致命伤")),
            "技能记录应说明回血来自金蝉脱壳");
    }

    private async Task Sunburn()
    {
        Reset();
        var slot = Place(8);
        var caster = slot.Unit!;
        await Cast(slot, 1, -1, 0, 0);
        var foe = Place(3, true).Unit!;
        int hp = foe.Hp;
        Points(0);
        await Cast(slot, 0, 0, 0, 3);
        Points(2);
        await Cast(slot, 1, -1, 0, 3);
        Check(Status(foe, "sunburn") == 1 && Status(caster, "sunburn") == 0 && foe.Hp == hp,
            "免费初灼应延迟结算，共焚不能绕过同一冷却");
        foe.RuntimeInts["flame_marks"] = 1;
        await End(false);
        Check(foe.Hp == hp, "初灼不应在施法者回合末生效");
        await End(true);
        Check(foe.Hp == hp - 8, "初灼与烈焰印记应合计造成 8 点伤害");
        await End(true);
        Check(foe.Hp == hp - 16 && Status(foe, "sunburn") == 0, "初灼没有在两次伤害后消失");

        Reset();
        slot = Place(8, true);
        caster = slot.Unit!;
        var friendly = Place(2, true, 1).Unit!;
        foe = Place(3).Unit!;
        var other = Place(2, index: 1).Unit!;
        caster.RuntimeInts["flame_marks"] = 1;
        await Cast(slot, 1, -1, 1, 4);
        await End(true);
        Check(caster.Hp == caster.MaxHp - 4 && friendly.Hp == friendly.MaxHp && foe.Hp == foe.MaxHp,
            "敌方共焚应先灼烧自己，自伤不吃烈焰印记且不波及友方");
        await End(false);
        Check(foe.Hp == foe.MaxHp - 4 && other.Hp == other.MaxHp - 4, "共焚漏掉敌人或提前伤害");

        Reset();
        slot = Place(8, true, star: 5);
        InvokeArena("ApplyEntryBonus", slot.Unit!, true);
        var guard = Place(1, true, 1);
        foe = Place(3).Unit!;
        await Cast(slot, 0, 0, 0, 2);
        await Cast(guard, 0, -1, 0, 4);
        Check(Status(foe, "sunburn") == 2, "曦和队长同一轮只能因首个技能额外点燃一次");
        await End(false);
        Check(foe.Hp == foe.MaxHp - 11 && Status(foe, "sunburn") == 1, "五星初灼和一次性队长灼烧应分开计时");
        await End(false);
        Check(foe.Hp == foe.MaxHp - 19 && Status(foe, "sunburn") == 0, "第二次灼烧只应结算五星初灼的 8 点伤害");
    }

    private async Task Mirage()
    {
        Reset();
        var slot = Place(7);
        Place(3, true);
        Give(Enemy, 3);
        Points(0);
        await Cast(slot, 0, -1, 0, 0);
        Check(Enemy.Hand.Count == 3, "蜃之封印不能在没有行动力时放逐手牌");
        Points(2);
        Give(Enemy, 1);
        await Cast(slot, 0, -1, 0, 0);
        Check(Enemy.Hand.Count == 1 && Enemy.ExilePile.Count == 0, "蜃之封印应保留最后一张手牌");
        Give(Enemy, 2);
        foreach (var card in Enemy.Hand) card.IsTemporaryCopy = true;
        await Cast(slot, 0, -1, 0, 0);
        Check(Enemy.Hand.Count == 2, "只有临时牌时不应消耗封印");
        var copy = Enemy.Hand[0];
        Enemy.Hand[1].IsTemporaryCopy = false;
        await Cast(slot, 0, -1, 1, 5);
        Check(Enemy.Hand.Single() == copy && Enemy.ExilePile.Count == 1, "封印应只从非临时牌中选取");

        Reset();
        slot = Place(7, true, star: 5);
        var foe = Place(3);
        Give(Player, 2);
        await Cast(slot, 0, -1, 1, 4);
        Check(Player.Hand.Count == 1 && Player.ExilePile.Count == 1, "五星敌方蜃景仍须给玩家留一张牌");
        Check(await Hit(slot, foe), "蜃影首次普攻失败");
        slot.Unit!.ExtraAttacksRemaining = 1;
        Check(await Hit(slot, foe) && Battle.NextActiveCostIncrease("player") == 1, "蜃影加费不应因追击叠加");
        var active = Player.Hand.Single();
        var price = Battle.QuoteCardCost(active, "player", 5, false, false);
        Check(price.Pay == active.CurrentCost() + 1, "蜃影没有影响主动锦囊实付费用");
        Battle.CommitActiveCost("player", price, false);
        Check(Battle.NextActiveCostIncrease("player") == 0 && !Battle.RuntimeFlags.Contains("mirage_fee:player"),
            "蜃影加费应在第一次付款后解除");

        Reset();
        slot = Place(7, star: 5);
        Place(2, true);
        await Cast(slot, 0, -1, 1, 4);
        const string seal = "mirage_seal:ai";
        Check(Battle.RuntimeInts.GetValueOrDefault(seal) == 2, "空手时应预埋两张封印");
        await Open(true);
        Check(Battle.RuntimeInts.ContainsKey(seal), "没有实际抽到牌时不应浪费封印");
        Give(Enemy, 5, false);
        SetTrap(Player, "TP-008");
        await Open(true);
        Check(Enemy.Hand.Count == 0 && Enemy.ExilePile.Count == 0 && Battle.RuntimeInts.ContainsKey(seal),
            "正常抽牌被伏牌拦截时应保留封印");
        var held = Enemy.Draw().Single();
        await Open(true);
        Check(Enemy.Hand.Contains(held) && Enemy.ExilePile.Count == 2 && Enemy.Hand.Count == 3 &&
              !Battle.RuntimeInts.ContainsKey(seal), "预埋封印只能放逐本次正常新抽的两张牌");
    }

    private async Task Jade()
    {
        Reset();
        var ward = Place(5);
        var guard = ward.Unit!;
        var ally = Place(3, index: 1);
        var victim = ally.Unit!;
        var attacker = Place(2, true);
        attacker.Unit!.Attack = 15; // 椿偶主动普攻再加 5，原始伤害正好 20。
        SetTrap(Enemy, "TP-010");
        const string phase = "ENEMY_BATTLE_PHASE_STARTED";
        await Run("TriggerPassive", Row(true), Enemy, phase,
            new PassiveEventContext { EventKey = phase, SubjectOwnerId = "player" });
        Check(Battle.HeroActionsRestricted("player") && !Battle.HeroActionsRestricted("ai"), "囚笼限制了错误的阵营");
        await Cast(ward, 0, -1, 0, 0);
        Check(!await Hit(ward, attacker) && !guard.HasAttackedThisTurn && Status(guard, "jade_turns") == 0,
            "囚笼期间不应普攻、开启结界或消耗普攻机会");
        await End(false);
        Check(!Battle.HeroActionsRestricted("player"), "囚笼未在阶段末解除");
        await Cast(ward, 0, -1, 0, 4);
        Check(Status(guard, "jade_stacks") == 1 && Status(guard, "jade_turns") == 2, "玉石结界的初始磐石或持续时间错误");
        Check(guard.ShieldPoints == 5 && victim.ShieldPoints == 5, "结界应立即为我方每名存活英雄增加 5 点护盾");
        guard.ShieldPoints = 3;
        victim.ShieldPoints = 2;
        Check(await Hit(attacker, ally) && victim.Hp == victim.MaxHp - 11 && guard.Hp == guard.MaxHp - 2 &&
              guard.ShieldPoints == 0 && victim.ShieldPoints == 0 && Status(guard, "jade_stacks") == 2,
            "20 点普攻应先拆为 13 和 7，各自减伤扣盾后损失 11 和 2，磐姬再叠一层磐石");
        await Start(false);
        Check(Status(guard, "jade_turns") == 1 && Status(guard, "jade_stacks") == 1, "己方回合开始时应消退一层磐石");
        await Start(false);
        await Start(true);
        int hp = guard.Hp;
        Check(await Hit(attacker, ally) && guard.Hp == hp && victim.Hp == victim.MaxHp - 31,
            "结界到期后仍在分摊队友伤害");

        Reset();
        ward = Place(5, true, star: 5);
        ally = Place(3, true, 1);
        attacker = Place(3);
        await Cast(ward, 0, -1, 0, 4);
        guard = ward.Unit!;
        Check(Status(guard, "jade_turns") == 3 && await Hit(attacker, ally) &&
              guard.Hp == guard.MaxHp && guard.ShieldPoints == 3 && ally.Unit!.Hp == ally.Unit.MaxHp - 1 && ally.Unit.ShieldPoints == 0,
            "敌方五星结界应持续 3 回合，10 点原伤的 35% 应四舍五入为 4");
        int before = ally.Unit!.Hp;
        var venom = Place(6, index: 1);
        hp = guard.Hp;
        await Cast(venom, 0, 1, 1, 4);
        await End(true);
        Check(guard.Hp == hp && ally.Unit.Hp == before - 18, "结界不应分摊穿透真伤或回合末毒伤");
    }

    private void Fatigue()
    {
        Reset();
        var a = Place(1).Unit!;
        var b = Place(5, true).Unit!;
        a.ShieldPoints = b.ShieldPoints = 50;
        a.Hp = b.Hp = 6;
        foreach (var (turn, expected) in new[] { (20, 6), (21, 4), (22, 0) })
        {
            typeof(TrainingArena).GetField("_turn", Private)!.SetValue(_arena, turn);
            Battle.Turn = turn;
            InvokeArena("ApplyTrainingFatigue");
            Check(a.Hp == expected && b.Hp == expected && a.ShieldPoints == 50 && b.ShieldPoints == 50,
                "训练场疲劳须从 21 轮开始，对双方同时结算并穿过护甲与护盾");
        }
    }

    private void ArmorSelection()
    {
        Reset();
        var covered = Place(5, true).Unit!;
        covered.Hp = 20;
        covered.ShieldPoints = 185;
        var scout = Place(3, true, 1).Unit!;
        scout.Hp = 55;
        Place(1);
        Points(4);
        Enemy.Hand.Add(new CardInstance(_arena.content.cards.Single(c => c.design_code == "TA-006"), Enemy.OwnerId)
            { Zone = CardInstance.ZoneKind.Hand });
        object? Pick() => InvokeArena("ChooseTrainingCard", new List<UnitSlot>(), new HashSet<CardInstance>(), 2);
        var choice = Pick();
        Check(choice?.GetType().GetProperty("Source")?.GetValue(choice) == scout,
            "重甲应优先保护缺盾的队友，不能继续给 185 盾的磐姬加盾");
        scout.ShieldPoints = 25;
        Check(Pick() == null, "全员已有四分之一生命上限的护盾时应保留行动力");
    }

    private async Task TrainingDecisions()
    {
        Reset();
        var guard = Place(5, true).Unit!;
        var venom = Place(6, true, 1).Unit!;
        var mirage = Place(7, true, 2).Unit!;
        var sun = Place(8, true, 3).Unit!;
        var target = Place(3).Unit!;
        var second = Place(2, index: 1).Unit!;
        var third = Place(4, index: 2).Unit!;
        target.ShieldPoints = 12;
        Give(Player, 3);
        Points(5);
        Task<int> Decide() => (Task<int>)InvokeArena("UseTrainingSkills", 3)!;
        Battle.RestrictHeroActions("ai");
        Check(await Decide() == 3 && Battle.EnemyActionPoints == 5 &&
              Row(true).All(s => s.Unit == null || s.Unit.Cooldown == 0), "囚笼期间训练 AI 不应消耗技能或普攻预算");
        Battle.EndBattlePhase("ai");
        Check(await Decide() == 2 && Battle.EnemyActionPoints == 2, "训练 AI 应保留剩余行动点，穿透只消耗一次普攻预算");
        Check(Status(guard, "jade_turns") == 2 && venom.HasAttackedThisTurn && target.Hp == target.MaxHp - 12 &&
              target.ShieldPoints == 12 && Status(target, "venom") == 2, "训练 AI 没有保护同伴或穿透带盾敌人");
        Check(mirage.Cooldown == 5 && Player.ExilePile.Count == 1 && sun.Cooldown == 4 &&
              new[] { target, second, third, sun }.All(u => Status(u, "sunburn") == 1),
            "训练 AI 未在手牌充足时封印，或未对三个目标使用共焚");
    }
}
