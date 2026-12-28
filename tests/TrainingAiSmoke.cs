using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;

// 在真实训练场固定手牌和站位，保留正式选牌、Lua、技能、反伤和回合结算。
public partial class TrainingAiSmoke : Node
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private TrainingArena _arena = null!;
    private BattleState _battle = null!;

    public override async void _Ready()
    {
        var speed = Engine.TimeScale;
        var code = 0;
        try
        {
            Engine.TimeScale = 4;
            StoryRun.StartTraining();
            BattleScenarioSession.Clear();
            _arena = GD.Load<PackedScene>("res://scenes/training_arena.tscn").Instantiate<TrainingArena>();
            AddChild(_arena);
            await Frame();
            _battle = (BattleState)typeof(TrainingArena).GetField("_battle", Private)!.GetValue(_arena)!;
            CheckStrategyTags();
            await SwordAndBloodPrice();
            await TwoCardCombo();
            await ResourceAndGateChoices();
            await DyingWishOnExposure();
            await ConditionalCards();
            await TrainingComboWindows();
            await UpgradeBeforeAttacking();
            await ReviveAfterUpgrade();
            await ObjectionTiming();
            await CageAllowsCards();
            await TauntAndSilence();
            await EnemyTauntExpires();
            await NormalAndDummyPhases();
        }
        catch (Exception error)
        {
            GD.PushError("TRAINING_AI_SMOKE_FAILED " + error);
            code = 1;
        }
        Engine.TimeScale = speed;
        if (IsInstanceValid(_arena)) _arena.QueueFree();
        await Frame();
        _arena = null!;
        _battle = null!;
        if (IsInstanceValid(AudioManager.Instance)) AudioManager.Instance.QueueFree();
        await Frame();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        await ToSignal(GetTree().CreateTimer(.35, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
        if (code == 0) GD.Print("TRAINING_AI_SMOKE_OK");
        GetTree().Quit(code);
    }

    private void ResetBoard(bool dummy = false)
    {
        _arena.GetNode<CheckButton>("%DummyMode").SetPressedNoSignal(dummy);
        _arena.ResetTraining();
        _battle.PlayerDeck.Setup([], "player");
        _battle.EnemyDeck.Setup([], "ai");
    }

    // 从基础资源创建单位，避免训练存档中的研究加成改变断言。
    private UnitState Place(int role, bool ai, int index = 0)
    {
        var hero = _arena.content.heroes.Single(h => h.character_number == role);
        var unit = new HeroCardInstance(hero, ai ? "ai" : "player").Deploy();
        _arena.GetNode<HBoxContainer>(ai ? "%EnemyRow" : "%AllyRow").GetChild<UnitSlot>(index).SetUnit(unit);
        return unit;
    }

    private void StackCard(string code) =>
        _battle.EnemyDeck.Setup([_arena.content.cards.Single(c => c.design_code == code)], "ai");

    private async Task Play(string method)
    {
        _arena.RefreshAll();
        await Frame();
        var action = typeof(TrainingArena).GetMethod(method, Private)?.Invoke(_arena,
            method == "PlayTrainingAiTurn" ? [Type.Missing] : null) as Task
            ?? throw new MissingMethodException(nameof(TrainingArena), method);
        var deadline = Time.GetTicksMsec() + 15000;
        while (!action.IsCompleted)
        {
            if (Time.GetTicksMsec() >= deadline) throw new TimeoutException($"{method} 未结束，请检查 AI 是否在等待玩家操作");
            await Frame();
        }
        await action;
    }

    private void CheckStrategyTags()
    {
        foreach (var card in _arena.content.cards)
        {
            var tags = card.tags.Where(t => !t.StartsWith("扩展包", StringComparison.Ordinal)).ToArray();
            Check(tags.Length >= 2 && tags.All(t => !string.IsNullOrWhiteSpace(t)) &&
                tags.Distinct().Count() == tags.Length && card.tags[0] == tags[0],
                $"{card.design_code} 未加载主策略与补充词条");
        }
        var sword = _arena.content.cards.Single(c => c.design_code == "TA-010");
        var charge = _arena.content.cards.Single(c => c.design_code == "TA-018");
        Check(sword.tags[0] == "增攻" && sword.tags.Contains("额外攻击") && !sword.tags.Contains("蓄力")
            && charge.tags.Contains("蓄力"), "即时连击和延迟追加攻击应能通过词条区分");
    }

    private async Task TwoCardCombo()
    {
        ResetBoard();
        var blade = Place(2, true);
        var guard = Place(1, false);
        var deck = _battle.EnemyDeck;
        deck.Setup(_arena.content.cards.Where(c => c.design_code is "TA-002" or "TA-010"), "ai");
        var hand = deck.Draw(2).ToArray();
        int initial = _battle.EnemyActionPoints;
        await Play("PlayTrainingAiTurn");
        Check(hand.Length == 2 && hand.All(deck.DiscardPile.Contains), "应能在部署期用升星和村好剑组合");
        Check(blade.Star == 1 && blade.ExtraAttacksRemaining == 0 && guard.Hp < guard.MaxHp &&
            _battle.EnemyActionPoints == initial - hand.Sum(card => card.Definition.action_cost) - 2,
            "两张增益牌应在普攻前生效，后续两次普攻分别支付行动点");
    }

    private async Task ResourceAndGateChoices()
    {
        void Setup(params string[] codes)
        {
            ResetBoard();
            Place(1, true).HasAttackedThisTurn = true;
            Place(1, false);
            _battle.EnemyDeck.Setup(codes.Select(code => _arena.content.cards.Single(c => c.design_code == code)), "ai");
            _battle.EnemyDeck.Draw(codes.Length);
        }

        Setup("TA-008", "TA-011");
        _battle.EnemyActionPoints = 0;
        foreach (var card in _battle.EnemyDeck.Hand)
        {
            Check(!CardApi.MeetsMinimumAp(card, 0) && CardApi.MeetsMinimumAp(card, 1), "X 费原牌最少需要 1 行动点");
            var copy = new CardInstance(card.Definition, "ai") { IsTemporaryCopy = true, RuntimeCostOverride = 0 };
            Check(CardApi.MeetsMinimumAp(copy, 0), "零费复制应保留豁免");
        }
        await Play("PlayTrainingAiTurn");
        Check(_battle.EnemyDeck.Hand.Count == 2 && _battle.EnemyNextTurnActionPointsOverride == null,
            "没有行动点时不应尝试打出 X 费原牌");

        Setup("TA-008");
        _battle.EnemyActionPoints = 2;
        await Play("PlayTrainingAiTurn");
        Check(_battle.EnemyDeck.Hand.Count == 1, "不能用机关算尽把下回合 5 点降到 3 点");
        _battle.EnemyActionPoints = 5;
        await Play("PlayTrainingAiTurn");
        Check(_battle.EnemyNextTurnActionPointsOverride == 6, "可提高下回合行动点时应允许存费");

        Setup("TP-016", "TP-019");
        await Play("PlayTrainingAiTurn");
        Check(_battle.Passives.Count == 0 && _battle.EnemyDeck.Hand.Count == 2, "战门空置时不应盲放连锁或血祭");
        foreach (var code in new[] { "TP-016", "TP-019" })
        {
            Setup(code, "TP-006");
            await Play("PlayTrainingAiTurn");
            Check(_battle.Passives.Select(p => p.Card.Definition.design_code).SequenceEqual(new[] { "TP-006", code }),
                $"应先设风暴，再重新判断 {code} 的配合条件");
        }

        Setup("TA-002", "TA-026");
        var player = _battle.PlayerDeck;
        player.Setup([_arena.content.cards.Single(c => c.design_code == "TA-005")], "player");
        player.Discard(player.Draw().Single());
        await Play("PlayTrainingAiTurn");
        Check(_battle.EnemyDeck.Hand.Single().Definition.design_code == "TA-026", "最后一次出牌不应复制即将放逐的牌");
        await Play("PlayTrainingAiTurn");
        Check(_battle.EnemyDeck.Hand.Count == 0 && _battle.PlayerUnits.Single().Hp < _battle.PlayerUnits.Single().MaxHp,
            "有两次出牌机会时应允许偷天换日并打出复制牌");
    }

    private async Task DyingWishOnExposure()
    {
        ResetBoard();
        var guard = Place(1, true);
        guard.Hp = 40;
        guard.HasAttackedThisTurn = true;
        Place(1, false);
        var player = _battle.PlayerDeck;
        player.Setup([_arena.content.cards.Single(c => c.design_code == "TP-003")], "player");
        player.Draw();
        StackCard("TP-020");
        _battle.EnemyDeck.Draw();
        await Play("PlayTrainingAiTurn");
        Check(guard.Hp == 55 && _battle.Passives.Count == 0 && player.Hand.Count == 0,
            "手牌揭穿死不瞑目后应离开战门并回复 15 点生命");
    }

    // 混合卡组的自对弈不会自行制造绑定，也在选牌前完成了普通部署，单独构造合法窗口。
    private async Task ConditionalCards()
    {
        ResetBoard();
        var priest = Place(4, false);
        var guard = Place(1, true);
        guard.HasAttackedThisTurn = true;
        StackCard("TA-023");
        var mirror = _battle.EnemyDeck.Draw().Single();
        priest.LinkedEnemy = 0;
        await Play("PlayTrainingAiTurn");
        Check(_battle.EnemyDeck.Hand.Contains(mirror), "仅有过期槽位不能发动破镜重圆");
        typeof(TrainingArena).GetMethod("ApplyHeroSkill", Private)!.Invoke(_arena, [priest, 1, 0, false]);
        var prior = _battle.EnemyActionPoints;
        await Play("PlayTrainingAiTurn");
        Check(_battle.EnemyDeck.DiscardPile.Contains(mirror) && priest.LinkTurns == 0 && priest.LinkedEnemy == -1
            && priest.Hp == priest.MaxHp - 8 && guard.Hp == guard.MaxHp - 8 && _battle.EnemyActionPoints == prior - 1,
            "共衰生效后，破镜重圆应支付 1 点、解除绑定并让双方各损失 8 生命");

        foreach (var star in new[] { 0, 1, 4, 5 })
        {
            ResetBoard();
            Place(1, false);
            var source = Place(3, true, 2);
            source.Star = star;
            var bag = (System.Collections.Generic.List<HeroCardInstance>)typeof(TrainingArena)
                .GetField("_aiHeroBag", Private)!.GetValue(_arena)!;
            bag.RemoveAll(h => h.Definition.character_number == 3);
            _battle.SetReserveHeroCount("ai", bag.Count);
            StackCard("TA-024");
            var card = _battle.EnemyDeck.Draw().Single();
            _battle.EnemyActionPoints = 2;
            await Play("PlayTrainingAiTurn");
            var first = _arena.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(0);
            var deployed = first.Unit!;
            Check(_battle.EnemyDeck.DiscardPile.Contains(card) && _battle.EnemyActionPoints == 0
                && deployed is { ShieldPoints: 15 } && _battle.EnemyReserveHeroCount == 2 && bag.Count == 2,
                "天降神兵须支付 2 点并将带 15 盾的候补部署到最左空位");
            var def = (HeroDefinition)deployed.Definition;
            Check(deployed.Star == (star > 0 ? 1 : 0) && deployed.Attack == def.attack + (star > 0 ? def.star_attack_choices[0] : 0),
                "使用者至少一星时，援军应实际获得一星攻击奖励");
            await Play("AiDeploy");
            Check(bag.Count == 2, "天降神兵和普通部署不能在同一回合重复使用");
            var tick = typeof(TrainingArena).GetMethod("TickFullRounds", Private)!;
            for (int round = 1; round <= 3; round++)
            {
                typeof(TrainingArena).GetField("_turn", Private)!.SetValue(_arena, round);
                _battle.Turn = round;
                tick.Invoke(_arena, null);
                Check(first.Unit == deployed && deployed.Star == (star >= 1 ? 1 : 0) &&
                    !deployed.RuntimeInts.ContainsKey("temporary_rounds"), "新援军不应被旧版离场倒计时移除");
            }
            if (star == 1)
            {
                deployed.LowerStarTo(0);
                Check(deployed.Attack == def.attack, "援军失去首星应撤回实际攻击强化");
            }
        }
    }

    private async Task TrainingComboWindows()
    {
        // 神无月自己创造绑定，而非测试代码预填绑定回合。
        foreach (bool safe in new[] { true, false })
        {
            ResetBoard();
            var priest = Place(4, true);
            priest.HasAttackedThisTurn = true;
            if (!safe) priest.Hp = 5;
            var blade = Place(2, false);
            blade.Hp = 7;
            StackCard("TA-023");
            var card = _battle.EnemyDeck.Draw().Single();
            await Play("PlayTrainingAiTurn");
            Check(safe ? !blade.Alive && priest.Hp == priest.MaxHp - 8 && _battle.EnemyDeck.DiscardPile.Contains(card)
                : blade.Hp == 7 && priest.Alive && _battle.EnemyDeck.Hand.Contains(card),
                "神无月只应在能承受绑定伤害时与破镜重圆配合");
            Check(priest.LinkTurns == 0 && priest.LinkedEnemy == -1, "解绑定后不能保留旧目标");
        }

        ResetBoard();
        var caster = Place(4, true);
        var linked = Place(1, false);
        int before = linked.Attack;
        typeof(TrainingArena).GetMethod("ApplyHeroSkill", Private)!.Invoke(_arena, [caster, 1, 0, true]);
        for (int i = 0; i < 3; ++i)
            typeof(TrainingArena).GetMethod("TickTrainingAiSkills", Private)!.Invoke(_arena, null);
        Check(linked.Attack == before - 2 && caster.LinkTurns == 0 && caster.LinkedEnemy == -1,
            "共衰应只倒计时两次并清理绑定槽位");

        foreach (var (star, countered) in new[] { (0, false), (1, false), (5, true) })
        {
            ResetBoard();
            Place(1, false);
            var source = Place(3, true, 2);
            source.Star = star;
            var bag = (System.Collections.Generic.List<HeroCardInstance>)typeof(TrainingArena)
                .GetField("_aiHeroBag", Private)!.GetValue(_arena)!;
            bag.RemoveAll(h => h.Definition.character_number == 3);
            _battle.SetReserveHeroCount("ai", bag.Count);
            // 两张伏牌在己方回合结束时都留在战门，便于核对已用的出牌次数。
            _battle.EnemyDeck.Setup(_arena.content.cards.Where(c => c.design_code is "TA-024" or "TP-004" or "TP-008"), "ai");
            if (countered) _battle.RuntimeFlags.Add("cancel_active:ai");
            await Play("EnemyPhase");
            Check(_battle.EnemyReserveHeroCount == 2 && _battle.EnemyUnits.Count == 2
                && _battle.EnemyUnits.Any(u => u != source && u.Star == 1) == (star >= 1 && !countered),
                "零星满血优先普通部署，天降神兵被抵消后应回退普通部署");
            Check(_battle.Passives.Count(p => p.OwnerId == "ai") == (star < 1 ? 2 : 1),
                $"部署锦囊被抵消也占用一次出牌名额，使用者 {star} 星，反制 {countered}，留下 {_battle.Passives.Count} 张伏牌");
        }

        ResetBoard();
        Place(1, false);
        Place(1, true).HasAttackedThisTurn = true;
        _battle.EnemyDeck.Setup(_arena.content.cards.Where(c => c.design_code is "TA-030" or "TP-008"), "ai");
        _battle.EnemyDeck.Draw(2);
        await Play("PlayTrainingAiTurn");
        Check(_battle.Passives.Any(p => p.Card.Definition.design_code == "TP-008") &&
            _battle.PendingUndermine("player") == 0 && _battle.EnemyDeck.Hand.Single().Definition.design_code == "TA-030",
            "已准备拦截抽牌时不再重复预埋弃牌");

        foreach (var star in new[] { 0, 3 })
        {
            ResetBoard();
            Place(1, false);
            var user = Place(1, true);
            user.Star = star;
            user.HasAttackedThisTurn = true;
            _battle.EnemyDeck.Setup(_arena.content.cards.Where(c => c.design_code is "TA-006" or "TA-030"), "ai");
            _battle.EnemyDeck.Draw(2);
            _battle.EnemyActionPoints = 2;
            await Play("PlayTrainingAiTurn");
            Check(star == 0 ? user.ShieldPoints > 0 && _battle.PendingUndermine("player") == 0
                : user.ShieldPoints == 0 && _battle.PendingUndermine("player") == 2,
                "行动力只够打一张牌时，低星优先护盾，三星可优先预埋弃两张牌");
        }
    }

    private async Task SwordAndBloodPrice()
    {
        ResetBoard();
        var blade = Place(2, true);
        var target = Place(4, false);
        StackCard("TA-010");
        var sword = _battle.EnemyDeck.Draw().Single();
        var ap = _battle.EnemyActionPoints;
        await Play("PlayTrainingAiTurn");
        Check(_battle.EnemyDeck.DiscardPile.Contains(sword), "AI 未结算村好剑");
        Check(blade.SkillTurns > 0 && blade.Cooldown > 0, "椿偶未开血价或技能未进入冷却");
        Check(blade.HasAttackedThisTurn && blade.ExtraAttacksRemaining == 0
            && _battle.EnemyActionPoints == ap - sword.Definition.action_cost - 2,
            $"村好剑应允许首轮多打一次，实际剩余 AP {_battle.EnemyActionPoints}，额外次数 {blade.ExtraAttacksRemaining}");
        var damage = target.MaxHp - target.Hp;
        Check(damage == 2 * BattleRules.CalculateAttackValue(blade, target),
            $"两次攻击均应享受村好剑与血价，实际伤害 {damage}");
    }

    private async Task UpgradeBeforeAttacking()
    {
        ResetBoard();
        var priest = Place(4, true);
        var blade = Place(2, true, 1);
        var target = Place(3, false);
        StackCard("TA-002");
        var star = _battle.EnemyDeck.Draw().Single();
        var attack = blade.Attack;
        await Play("PlayTrainingAiTurn");
        Check(_battle.EnemyDeck.DiscardPile.Contains(star) && priest.Star == 0 && blade.Star == 1
            && blade.Attack == attack + ((HeroDefinition)blade.Definition).star_attack_choices[0],
            $"应优先升星高输出椿偶，实际神无月 {priest.Star} 星，椿偶 {blade.Star} 星、攻击 {blade.Attack}");
        Check(blade.HasAttackedThisTurn && !priest.HasAttackedThisTurn, "部署期应只让高输出英雄执行一次基础普攻");
        Check(target.MaxHp - target.Hp == BattleRules.CalculateAttackValue(blade, target), "升星未在本回合攻击前生效");
    }

    private async Task ReviveAfterUpgrade()
    {
        ResetBoard();
        var blade = Place(2, true);
        var guard = Place(1, false);
        var baseAttack = blade.Attack;
        var oneStar = ((HeroDefinition)blade.Definition).star_attack_choices[0];
        StackCard("TA-002");
        _battle.EnemyDeck.Draw();
        await Play("PlayTrainingAiTurn");
        Check(blade.Star == 1 && blade.Attack == baseAttack + oneStar, "复活测试未实际打出升星");

        using var resolver = new CardResolver();
        void Revive(UnitState unit, bool ai = false)
        {
            unit.Hp = 0;
            unit.DeathHandled = true;
            var ctx = new CardExecutionContext {
                State = _battle, Target = unit, Log = _ => { },
                Card = new(_arena.content.cards.Single(c => c.design_code == "TP-004"), ai ? "ai" : "player"),
                OwnerDeck = ai ? _battle.EnemyDeck : _battle.PlayerDeck,
                OpponentDeck = ai ? _battle.PlayerDeck : _battle.EnemyDeck
            };
            Check(resolver.Resolve(ctx, out var error) && unit.Alive && !unit.DeathHandled, $"杀出冥界未生效 {error}");
        }

        // 玩家选四星生命。读档后必须仍然知道当时选了哪一项。
        var guardDef = (HeroDefinition)guard.Definition;
        guard.MaxHp += 50;
        var maxHp = guard.MaxHp;
        guard.Star = 4;
        var choose = (Task)typeof(TrainingArena).GetMethod("ApplyStarStats", Private)!.Invoke(_arena, [guard, 3, false])!;
        var dialog = _arena.GetNode<ConfirmationDialog>("%StarChoiceDialog");
        Check(dialog.Visible, "升至四星应允许玩家选择强化");
        dialog.Hide();
        dialog.EmitSignal(AcceptDialog.SignalName.Canceled);
        await choose;
        Check(guard.MaxHp == maxHp + guardDef.star_hp_choices[3], "四星生命强化未发放");
        int reviveHp = (int)Math.Round(guard.MaxHp * .4, MidpointRounding.AwayFromZero);
        blade.Attack += 5;
        blade.RuntimeInts["sword_bonus"] = 5;
        var save = JsonSerializer.Deserialize<BattleSave>(JsonSerializer.Serialize(_arena.CaptureSave()))!;
        void Restore() => typeof(TrainingArena).GetMethod("RestoreSave", Private)!.Invoke(_arena, [save]);
        Restore();
        UnitState First(string row) => _arena.GetNode<HBoxContainer>(row).GetChild<UnitSlot>(0).Unit!;
        blade = First("%EnemyRow");
        guard = First("%AllyRow");
        Revive(blade, ai: true);
        Check(blade.Star == 0 && blade.Attack == baseAttack + 5, "降星应只扣本档攻击，保留村好剑");
        CardApi.EndOwnTurnBuffs(blade);
        Check(blade.Attack == baseAttack, "临时增攻结束后应回到零星攻击");
        StackCard("TA-002");
        _battle.EnemyDeck.Draw();
        await Play("PlayTrainingAiTurn");
        Check(blade.Star == 1 && blade.Attack == baseAttack + oneStar, "复活再升星不能叠领攻击");

        Revive(guard);
        Check(guard.Star == 3 && guard.MaxHp == maxHp && guard.Hp == reviveHp,
            "应先按死亡时上限恢复 40%，再撤销四星生命，保留独立加成");
        var attack = guard.Attack;
        var role = guard.Type;
        guard.Star = 6;
        await (Task)typeof(TrainingArena).GetMethod("ApplyStarStats", Private)!.Invoke(_arena, [guard, 5, false])!;
        Check(guard.Type == "无职业", "到六星时应转为无职业");
        Revive(guard);
        Check(guard.Star == 5 && guard.Type == role && guard.Attack == attack && guard.MaxHp == maxHp,
            "失去六星应恢复职业和两项属性");
        guard.Star = 1; // 天降神兵直接赋星，未领过属性。
        Revive(guard);
        Revive(guard);
        Check(guard.Star == 0 && guard.Attack == attack && guard.MaxHp == maxHp, "临时星级和零星复活不能误扣属性");

        var priest = Place(4, false, 1);
        int basePriest = priest.Attack;
        priest.Star = 1;
        priest.GrantStarReward(10, 0);
        priest.GrudgeStacks = 3;
        priest.GrudgeAttackPenaltyPerStack = 2;
        priest.Attack -= 6;
        Revive(priest);
        for (int i = 0; i < 3; ++i) CardApi.TickGrudge(priest);
        Check(priest.Attack == basePriest, "减攻使降星攻击触底后，怨恨到期不能返还已撤回的升星奖励");

        save.PlayerSlots[0]!.StarRewards = null;
        Restore();
        guard = First("%AllyRow");
        var legacyMax = guard.MaxHp;
        Revive(guard);
        guard.Star = 4;
        guard.GrantStarReward(guardDef.star_attack_choices[3], 0);
        Check(guard.Attack == attack && guard.MaxHp == legacyMax, "旧存档无法判断玩家路线，不误扣也不重复发奖");
    }

    private async Task ObjectionTiming()
    {
        ResetBoard();
        var guard = Place(1, true);
        var other = Place(1, false);
        StackCard("TP-001");
        var objection = _battle.EnemyDeck.Draw().Single();
        await Play("PlayTrainingAiTurn");
        Check(guard.HasAttackedThisTurn && guard.Hp < guard.MaxHp && other.Hp < other.MaxHp &&
            _battle.Passives.Any(p => p.Card == objection), "轻微反伤应先攻击，后设异议保留给下一击");

        ResetBoard();
        var priest = Place(4, true);
        priest.CeasefireTurns = 1;
        var foe = Place(4, false);
        foe.Attack = 34;
        StackCard("TP-001");
        objection = _battle.EnemyDeck.Draw().Single();
        await Play("PlayTrainingAiTurn");
        Check(priest.HasAttackedThisTurn && priest.Hp == priest.MaxHp && _battle.EnemyDeck.DiscardPile.Contains(objection),
            "高额反伤仍应允许先设异议，再用异议挡住自己的反伤");

        ResetBoard();
        guard = Place(1, true);
        Place(1, false);
        StackCard("TP-025");
        var substitute = _battle.EnemyDeck.Draw().Single();
        var initialAp = _battle.EnemyActionPoints;
        await Play("PlayTrainingAiTurn");
        Check(guard.HasAttackedThisTurn && guard.Hp < guard.MaxHp && _battle.Passives.Any(p => p.Card == substitute)
            && substitute.Definition.action_cost == 2 && _battle.EnemyActionPoints == initialAp - 3,
            "两费替身术不应被小额反伤消耗");
        var ally = _arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(0);
        var foeSlot = _arena.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(0);
        guard.Hp = 1;
        ally.Activate();
        foeSlot.Activate();
        await _arena.ConfirmAttack();
        Check(guard.Hp == 1 && guard.ShieldPoints == 38 && _battle.EnemyDeck.DiscardPile.Contains(substitute)
            && _battle.Passives.All(p => p.Card != substitute), "致命一击应被替身术抵消，荆铁获得 38 护盾并弃掉伏牌");
    }

    private async Task CageAllowsCards()
    {
        ResetBoard();
        var cage = _arena.content.cards.Single(c => c.design_code == "TP-010");
        Check(cage.action_cost == 1 && cage.tags.SequenceEqual(new[] { "控制", "禁攻", "沉默" }), "囚笼费用或策略词条错误");
        var target = Place(3, false);
        Check(_battle.RestorePassive("player", 0, new(cage)), "无法设置囚笼");
        _battle.EnemyDeck.Setup(_arena.content.cards.Where(c => c.design_code is "TA-005" or "TP-001"), "ai");
        await Play("EnemyPhase");
        var enemy = _battle.EnemyUnits.Single();
        Check(!enemy.HasAttackedThisTurn && enemy.Cooldown == 0 && target.MaxHp - target.Hp == 25 &&
            _battle.Passives.Any(p => p.OwnerId == "ai" && p.Card.Definition.design_code == "TP-001") &&
            !_battle.HeroActionsRestricted("ai"), "囚笼下敌方应能部署、打伤害锦囊和盖伏牌，且只限制一个战斗阶段");

        ResetBoard();
        foreach (var field in new[] { "_heroBag", "_aiHeroBag" })
            ((System.Collections.IList)typeof(TrainingArena).GetField(field, Private)!.GetValue(_arena)!).Clear();
        _battle.SetReserveHeroCount("player", 0);
        _battle.SetReserveHeroCount("ai", 0);
        Place(2, false);
        Place(1, true);
        Check(_battle.RestorePassive("ai", 0, new(cage, "ai")), "无法设置敌方囚笼");
        _battle.PlayerDeck.Setup(_arena.content.cards.Where(c => c.design_code is "TA-005" or "TP-001"), "player");
        await Play("EndTurn");
        Check(_battle.HeroActionsRestricted("player"), "囚笼未在我方战斗阶段开始时触发");
        var save = _arena.CaptureSave();
        typeof(TrainingArena).GetMethod("RestoreSave", Private)!.Invoke(_arena, [save]);
        var source = _arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(0);
        var defender = _arena.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(0);
        var blade = source.Unit!;
        var before = defender.Unit!.Hp;
        var ap = _battle.PlayerActionPoints;
        blade.ExtraAttacksRemaining = 1;
        blade.HasAttackedThisTurn = true;
        source.Activate();
        _arena.ExecuteSkill(0);
        defender.Activate();
        await _arena.ConfirmAttack();
        Check(_battle.HeroActionsRestricted("player") && blade.Cooldown == 0 && blade.ExtraAttacksRemaining == 1 &&
            defender.Unit.Hp == before && _battle.PlayerActionPoints == ap, "读档后囚笼应阻止英雄技能和追加普攻，且不扣 AP");
        var readout = BattleReadout.Unit(blade, false, heroActionsRestricted: true);
        Check(readout.Contains("囚笼") && !readout.Contains("额外普攻"), "战况不应展示不可用的追击");

        async Task ClickCard(string code, UnitSlot? slot)
        {
            var tile = _arena.GetNode<HandFan>("%Hand").GetChildren().OfType<CardTile>().Single(t => t.Card.Definition.design_code == code);
            tile.EmitSignal(Button.SignalName.Pressed);
            if (slot == null) tile.EmitSignal(Button.SignalName.Pressed);
            else { slot.Activate(); slot.Activate(); }
            var deadline = Time.GetTicksMsec() + 10000;
            do { await Frame(); }
            while ((bool)typeof(TrainingArena).GetField("_resolvingAction", Private)!.GetValue(_arena)! && Time.GetTicksMsec() < deadline);
        }
        await ClickCard("TA-005", defender);
        Check(defender.Unit.Hp == before - 25, "玩家受囚笼限制时仍能选择敌方目标并使用主动锦囊");
        await ClickCard("TP-001", null);
        Check(_battle.Passives.Any(p => p.OwnerId == "player" && p.Card.Definition.design_code == "TP-001"),
            "玩家受囚笼限制时仍能设置伏牌");
        // 敌方测试牌堆只剩刚弃掉的一张囚笼，隔离下回合回洗再设的影响。
        Check(_battle.EnemyDeck.DiscardPile.Single().Definition == cage, "敌方囚笼应在结算后进入弃牌堆");
        _battle.EnemyDeck.Setup([], "ai");
        await Play("EndTurn");
        Check(!_battle.HeroActionsRestricted("player") && !blade.HasAttackedThisTurn && blade.ExtraAttacksRemaining == 0,
            "我方下一阶段应恢复行动，追加次数不跨回合");
        source.Activate();
        defender.Activate();
        await _arena.ConfirmAttack();
        Check(blade.HasAttackedThisTurn, "囚笼解除后可正常普攻");
    }

    private async Task TauntAndSilence()
    {
        ResetBoard();
        var blade = Place(2, true);
        blade.CeasefireTurns = 2;
        var bait = Place(4, false);
        bait.Hp = 1;
        var guard = Place(1, false, 1);
        guard.TauntTurns = 2;
        await Play("PlayTrainingAiTurn");
        Check(blade.SkillTurns == 0 && blade.Cooldown == 0, "沉默期间不应施放血价");
        Check(blade.HasAttackedThisTurn && bait.Hp == 1 && guard.Hp < guard.MaxHp,
            "沉默仍可普攻，但攻击必须落到正在嘲讽的荆铁身上");
    }

    private async Task EnemyTauntExpires()
    {
        ResetBoard();
        // 锁定场上三人，避免后续部署或反伤先行击倒需要保护的队友。
        foreach (var field in new[] { "_heroBag", "_aiHeroBag" })
            ((System.Collections.IList)typeof(TrainingArena).GetField(field, Private)!.GetValue(_arena)!).Clear();
        _battle.SetReserveHeroCount("player", 0);
        _battle.SetReserveHeroCount("ai", 0);
        var blade = Place(2, false);
        blade.CanRetaliate = false;
        var priest = Place(4, true);
        priest.Hp = 20;
        var guard = Place(1, true, 1);
        var source = _arena.GetNode<HBoxContainer>("%AllyRow").GetChild<UnitSlot>(0);
        var target = _arena.GetNode<HBoxContainer>("%EnemyRow").GetChild<UnitSlot>(0);

        // 不写入技能持续时间。由敌方 AI 自行施放，之后每个敌方回合开始自然倒计时。
        for (var remaining = 2; remaining >= 0; remaining--)
        {
            var cooldown = guard.Cooldown;
            await Play("EndTurn");
            Check(guard.TauntTurns == remaining && guard.Cooldown > 0
                && (remaining == 2 || guard.Cooldown == cooldown - 1),
                $"第 {_battle.Turn} 回合敌方荆铁应剩 {remaining} 回合嘲讽，实际 {guard.TauntTurns}，冷却 {guard.Cooldown}");
            var guardHp = guard.Hp;
            var priestHp = priest.Hp;
            source.Activate();
            target.Activate();
            await _arena.ConfirmAttack();
            Check(blade.HasAttackedThisTurn, "我方确认普攻后未消耗攻击次数");
            if (remaining > 0)
                Check(guard.Hp < guardHp && priest.Hp == priestHp, "敌方嘲讽应保护神无月两个完整的我方回合");
            else
                Check(guard.Hp == guardHp && priest.Hp < priestHp, "嘲讽到期后普攻应命中原本选中的神无月");
        }
    }

    private async Task NormalAndDummyPhases()
    {
        // 完整敌方回合会统一弃掉剩余手牌，故以实际掉血验证是否打出了唯一的锦囊。
        ResetBoard();
        var target = Place(3, false);
        StackCard("TA-005");
        await Play("EnemyPhase");
        var attacker = _battle.EnemyUnits.Single();
        var damage = target.MaxHp - target.Hp;
        Check(attacker.HasAttackedThisTurn && damage == BattleRules.CalculateAttackValue(attacker, target) + 25,
            $"正常训练应部署、普攻并打出暴力手段，实际 {attacker.Name} 共造成 {damage} 点伤害");

        ResetBoard(dummy: true);
        target = Place(3, false);
        StackCard("TA-005");
        var dummies = _battle.EnemyUnits.ToArray();
        await Play("EnemyPhase");
        Check(dummies.Length > 0 && _battle.EnemyUnits.SequenceEqual(dummies)
            && dummies.All(u => !u.HasAttackedThisTurn) && target.Hp == target.MaxHp,
            "稻草人模式不应部署、攻击或发动伤害锦囊");
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
