using System;
using System.Collections.Generic;
using System.Linq;

// 使用实际目录和 Lua 入口，按定义编号检查所有主动锦囊。场景负责支付固定费用和回合推进。
public static class ActiveP0Regression
{
    public static void Run()
    {
        var cards = CardCatalog.Load().ToDictionary(d => d.design_code);
        using var resolver = new CardResolver();
        var exercised = new HashSet<int>();
        CardInstance Card(int n, string owner = "player") => new(cards[$"TA-{n:000}"], owner);
        Fixture Fresh() => new();
        void Play(int n, Fixture f, UnitState? target = null, CardSelectionTransaction? selection = null,
            bool reject = false, bool ai = false, CardInstance? instance = null, Func<int, bool>? deploy = null,
            Func<int, IReadOnlyList<CardInstance>>? draw = null, Func<DamageRequest, int, DamageResult>? damage = null)
        {
            var card = instance ?? Card(n, ai ? "ai" : "player");
            var source = ai ? f.Foe : f.Ally;
            var c = new CardExecutionContext
            {
                Card = card, State = f.Battle, OwnerDeck = ai ? f.Enemy : f.Player, OpponentDeck = ai ? f.Player : f.Enemy,
                Source = source, Target = target ?? (card.Definition.target_kind == CardDefinition.TargetKind.AllyHero ? source : null),
                Selection = selection, DeployReserveHero = deploy, DrawHandler = draw, DamageHandler = damage, Log = _ => { }
            };
            bool resolved = resolver.Resolve(c, out var error);
            Check(resolved != reject, $"{card.Definition.design_code} {card.Definition.display_name} 结算结果异常 {error}");
            if (resolved) exercised.Add(n);
        }

        {
            var f = Fresh();
            var enemy = Card(5, "ai");
            f.Enemy.Hand.Add(enemy);
            Play(1, f);
            var copy = f.Player.Hand.Single();
            Check(f.Enemy.DiscardPile.Single() == enemy && copy.InstanceId != enemy.InstanceId && copy.IsTemporaryCopy
                && copy.CurrentCost() == 0 && copy.Zone == CardInstance.ZoneKind.Hand, "拿来主义未生成独立的免费手牌");
            f.Player.FinishPlayedCard(copy);
            Check(f.Player.ExilePile.Single() == copy, "临时复制使用后应放逐");
            Play(2, f);
            Check(f.Ally.Star == 2, "升星没有作用于我方英雄");
            f.Ally.Star = 6;
            Play(2, f, reject: true);
            Play(2, f, f.Foe, reject: true);
            f.Ally.MaxHp = 150;
            f.Ally.Hp = 25;
            Play(3, f);
            Check(f.Ally.Hp == 48, "妙手回春 22.5 应回复 23");
            Play(4, f);
            Check(f.Battle.RuntimeFlags.Contains("cancel_active:ai"), "拒绝生效未记录敌方反制");
            Play(6, f);
            Check(f.Ally.ShieldPoints == 30, "重甲未按当前生命上限计算");
            f.Foe.ShieldPoints = 12;
            Play(5, f, f.Foe);
            Check(f.Foe.Hp == 87 && f.Foe.ShieldPoints == 0, "暴力手段未先扣护盾");
        }
        {
            var f = Fresh();
            var guide = Card(7);
            var keep = Card(1);
            var picked = new[] { Card(3), Card(4), Card(6) };
            f.Player.Hand.AddRange([guide, keep, ..picked]);
            f.Player.DrawPile.AddRange([Card(2),Card(5)]);
            Play(7, f, selection: Choose(guide, keep, picked[0]), instance: guide, reject: true);
            Play(7, f, selection: Choose(picked[0], picked[0], picked[1]), instance: guide, reject: true);
            Check(f.Player.Hand.Count == 5 && f.Battle.PlayerActionPoints == 5, "无效的主动弃牌选择发生了部分结算");
            Play(7, f, selection: Choose(picked), instance: guide);
            Check(f.Player.DiscardPile.SequenceEqual(picked) && f.Player.Hand.Contains(keep) && f.Player.Hand.Count == 4
                && f.Battle.PlayerActionPoints == 7, "迷蒙指引必须按实例选择弃牌，再抽牌和加行动点");
            f.Battle.EnemyActionPoints = 0;
            Play(8, f, ai: true, reject: true);
            Play(11, f, ai: true, reject: true);
            f.Battle.EnemyActionPoints = 6;
            Play(8, f, ai: true);
            Check(f.Battle.EnemyActionPoints == 0 && f.Battle.EnemyNextTurnActionPointsOverride == 7
                && f.Battle.EnemyNextTurnBonus == 0, "机关算尽按当前阵营支付前 X 设置下回合初始值");
            f.Battle.EnemyActionPoints = 3;
            f.Enemy.DrawPile.AddRange([Card(1,"ai"), Card(2,"ai"), Card(3,"ai")]);
            Play(11, f, ai: true);
            Check(f.Battle.EnemyActionPoints == 6 && f.Battle.EnemyNextTurnBonus == -2
                && f.Enemy.Hand.Count == 2 && f.Battle.PlayerActionPoints == 7, "操纵世界未按 X-1 抽牌和 X+3 回补行动点");
        }
        {
            var f = Fresh();
            f.Ally.Attack = 10;
            Play(9, f);
            Play(9, f);
            Check(f.Ally.Attack == 13 && f.Ally.DamageTakenMultiplier == 1.2f, "同甘共苦不可重复叠加攻击增益");
            f.Ally.ShieldPoints = 18;
            Play(5, f, f.Ally, ai: true);
            Check(f.Ally.Hp == 92 && f.Ally.ShieldPoints == 0, "同甘共苦仅放大穿过护盾的普通伤害");
            Play(10, f);
            Play(10, f);
            Check(f.Ally.Attack == 15 && f.Ally.ExtraAttacksRemaining == 2, "村好剑应按当前攻击力叠加");
            CardApi.EndOwnTurnBuffs(f.Ally);
            Check(f.Ally.Attack == 10 && f.Ally.DamageTakenMultiplier == 1 && f.Ally.ExtraAttacksRemaining == 0,
                "回合末必须清理临时攻击、易伤与额外普通攻击");
            f.Foe.Attack = 10;
            var rabbit = f.AddEnemy(1);
            rabbit.CardTargetable = rabbit.CountsForOutcome = false;
            for (int i = 0; i < 4; i++) Play(12, f);
            Check(f.Foe.Attack == 0 && f.Foe.GrudgeStacks == 12 && rabbit.GrudgeStacks == 0,
                "怨恨应基于未减益的攻击叠层，排除兔子");
            for (int i = 0; i < 12; i++) CardApi.TickGrudge(f.Foe);
            Check(f.Foe.Attack == 10 && f.Foe.GrudgeStacks == 0, "怨恨过量叠层不应凭空提高攻击");
        }
        {
            var f = Fresh();
            bool Counter(string code)
            {
                var counter = new CardExecutionContext
                {
                    State = f.Battle, Card = new CardInstance(cards[code], "ai"),
                    OwnerDeck = f.Enemy, OpponentDeck = f.Player, Log = _ => { }
                };
                return resolver.Resolve(counter, out _) && counter.Cancelled;
            }
            int draws = 0;
            bool intercepted = false;
            Play(7, f, draw: count => { draws++; intercepted = count == 2 && Counter("TP-008"); return []; });
            Check(intercepted && draws == 1 && f.Battle.PlayerActionPoints == 7, "拦截一次抽牌不能阻止后续行动点奖励");
            var targets = new List<UnitState>();
            Play(25, f, damage: (request, amount) =>
            {
                targets.Add(request.Target);
                return DamageResolution.Apply(request, amount, cancelled: request.Target == f.Foe && Counter("TP-001"));
            });
            Check(targets.SequenceEqual([f.Foe, f.Ally]) && f.Foe.Hp == 100 && f.Ally.Hp == 92,
                "反噬之咒必须逐目标响应，一次伤害被拦截不应终止后续伤害");
        }
        {
            var f = Fresh();
            var draw = Card(2);
            var duplicate = Card(2);
            var discard = Card(5);
            f.Player.DrawPile.AddRange([Card(1), draw]);
            f.Player.DiscardPile.AddRange([duplicate, discard]);
            Play(13, f, selection: Choose(draw, duplicate), reject: true);
            Play(13, f, selection: Choose(discard, draw));
            Check(f.Player.Hand.SequenceEqual([discard, draw]) && f.Player.Hand.All(x => x.FaceUp && x.Zone == CardInstance.ZoneKind.Hand)
                && f.Player.DiscardPile.Single() == duplicate, "侦查必须按选择取不同定义的原实例");
            Play(14, f, f.Foe);
            Check(f.Foe.CeasefireTurns == 3 && f.Foe.CanAttack, "止戈应排除当前不完整轮次且不禁用普通攻击");
            f.Foe.ShieldPoints = 100;
            f.Battle.Events.Subscribe(BattleEvent.BeforeDamage, e => e.Cancelled = true);
            Play(5, f, f.Foe);
            Check(f.Foe.Hp == 100 && f.Foe.ShieldPoints == 100, "伤害取消后不能扣盾");
            Play(15, f, f.Foe);
            Check(f.Foe.Hp == 60 && f.Foe.ShieldPoints == 100, "目中无人应跳过伤害取消与护盾");
        }
        {
            var f = Fresh();
            f.Ally.Hp = 1;
            Play(16, f, f.Foe, reject: true);
            f.Ally.Hp = 15;
            f.Ally.Star = 3;
            f.Ally.ShieldPoints = 7;
            Play(16, f, f.Foe);
            Check(f.Ally.Hp == 10 && f.Ally.ShieldPoints == 7 && f.Foe.Hp == 87, "破釜沉舟 4.5 应支付 5 生命、造成 13 普通伤害");
            f.Ally.Star = 4;
            Play(17, f);
            Check(f.Battle.RuntimeInts["chain:player"] == 2 && f.Battle.RuntimeInts["chain_keep:player"] == 1, "四星连环计减费与跨回合保留错误");
            Play(18, f);
            Check(f.Ally.Attack == 24 && f.Ally.RuntimeInts["charge_stacks"] == 3, "蓄势待发三层与攻击增益错误");
        }
        {
            var f = Fresh();
            f.Foe.RuntimeInts["flame_marks"] = 3;
            f.Foe.ShieldPoints = 9;
            Play(19, f, f.Foe, reject: true);
            var high = Hero();
            high.Attack = 31;
            f.Battle.PlayerUnits.Add(high);
            f.Battle.SetSlotUnit("player", 1, high);
            f.Foe.RuntimeInts["charge_stacks"] = 1;
            f.Foe.RuntimeInts["charge_bonus"] = 4;
            f.Foe.Attack += 4;
            Play(19, f, f.Foe, new() { IsComplete = true, SelectedCardIds = ["charge_stacks"] });
            Check(high.Attack == 35 && high.RuntimeInts["charge_stacks"] == 1 && high.RuntimeInts["charge_bonus"] == 4
                && f.Foe.Attack == 20 && f.Foe.RuntimeInts["flame_marks"] == 3 && f.Foe.ShieldPoints == 9
                && !f.Foe.RuntimeInts.ContainsKey("charge_bonus"), "移花接木应把原增益与持续次数一起转给最高攻英雄");
        }
        {
            var f = Fresh();
            f.Ally.Star = 3;
            var other = f.AddEnemy(3);
            var a = Card(1);
            var b = Card(2);
            f.Player.DiscardPile.AddRange([a,b]);
            var invalid = Choose(a,b);
            invalid.EnemySlots.AddRange([0,4]);
            Play(20, f, selection: invalid, reject: true);
            Check(f.Player.ExilePile.Count == 0 && f.Foe.Hp == 100, "焚书坑儒必须在放逐前校验全部选择");
            var pick = Choose(b,a);
            pick.EnemySlots.AddRange([3,0]);
            Play(20, f, selection: pick);
            Check(f.Player.ExilePile.SequenceEqual([b,a]) && f.Foe.Hp == 92 && other.Hp == 92, "吞噬的每张弃牌必须对应所选敌人");
            f.Ally.Star = 5;
            f.Ally.Hp = 10;
            Play(21, f);
            Check(f.Ally.RuntimeInts["cicada_rounds"] == -1, "五星替身不应限时");
            Play(5, f, f.Ally, ai: true);
            Check(f.Ally.Hp == 40 && !f.Ally.RuntimeInts.ContainsKey("cicada_rounds"), "替身必须免疫致命伤害、治疗并消耗一次");
            Play(22, f, f.Foe);
            Play(22, f, other);
            Check(other.RuntimeInts["flame_marks"] == 5 && f.Foe.RuntimeInts["flame_marks"] == 5, "烈焰印记群体解放及五层上限错误");
        }
        {
            var f = Fresh();
            Play(23, f, reject: true);
            f.Ally.LinkedEnemy = 0;
            f.Ally.LinkTurns = 2;
            f.Ally.Star = 3;
            Play(23, f);
            Check(f.Ally.Hp == 92 && f.Foe.Hp == 92 && f.Ally.LinkedEnemy == -1 && f.Battle.PlayerActionPoints == 6,
                "破镜重圆应命中绑定双方并仅回补一次行动点");
            int deployed = -1;
            Play(24, f, deploy: star => { deployed = star; return true; });
            Check(deployed == 3, "天降神兵未传入使用者星级");
            var rabbit = f.AddEnemy(2);
            rabbit.CardTargetable = rabbit.CountsForOutcome = false;
            Play(25, f);
            Check(f.Ally.Hp == 88 && f.Foe.Hp == 77 && rabbit.Hp == 100, "反噬之咒应排除召唤物，三星友伤减半");
            f.Ally.Star = 4;
            Play(25, f);
            Check(f.Ally.Hp == 88 && f.Foe.Hp == 62, "四星反噬之咒应免友伤");
        }
        {
            var f = Fresh();
            f.Ally.Star = 4;
            var pool = Enumerable.Range(1,4).Select(i => Card(i,"ai")).ToArray();
            f.Enemy.DiscardPile.AddRange(pool);
            Play(26, f, selection: Choose(pool[0]), reject: true);
            Play(26, f, selection: Choose(pool[3],pool[1]));
            Check(f.Enemy.DiscardPile.SequenceEqual(pool) && f.Player.Hand.Count == 2
                && f.Player.Hand.All(card => card.CurrentCost() == 0 && card.IsTemporaryCopy && card.ExileAtTurnEnd)
                && f.Player.Hand[0].Definition == pool[3].Definition, "偷天换日应在敌方弃牌顶三张中复制指定实例");
            f.Ally.Hp = 30;
            Play(27, f);
            Check(f.Ally.Hp == 45 && !f.Ally.RuntimeFlags.Contains("rest_no_attack"), "四星休养生息不限制攻击");
            Play(28, f);
            Check(f.Ally.Attack == 26 && f.Ally.RuntimeFlags.Contains("stealth"), "暗度陈仓未施加攻击增益和潜行");
            foreach (var card in pool.Take(2)) { f.Enemy.DiscardPile.Remove(card); f.Enemy.Hand.Add(card); }
            Play(30, f, selection: Choose(pool[1],pool[0]));
            Check(f.Enemy.Hand.Count == 0 && f.Enemy.DiscardPile.TakeLast(2).SequenceEqual([pool[1],pool[0]]), "釜底抽薪应按序弃置指定的两张手牌");
        }
        {
            var f = Fresh();
            var second = f.AddEnemy(2);
            second.CardTargetable = second.CountsForOutcome = false;
            Play(29, f, reject: true);
            second.CardTargetable = second.CountsForOutcome = true;
            Play(29, f);
            Play(29, f);
            Check(f.Ally.Attack == 40 && f.Ally.RuntimeInts["breaker_rounds"] == 2 && f.Battle.RuntimeFlags.Contains("breaker_used:player"),
                "破局者不可叠加，重复使用仅刷新持续时间");
        }
        Check(exercised.SetEquals(Enumerable.Range(1, 30)), "主动锦囊 Lua 实际结算覆盖不完整");
        Godot.GD.Print("ACTIVE_P0_REGRESSION_OK");
    }

    private static CardSelectionTransaction Choose(params CardInstance[] cards) =>
        new() { IsComplete = true, SelectedCardIds = cards.Select(card => card.InstanceId).ToList() };

    private static UnitState Hero() => new()
    {
        Definition = new HeroDefinition { id = "active_test_hero" }, Attack = 20, Hp = 100, MaxHp = 100, Star = 1
    };

    private sealed class Fixture
    {
        internal DeckState Player { get; } = new();
        internal DeckState Enemy { get; } = new();
        internal BattleState Battle { get; }
        internal UnitState Ally { get; } = Hero();
        internal UnitState Foe { get; }
        internal Fixture()
        {
            Player.Setup([], "player");
            Enemy.Setup([], "ai");
            Battle = new BattleState(Player, Enemy, 77);
            Battle.PlayerUnits.Add(Ally);
            Battle.SetSlotUnit("player", 0, Ally);
            Foe = AddEnemy(0);
        }

        internal UnitState AddEnemy(int slot)
        {
            var unit = Hero();
            Battle.EnemyUnits.Add(unit);
            Battle.SetSlotUnit("ai", slot, unit);
            return unit;
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
