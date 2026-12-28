using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Godot;

internal enum PvpActionKind { Ready, Deploy, Attack, Play, Redraw, EndTurn, Concede, Rematch }

internal sealed record PvpAction(PvpActionKind Kind, int Revision, int First = -1, int Second = -1, string CardId = "");
internal sealed record PvpHeroView(string Id, string Name, string Class, int Hp, int MaxHp, int Attack, int Shield, int Stars, bool CanAttack);
internal sealed record PvpCardView(string InstanceId, string DefinitionId, int Cost, bool Playable);
internal sealed record PvpView(int Seat, int Revision, int Match, int Round, int ActiveSeat, int ActionPoints,
    bool OwnReady, bool OpponentReady, bool OwnRematch, bool OpponentRematch, int Winner,
    bool CanDeploy, bool CanRedraw, PvpHeroView[] OwnHeroes, PvpHeroView[] OpponentHeroes,
    PvpHeroView? Reserve, bool OpponentHasReserve, PvpCardView[] Hand, string[] OwnTraps,
    int OpponentHandCount, int OpponentTrapCount, int OwnWins, int OpponentWins, string ResultReason, string[] Log);

internal sealed record PvpDeckPreset(string Name, string Summary, string[] Cards);

internal sealed class PvpMatch : IDisposable
{
    public const int RoundLimit = 12;
    public const int TurnSeconds = 90;
    public const int Ongoing = -2;
    public const int Draw = -1;
    public const int GateCapacity = 2;
    private const int HandDraw = 4;
    private const int OpeningAp = BattleState.DefaultActionPoints - 1;
    private const string Chain = "chain:";
    private readonly Random _random;
    private readonly CardResolver _resolver = new();
    private readonly Dictionary<string, CardDefinition> _definitions;
    private readonly Side[] _sides = [new(), new()];
    private readonly List<string> _log = [];
    private BattleState _battle = null!;
    private int _starter;
    private int _halfTurns;
    private string _resultReason = "";

    public static IReadOnlyList<PvpDeckPreset> Presets { get; } =
    [
        new("阵地", "回复与防守。用复活和行动点干扰拖过对手的爆发。",
            ["TA-002", "TA-003", "TA-005", "TA-006", "TA-010", "TA-015", "TA-007", "TA-021",
             "TP-001", "TP-004", "TP-008", "TP-029"]),
        new("破阵", "压制与爆发。用范围伤害、揭穿和延时伏牌逼对手出手。",
            ["TA-002", "TA-003", "TA-005", "TA-006", "TA-010", "TA-015", "TA-012", "TA-025",
             "TP-001", "TP-003", "TP-017", "TP-030"]),
        new("机动", "用连环计省 AP，以暗度陈仓穿过对方伏牌。回收与持续伤害打持久战。",
            ["TA-002", "TA-003", "TA-005", "TA-006", "TA-010", "TA-015", "TA-017", "TA-028",
             "TP-001", "TP-012", "TP-022", "TP-026"]),
    ];

    public PvpMatch(IEnumerable<HeroDefinition> heroes, IEnumerable<CardDefinition> cards, int seed)
    {
        _random = new Random(seed);
        Heroes = heroes.OrderBy(hero => hero.character_number).ToArray();
        _definitions = cards.ToDictionary(card => card.design_code, StringComparer.Ordinal);
        if (Heroes.Length < 2 || Presets.Any(preset => preset.Cards.Any(code => !_definitions.ContainsKey(code))) || !_resolver.LuaAvailable)
            throw new InvalidOperationException("对战需要完整的英雄、锦囊及 Lua 运行时。");
        _starter = _random.Next(2);
        NewRound();
    }

    public HeroDefinition[] Heroes { get; }
    public int Revision { get; private set; }
    public int ActiveSeat { get; private set; } = -1;
    public int Winner { get; private set; } = Ongoing;
    public int MatchNumber { get; private set; }
    public int Round => _battle.Turn;
    private bool Started => ActiveSeat >= 0;

    public static string CompatibilitySignature(IEnumerable<HeroDefinition> heroes, IEnumerable<CardDefinition> cards)
    {
        var allowed = Presets.SelectMany(preset => preset.Cards).ToHashSet();
        var values = heroes.OrderBy(hero => hero.id.ToString(), StringComparer.Ordinal)
            .Select(hero => $"{hero.id}:{hero.max_hp}:{hero.attack}:{(int)hero.hero_type}:{hero.initial_star}:{string.Join(",", hero.star_attack_choices)}")
            .Prepend("star-rewards-v1")
            .Concat(cards.Where(card => allowed.Contains(card.design_code)).OrderBy(card => card.design_code, StringComparer.Ordinal)
                .Select(card => $"{card.id}:{card.action_cost}:{card.target_key}:{card.rules_text}:{FileAccess.GetSha256(card.lua_script)}"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", values))));
    }

    public bool TryAction(int seat, PvpAction action, out string error)
    {
        if (seat is < 0 or > 1) return Fail("玩家位置无效。", out error);
        if (action.Revision != Revision) return Fail("战况已更新，请重新选择。", out error);
        var side = _sides[seat];
        if (action.Kind == PvpActionKind.Ready)
        {
            if (Started || side.Ready || Winner != Ongoing || !ValidIndex(action.First, Heroes.Length) || !ValidIndex(action.Second, Heroes.Length)
                || action.First == action.Second || !int.TryParse(action.CardId, out var presetIndex) || !ValidIndex(presetIndex, Presets.Count))
                return Fail("请选择两名不同的英雄及一套战术。", out error);
            side.Opening = Heroes[action.First];
            side.Reserve = Heroes[action.Second];
            side.Preset = presetIndex;
            side.Ready = true;
            if (_sides.All(player => player.Ready)) Start();
        }
        else if (action.Kind == PvpActionKind.Rematch)
        {
            if (Winner == Ongoing || side.Rematch) return Fail("等待本局结束后再申请再战。", out error);
            side.Rematch = true;
            if (_sides.All(player => player.Rematch))
            {
                _starter = Other(_starter);
                NewRound();
            }
        }
        else
        {
            if (!Started || Winner != Ongoing) return Fail("当前没有可操作的对局。", out error);
            if (action.Kind != PvpActionKind.Concede && seat != ActiveSeat) return Fail("现在是对手的回合。", out error);
            switch (action.Kind)
            {
                case PvpActionKind.Deploy:
                    if (Round < 2 || side.Reserve == null) return Fail("第 2 轮起可部署尚未上场的后援。", out error);
                    Deploy(seat, side.Reserve, 1); side.Reserve = null;
                    break;
                case PvpActionKind.Attack:
                    if (!Attack(seat, action.First, action.Second, out error)) return false;
                    break;
                case PvpActionKind.Play:
                    if (!Play(seat, action.CardId, action.First, out error)) return false;
                    break;
                case PvpActionKind.Redraw:
                    var choice = side.Deck.Hand.FirstOrDefault(card => card.InstanceId == action.CardId);
                    if (side.RedrawUsed || Round != 1 || choice == null || side.Deck.DrawPile.Count == 0)
                        return Fail("首轮仅可替换一张手牌。", out error);
                    side.RedrawUsed = true;
                    side.Deck.Discard(choice);
                    side.Deck.Draw();
                    Log(seat, "替换了一张手牌");
                    break;
                case PvpActionKind.EndTurn:
                    EndTurn(seat);
                    break;
                case PvpActionKind.Concede:
                    Finish(Other(seat), $"玩家 {seat + 1} 认输。");
                    break;
                default: return Fail("不支持该操作。", out error);
            }
            ResolveDeaths();
        }
        Revision++;
        error = "";
        return true;
    }

    public void Timeout()
    {
        if (Winner != Ongoing || !Started) return;
        Finish(Other(ActiveSeat), $"玩家 {ActiveSeat + 1} 回合超时。");
        Revision++;
    }

    public PvpView ViewFor(int seat)
    {
        var side = _sides[seat];
        var other = _sides[Other(seat)];
        var ap = Started ? Ap(ActiveSeat) : 0;
        var playing = Winner == Ongoing && Started && ActiveSeat == seat;
        return new(seat, Revision, MatchNumber, Round, ActiveSeat, ap, side.Ready, other.Ready, side.Rematch, other.Rematch, Winner,
            playing && Round >= 2 && side.Reserve != null, playing && Round == 1 && !side.RedrawUsed && side.Deck.DrawPile.Count > 0,
            Started ? side.Units.Where(unit => unit != null).Select(unit => HeroView(unit!, playing && ap > 0)).ToArray() : [],
            Started ? other.Units.Where(unit => unit != null).Select(unit => HeroView(unit!, false)).ToArray() : [],
            Started && side.Reserve != null ? HeroView(new HeroCardInstance(side.Reserve).State, false) : null,
            Started && other.Reserve != null,
            Started ? side.Deck.Hand.Select(card => new PvpCardView(card.InstanceId, card.Definition.id.ToString(), Cost(seat, card),
                playing && card.CanPlay && Cost(seat, card) <= ap &&
                (card.Definition.handler_key != "UNDERMINE" || other.Deck.Hand.Count > 0 || _battle.PendingUndermine(other.Deck.OwnerId) == 0) &&
                (card.Definition.card_kind != CardDefinition.CardKind.Passive || GateCount(seat) < GateCapacity))).ToArray() : [],
            _battle.Passives.Where(card => card.OwnerId == Owner(seat)).Select(card => card.Card.Definition.id.ToString()).ToArray(),
            other.Deck.Hand.Count, GateCount(Other(seat)), side.Wins, other.Wins, _resultReason, _log.ToArray());
    }

    private void NewRound()
    {
        MatchNumber++;
        ActiveSeat = -1;
        Winner = Ongoing;
        _halfTurns = 0;
        _resultReason = "";
        _log.Clear();
        foreach (var side in _sides)
        {
            Array.Clear(side.Units);
            side.Ready = side.Rematch = side.RedrawUsed = false;
            side.Opening = side.Reserve = null;
            side.Deck = new DeckState();
        }
        _battle = new BattleState(_sides[0].Deck, _sides[1].Deck, _random.Next());
    }

    private void Start()
    {
        for (var seat = 0; seat < 2; seat++)
        {
            var side = _sides[seat];
            side.Deck.Setup(Presets[side.Preset].Cards.Select(code => _definitions[code]), Owner(seat));
            Deploy(seat, side.Opening!, 0);
        }
        StartTurn(_starter);
    }

    private void Deploy(int seat, HeroDefinition hero, int index)
    {
        var unit = new HeroCardInstance(hero, Owner(seat)).Deploy();
        // 双人切磋采用短局生命值，保留英雄的相对体型和原始攻击力。
        unit.Hp = unit.MaxHp = (int)Math.Ceiling(unit.MaxHp * .6);
        _sides[seat].Units[index] = unit;
        _battle.SetSlotUnit(Owner(seat), index, unit);
        Synchronize();
        Log(seat, $"{unit.Name} 登场");
    }

    private bool Attack(int seat, int from, int to, out string error)
    {
        var a = Unit(seat, from);
        var d = Unit(Other(seat), to);
        if (a == null || d == null || Ap(seat) < 1 || !CanAttack(a)) return Fail("需要可行动英雄、敌方目标及 1 AP。", out error);
        if (a.HasAttackedThisTurn) a.ExtraAttacksRemaining--;
        a.HasAttackedThisTurn = true;
        SetAp(seat, Ap(seat) - 1);
        var stealth = a.RuntimeFlags.Contains("stealth");
        if (!stealth && Trigger(Other(seat), new()
        {
            EventKey = "BEFORE_ATTACK", AttackTarget = d, SubjectUnit = d, AttackTargetSlot = to,
            SourceUnit = a, SubjectOwnerId = Owner(seat),
        }))
        {
            Log(seat, $"{a.Name} 的进攻被伏牌拦截");
            error = "";
            return true;
        }
        var amount = BattleRules.CalculateAttackValue(a, d);
        var retaliation = !stealth && d.CanRetaliate ? BattleRules.CalculateRetaliation(a, d) : 0;
        var hit = Hit(a, d, amount, stealth);
        var back = Hit(d, a, retaliation, false);
        Log(seat, $"{a.Name} → {d.Name}，伤害 {hit}，反伤 {back}");
        error = "";
        return true;
    }

    private int Hit(UnitState source, UnitState target, int rawDamage, bool stealth)
    {
        var damage = DamageResolution.ModifyNormalDamage(target, rawDamage, Round);
        if (damage <= 0 || !target.Alive) return 0;
        var request = new DamageRequest(source, target, null, rawDamage);
        return (stealth ? DamageResolution.Apply(request, damage) : ApplyDamage(request, damage)).FinalHpDamage;
    }

    private DamageResult ApplyDamage(DamageRequest request, int damage)
    {
        var target = request.Target;
        if (damage <= 0 || request.IsLifeCost || request.Tag == "TRUE")
            return DamageResolution.Apply(request, damage);
        var seat = Array.IndexOf(_sides[0].Units, target) >= 0 ? 0 : 1;
        var blocked = Trigger(seat, new()
        {
            EventKey = "BEFORE_DAMAGE", SourceUnit = request.Source, SubjectUnit = target, AttackTarget = target,
            AttackTargetSlot = Array.IndexOf(_sides[seat].Units, target), SubjectCard = request.Card,
            PendingDamage = request.Tag == "NORMAL" ? DamageResolution.PreviewHpDamage(target, damage) : Math.Max(0, damage - target.ShieldPoints),
            DamageTag = request.Tag, SuppressRecursiveResponses = request.SuppressRecursiveResponses,
        });
        return DamageResolution.Apply(request, damage, blocked);
    }

    private IReadOnlyList<CardInstance> DrawCards(int seat, int count)
    {
        var deck = _sides[seat].Deck;
        if (count <= 0 || deck.Hand.Count >= DeckState.HandLimit) return [];
        deck.PrepareDrawPile(count);
        var top = deck.PeekPreparedTop();
        if (top == null || Trigger(Other(seat), new() { EventKey = "BEFORE_DRAW", SubjectOwnerId = Owner(seat), SubjectCard = top })) return [];
        return deck.Draw(count);
    }

    private bool Play(int seat, string id, int slot, out string error)
    {
        var deck = _sides[seat].Deck;
        var card = deck.Hand.FirstOrDefault(candidate => candidate.InstanceId == id);
        if (card == null || !card.CanPlay || Cost(seat, card) > Ap(seat)) return Fail("该牌不可使用，或行动点不足。", out error);
        var definition = card.Definition;
        var cost = Cost(seat, card);
        if (definition.card_kind == CardDefinition.CardKind.Passive)
        {
            var gate = _battle.NextPassiveGateIndex(Owner(seat));
            if (gate < 0 || GateCount(seat) >= GateCapacity || !_battle.TryPlacePassive(Owner(seat), gate, card, out error))
                return Fail("战门已满。", out error);
            deck.SetPassive(card);
            SetAp(seat, Ap(seat) - cost);
            Log(seat, "设置了一张伏牌");
            Trigger(Other(seat), new() { EventKey = "PASSIVE_SET", SubjectCard = card, SubjectOwnerId = Owner(seat), SubjectSlotIndex = gate });
            if (_battle.Passives.Any(entry => entry.Card == card) && card.Definition.trigger_keys.Contains("ON_PLACED"))
            {
                Trigger(seat, new() { EventKey = "ON_PLACED", SubjectCard = card, SubjectOwnerId = Owner(seat) });
            }
            error = "";
            return true;
        }
        var kind = definition.target_kind;
        var target = kind == CardDefinition.TargetKind.Enemy ? Unit(Other(seat), slot) : Unit(seat, slot);
        if (kind is CardDefinition.TargetKind.Enemy or CardDefinition.TargetKind.AllyHero && target == null)
            return Fail("请选择存活的合法目标。", out error);
        if (definition.handler_key == "STAR_UP" && target?.Star >= 6) return Fail("该英雄已达到最高星级。", out error);
        var source = kind == CardDefinition.TargetKind.AllyHero ? target : _sides[seat].Units.FirstOrDefault(unit => unit?.Alive == true);
        var price = Quote(seat, card, source);
        cost = price.Pay;
        if (cost > Ap(seat)) return Fail($"该英雄使用此牌需要 {cost} AP。", out error);
        var oldStar = target?.Star ?? 0;
        var opposingDeck = _sides[Other(seat)].Deck;
        bool preempt = definition.handler_key == "UNDERMINE" && opposingDeck.Hand.Count == 0;
        if (preempt && _battle.PendingUndermine(opposingDeck.OwnerId) > 0) return Fail("敌方已有待结算的釜底抽薪。", out error);
        if (!Resolve(seat, card, source, target)) return Fail("卡牌效果未能结算。", out error);
        SetAp(seat, Ap(seat) - cost);
        deck.FinishPlayedCard(card);
        var owner = Owner(seat);
        _battle.CommitActiveCost(owner, price, definition.handler_key == "CHAIN_SCHEME");
        if (price.DrawAfter) DrawCards(seat, 1);
        if (definition.handler_key == "STAR_UP" && target != null && target.Star > oldStar && target.Definition is HeroDefinition hero)
        {
            target.GrantStarReward(hero.star_attack_choices[target.Star - 1], 0);
        }
        Log(seat, preempt ? $"预埋「釜底抽薪」，对手下回合正常抽牌后随机弃 {_battle.PendingUndermine(opposingDeck.OwnerId)} 张新牌"
            : $"使用「{definition.display_name}」");
        error = "";
        return true;
    }

    private void EndTurn(int seat)
    {
        Trigger(seat, new() { EventKey = "ALLY_TURN_ENDED" });
        _sides[seat].Deck.DiscardRemainingHand();
        SetAp(seat, 0);
        var owner = Owner(seat);
        if (_battle.RuntimeInts.GetValueOrDefault("chain_keep:" + owner) > 0)
            _battle.RuntimeInts["chain_keep:" + owner]--;
        else
        {
            _battle.RuntimeInts.Remove(Chain + owner);
            _battle.RuntimeInts.Remove("chain_keep:" + owner);
        }

        foreach (var unit in _sides[seat].Units.OfType<UnitState>())
        {
            CardApi.EndOwnTurnBuffs(unit);
            if (unit.RuntimeFlags.Remove("stealth"))
            {
                unit.RuntimeInts.Remove("stealth_bonus", out var bonus);
                unit.Attack = Math.Max(0, unit.Attack - bonus);
            }
            CardApi.TickGrudge(unit);
        }
        ResolveDeaths();
        if (Winner != Ongoing) return;
        _halfTurns++;
        if (_halfTurns % 2 == 0)
        {
            if (Round == RoundLimit) { TimedResult(); return; }
            _battle.AdvanceTurn();
        }
        StartTurn(Other(seat));
    }

    private void StartTurn(int seat)
    {
        ActiveSeat = seat;
        _sides[seat].Deck.TickCooldowns();
        var baseAp = _halfTurns == 0 ? OpeningAp : BattleState.DefaultActionPoints;
        var bonus = seat == 0 ? _battle.PlayerNextTurnBonus : _battle.EnemyNextTurnBonus;
        SetAp(seat, baseAp + bonus);
        if (seat == 0) _battle.PlayerNextTurnBonus = 0; else _battle.EnemyNextTurnBonus = 0;
        foreach (var unit in _sides[seat].Units.OfType<UnitState>().Where(unit => unit.Alive))
        {
            unit.HasAttackedThisTurn = false;
            unit.ExtraAttacksRemaining = 0;
            if (unit.RuntimeInts.TryGetValue("cicada_rounds", out var turns) && turns > 0)
            {
                if (turns > 1) unit.RuntimeInts["cicada_rounds"]--;
                else
                {
                    unit.RuntimeInts.Remove("cicada_rounds");
                    unit.RuntimeInts.Remove("cicada_heal_pct");
                }
            }
        }
        if (Round >= 6)
        {
            var fatigue = (Round - 5) * 3;
            foreach (var unit in _sides[seat].Units.OfType<UnitState>().Where(unit => unit.Alive))
                DamageResolution.Apply(new(null, unit, null, fatigue, "DUEL_FATIGUE", BypassShield: true), fatigue);
            Log(seat, $"疲劳造成 {fatigue} 点伤害");
        }
        ResolveDeaths();
        if (Winner != Ongoing) return;
        Trigger(Other(seat), new() { EventKey = "ENEMY_TURN_STARTED", SubjectOwnerId = Owner(seat) });
        Trigger(seat, new() { EventKey = "ALLY_TURN_STARTED" });
        Trigger(seat, new() { EventKey = "NEXT_ALLY_TURN_STARTED" });
        var drawn = DrawCards(seat, HandDraw);
        if (_battle.ResolveOpeningUndermine(_sides[seat].Deck, drawn) is int discarded)
            Log(seat, discarded > 0 ? $"受「釜底抽薪」影响，随机弃置 {discarded} 张新牌" : "未抽到可弃的新牌或受弃牌保护，「釜底抽薪」失效");
        Log(seat, $"第 {Round} 轮行动回合开始");
    }

    private bool Trigger(int seat, PassiveEventContext context)
    {
        var previous = _battle.CurrentPassiveEvent;
        _battle.CurrentPassiveEvent = context;
        var blocked = false;
        try
        {
            foreach (var trap in _battle.MatchingPassives(Owner(seat), context.EventKey).ToArray())
            {
                if (!_battle.Passives.Contains(trap) || !PassiveTriggerResolver.CanTrigger(trap, context, _battle)) continue;
                if (trap.Card.Definition.handler_key == "COUNTER_PASSIVE_SET" && !_battle.Passives.Any(entry => entry.Card == context.SubjectCard)) continue;
                var persist = PassiveTriggerResolver.StaysInGate(trap.Card, context.EventKey);
                if (!persist) _battle.RemovePassive(trap.Card);
                var stillLatent = trap.Card.Definition.handler_key == "DELAYED_FUSE" && trap.Card.RuntimeInts.GetValueOrDefault("latent", 2) > 1;
                var execution = Context(seat, trap.Card, context.SourceUnit, context.SubjectUnit);
                _resolver.Resolve(execution, out _);
                if (!stillLatent) Log(seat, $"伏牌「{trap.Card.Definition.display_name}」翻开并结算");
                if (!_battle.Passives.Any(entry => entry.Card == trap.Card))
                    PassiveTriggerResolver.FinishLeaving(_sides[seat].Deck, trap.Card);
                blocked |= execution.Cancelled;
                if (blocked && context.EventKey is "BEFORE_ATTACK" or "BEFORE_DRAW" or "BEFORE_DAMAGE") break;
            }
            if (context is { EventKey: "PASSIVE_SET", SubjectCard: {} submitted } && _battle.Passives.Any(entry => entry.Card == submitted))
            {
                var hand = _sides[seat].Deck.Hand;
                var reveal = hand.FirstOrDefault(card => card.Definition.handler_key == "COUNTER_PASSIVE_SET" && card.CanPlay);
                if (reveal != null)
                {
                    Resolve(seat, reveal);
                    _sides[seat].Deck.FinishPlayedCard(reveal);
                    Log(seat, "从手牌发动「揭穿」");
                }
            }
            // 延时引信被揭穿会再次打开伤害响应，嵌套事件不能重复消费这次离门。
            var removals = _battle.InvalidatedPassives.ToArray();
            _battle.InvalidatedPassives.Clear();
            foreach (var invalidated in removals)
            {
                var row = invalidated.OwnerId == Owner(0) ? 0 : 1;
                ExpansionPassiveEffects.OnInvalidated(Context(row, invalidated.Card, null, null));
                PassiveTriggerResolver.FinishLeaving(_sides[row].Deck, invalidated.Card, resolved: false);
                Log(row, $"伏牌「{invalidated.Card.Definition.display_name}」被揭穿");
            }
            return blocked;
        }
        finally { _battle.CurrentPassiveEvent = previous; }
    }

    private bool Resolve(int seat, CardInstance card, UnitState? source = null, UnitState? target = null)
    {
        var context = Context(seat, card, source, target);
        var result = _resolver.Resolve(context, out var error);
        if (!result && error != "CANCELLED") GD.PushWarning($"切磋牌效 {card.Definition.design_code}：{error}");
        return result;
    }

    private CardExecutionContext Context(int seat, CardInstance card, UnitState? source, UnitState? target) =>
        new() { State = _battle, Card = card, OwnerDeck = _sides[seat].Deck, OpponentDeck = _sides[Other(seat)].Deck,
            Source = source, Target = target, Log = info => Log(seat, info),
            DamageHandler = ApplyDamage, DrawHandler = count => DrawCards(seat, count) };

    private void ResolveDeaths()
    {
        if (Winner != Ongoing) return;
        for (var seat = 0; seat < 2; seat++)
        {
            foreach (var dead in _sides[seat].Units.OfType<UnitState>().Where(unit => !unit.Alive && !unit.DeathHandled))
            {
                dead.DeathHandled = true;
                Log(seat, $"{dead.Name} 倒下");
                Trigger(seat, new() { EventKey = "HERO_DIED", SubjectUnit = dead });
                if (dead.Alive) Log(seat, $"{dead.Name} 返回战场");
            }
        }
        for (var seat = 0; seat < 2; seat++)
            _battle.SetReserveHeroCount(Owner(seat), _sides[seat].Reserve == null ? 0 : 1);
        switch (_battle.EvaluateOutcome())
        {
            case BattleOutcome.PlayerVictory: Finish(0, "玩家 2 的英雄全部倒下。"); break;
            case BattleOutcome.EnemyVictory: Finish(1, "玩家 1 的英雄全部倒下。"); break;
            case BattleOutcome.Draw: Finish(Draw, "双方英雄同时倒下。"); break;
        }
    }

    private void TimedResult()
    {
        var score = _sides.Select(side => side.Units.OfType<UnitState>().Sum(unit => (int)(500L * unit.Hp / Math.Max(1, unit.MaxHp)))).ToArray();
        Finish(score[0] == score[1] ? Draw : score[0] > score[1] ? 0 : 1, $"轮数上限。剩余总生命占比 {score[0] / 10.0:0.#}% 比 {score[1] / 10.0:0.#}%。");
    }

    private void Finish(int winner, string reason)
    {
        Winner = winner;
        _resultReason = reason;
        if (winner >= 0) _sides[winner].Wins++;
    }

    private void Synchronize() => _battle.SynchronizeUnits(_sides[0].Units.OfType<UnitState>(), _sides[1].Units.OfType<UnitState>());
    private int GateCount(int seat) => _battle.Passives.Count(card => card.OwnerId == Owner(seat));
    private UnitState? Unit(int seat, int slot) => ValidIndex(slot, 2) && _sides[seat].Units[slot] is { Alive: true } unit ? unit : null;
    private int Cost(int seat, CardInstance card) => Quote(seat, card, null).Pay;
    private BattleState.CardPrice Quote(int seat, CardInstance card, UnitState? source)
    {
        // 选人前展示可用的最低价，选人后以实际星级复核。
        bool upgraded = card.Definition.handler_key == "BACKLASH_CURSE" &&
            (source != null ? source.Star >= 4 : !_sides[seat].Units.Any(unit => unit is { Alive: true, Star: < 4 }));
        return _battle.QuoteCardCost(card, Owner(seat), Ap(seat), false, upgraded);
    }
    private int Ap(int seat) => seat == 0 ? _battle.PlayerActionPoints : _battle.EnemyActionPoints;
    private void SetAp(int seat, int ap) { if (seat == 0) _battle.PlayerActionPoints = Math.Max(0, ap); else _battle.EnemyActionPoints = Math.Max(0, ap); }
    private static PvpHeroView HeroView(UnitState unit, bool permitAttack) =>
        new(unit.Id, unit.Name, unit.Type, unit.Hp, unit.MaxHp, unit.Attack, unit.ShieldPoints, unit.Star, permitAttack && CanAttack(unit));
    private static bool CanAttack(UnitState unit) => unit.Alive && unit.CanAttack && (!unit.HasAttackedThisTurn || unit.ExtraAttacksRemaining > 0);
    private static bool ValidIndex(int index, int count) => index >= 0 && index < count;
    private static int Other(int seat) => 1 - seat;
    private static string Owner(int seat) => seat == 0 ? "player" : "ai";
    private static bool Fail(string message, out string error) { error = message; return false; }
    private void Log(int seat, string message)
    {
        _log.Add($"玩家 {seat + 1} · {message}");
        if (_log.Count > 7) _log.RemoveAt(0);
    }

    public void Dispose() => _resolver.Dispose();

    private sealed class Side
    {
        public DeckState Deck = new();
        public UnitState?[] Units { get; } = new UnitState?[2];
        public HeroDefinition? Opening, Reserve;
        public bool Ready, Rematch, RedrawUsed;
        public int Preset, Wins;
    }
}
