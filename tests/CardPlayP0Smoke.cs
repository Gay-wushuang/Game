using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

// 固定交战双方和牌序。实战出牌、指定目标、确认弹窗及回合切换均走训练场的控件事件。
public partial class CardPlayP0Smoke : Node
{
    private TrainingArena _arena = null!;
    private BattleState _battle = null!;
    private UnitSlot _ally = null!, _enemy = null!;
    private AcceptDialog _dialog = null!;
    private ItemList _choices = null!;
    private DeckState Player => _battle.PlayerDeck;
    private DeckState Enemy => _battle.EnemyDeck;
    private bool Resolving => Read<bool>("_resolvingAction");

    public override async void _Ready()
    {
        var speed = Engine.TimeScale;
        var code = 0;
        try
        {
            Engine.TimeScale = 4;
            await Run();
            GD.Print("CARD_PLAY_P0_SMOKE_OK");
        }
        catch (Exception error)
        {
            GD.PushError("CARD_PLAY_P0_SMOKE_FAILED: " + error);
            code = 1;
        }
        finally
        {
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
        AddChild(viewport);
        _arena = GD.Load<PackedScene>("res://scenes/training_arena.tscn").Instantiate<TrainingArena>();
        _arena.GetNode<CheckButton>("%DummyMode").SetPressedNoSignal(true);
        viewport.AddChild(_arena);
        viewport.NotifyMouseEntered();
        await Frame();
        Escape(viewport);
        _battle = Read<BattleState>("_battle");
        _dialog = Read<AcceptDialog>("_cardChoiceDialog");
        _choices = Read<ItemList>("_cardChoiceList");
        _ally = Slots("%AllyRow")[0];
        _enemy = Slots("%EnemyRow")[0];

        await CounterOnPlacement();
        await GambleAtZero();
        await VariableAp();
        await CounterActiveEffects();
        await AttackBuffs();
        await ChargedAttack();
        await HealPreview();
        await DiscardChoice();
        await SearchChoice();
        await SelectBuffs();
        await SelectBooksAndTargets();
        await DynamicCosts();
        await DiscountDrawAndFullHand();
        await InspectRules();
        await FinalDefenseTiming();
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
        var windows = string.Join(", ", _arena.GetChildren().OfType<Window>().Where(w => w.Visible).Select(w => w.Title));
        throw new TimeoutException($"{operation} 超时，结算中={Resolving}，窗口={windows}，提示={_arena.GetNode<Label>("%Status").Text}");
    }

    private Task Settled(string operation) => WaitUntil(() => !Resolving &&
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
    private void CheckCost(CardInstance card, int expected)
    {
        var tile = Tile(card);
        var value = tile.GetChildren().OfType<CardVisual>().Single().GetNode<Label>("APValue").Text;
        Check(value == expected.ToString() && tile.TooltipText.StartsWith($"{expected} AP", StringComparison.Ordinal),
            $"{card.Definition.design_code} 应显示 {expected} AP，实际卡面 {value}，提示 {tile.TooltipText}");
    }

    private CardInstance Card(string code, string owner = "player") =>
        new(_arena.content.cards.Single(d => d.design_code == code), owner);

    private async Task Start(params CardInstance[] hand)
    {
        _arena.ResetTraining();
        Player.Setup([], "player");
        Enemy.Setup([], "ai");
        foreach (var card in hand)
        {
            card.Zone = CardInstance.ZoneKind.Hand;
            card.FaceUp = true;
            Player.Hand.Add(card);
        }
        var priest = _arena.GetNode<Container>("%HeroList").GetChildren().OfType<HeroReserveButton>()
            .Single(button => button.Hero.State.Id == "hero_role_4").Hero;
        _arena.SelectHero(priest);
        Pick(_ally);
        await WaitUntil(() => !Resolving && Read<int>("_activePoses") == 0 && !_arena.RequiresHeroDeployment(), "部署我方英雄");

        // 同职业对阵，排除克制、斥候加费和先锋减伤。
        foreach (var slot in Slots("%EnemyRow").Skip(1)) slot.SetUnit(null);
        var opponent = new HeroCardInstance(priest.Definition, "ai").Deploy();
        _enemy.SetUnit(opponent);
        foreach (var unit in new[] { _ally.Unit!, opponent })
        {
            unit.Hp = unit.MaxHp = 100;
            unit.Attack = 10;
            unit.ShieldPoints = 0;
        }
        _battle.ClearSlotUnits();
        _battle.SynchronizeUnits([_ally.Unit!], [opponent]);
        _battle.SetSlotUnit("player", 0, _ally.Unit);
        _battle.SetSlotUnit("ai", 0, opponent);
        _arena.RefreshAll();
        await Frame();
        CheckAp(5);
    }

    private void CheckAp(int expected)
    {
        var control = _arena.GetNode<TurnControl>("%TurnControl");
        Check(_battle.PlayerActionPoints == expected && Read<int>("_ap") == expected && control.Current == expected,
            $"应有 {expected} AP，实际战斗状态 {_battle.PlayerActionPoints}，面板 {control.Current}");
    }

    private async Task Preview(CardInstance card)
    {
        ClickCard(card);
        await Frame();
        Check(!_dialog.Visible && !Resolving && Read<CardInstance?>("_pendingCard") == card && Player.Hand.Contains(card),
            $"{card.Definition.design_code} 首次点击应仅选牌预览");
    }

    private async Task Play(CardInstance card, bool onAlly = false, Action? checkPreview = null)
    {
        await Preview(card);
        if (onAlly)
        {
            Pick(_ally);
            await Frame();
            Check(Player.Hand.Contains(card) && !Resolving, $"{card.Definition.design_code} 预览阶段提前出牌");
            checkPreview?.Invoke();
            Pick(_ally);
        }
        else ClickCard(card);
        await Settled(card.Definition.design_code);
        Check(!Player.Hand.Contains(card) && Read<CardInstance?>("_pendingCard") == null,
            $"{card.Definition.design_code} 二次确认后未完成结算，{_arena.GetNode<Label>("%Status").Text}");
    }

    private async Task NextTurn()
    {
        var turn = _battle.Turn;
        Press(_arena.GetNode<Button>("%EndTurnButton"));
        await Settled("结束回合");
        Check(_battle.Turn == turn + 1 && !_battle.IsFinished, "训练场没有进入下一回合");
    }

    private void SetEnemyGate(CardInstance card)
    {
        Enemy.Hand.Add(card);
        Check(_battle.TryPlacePassive("ai", _battle.NextPassiveGateIndex("ai"), card) && Enemy.SetPassive(card), "预设敌方伏牌失败");
        _arena.RefreshAll();
    }

    private async Task CounterOnPlacement()
    {
        var shield = Card("TP-002");
        var draw = Card("TP-012");
        await Start(shield, draw, Card("TA-003"));
        var exposeGate = Card("TP-003", "ai");
        var exposeHand = Card("TP-003", "ai");
        exposeHand.Zone = CardInstance.ZoneKind.Hand;
        Enemy.Hand.Add(exposeHand);
        SetEnemyGate(exposeGate);
        var top = new[] { Card("TA-001"), Card("TA-006") };
        Player.DrawPile.AddRange(top);
        await Play(shield);
        Check(_ally.Unit!.ShieldPoints == 0 && Player.DiscardPile.Single() == shield && shield.CooldownRemaining == 1
            && Enemy.DiscardPile.Single() == exposeGate && Enemy.Hand.Single() == exposeHand && _battle.Passives.Count == 0,
            "神器1 应优先被战门的揭穿拦截，不得先获盾或多消耗手牌");
        await Play(draw);
        Check(Player.DrawPile.SequenceEqual(top) && Player.Hand.Count == 1 && Player.DiscardPile.Contains(draw)
            && draw.CooldownRemaining == 2 && Enemy.DiscardPile.Contains(exposeHand) && Enemy.Hand.Count == 0
            && _battle.Passives.Count == 0, "神器3 被手牌揭穿后不应抽牌或残留在战门");
        CheckAp(5);
    }

    private async Task GambleAtZero()
    {
        var gamble = Card("TP-013");
        var second = Card("TP-013");
        var payAll = Card("TA-008");
        var opposing = Card("TP-013", "ai");
        await Start(gamble, payAll, second);
        SetEnemyGate(opposing);
        await Play(gamble);
        Check(_battle.Passives.Count == 2, "正 AP 时不应发动赌");
        _battle.ResetRandom(2); // 第一次判定失败。
        await Play(payAll);
        CheckAp(0);
        Check(Player.DiscardPile.Contains(gamble) && _battle.PlayerNextTurnBonus == -3 &&
            _battle.Passives.Single().Card == opposing && _battle.EnemyNextTurnBonus == 0,
            "己方行动点降为零时应由己方的赌响应，敌方的赌保持盖放");
        await Play(second);
        Check(_battle.Passives.Any(p => p.Card == second) && _battle.PlayerNextTurnBonus == -3,
            "已是零 AP 时设置免费伏牌不应再次触发归零");
    }

    private async Task VariableAp()
    {
        var world = Card("TA-011");
        await Start(world);
        var pile = Enumerable.Range(1, 10).Select(i => Card($"TA-{i:000}")).ToArray();
        Player.DrawPile.AddRange(pile);
        await Play(world);
        CheckAp(8);
        Check(Player.Hand.SequenceEqual(pile.TakeLast(4).Reverse()) && _battle.PlayerNextTurnBonus == -2
            && _arena.GetNode<TurnControl>("%TurnControl").Maximum == 8, "操纵世界在 X=5 时应抽四张，行动点上限升至 8，下回合减 2");
        await NextTurn();
        CheckAp(3);
        Check(_battle.PlayerNextTurnBonus == 0, "操纵世界的下回合扣费未清除");
    }

    private async Task CounterActiveEffects()
    {
        var world = Card("TA-011");
        var curse = Card("TA-025");
        var noDraw = Card("TP-008", "ai");
        var noDamage = Card("TP-001", "ai");
        await Start(world, curse);
        var top = new[] { Card("TA-001"), Card("TA-002"), Card("TA-003"), Card("TA-004") };
        Player.DrawPile.AddRange(top);
        var hero = _ally.Unit!;
        var foe = _enemy.Unit!;
        hero.Star = 1;
        foe.ShieldPoints = 4;
        SetEnemyGate(noDraw);
        SetEnemyGate(noDamage);
        await Play(world);
        CheckAp(8);
        Check(Player.Hand.Single() == curse && Player.DrawPile.SequenceEqual(top) && Player.DiscardPile.Single() == world
            && _battle.PlayerNextTurnBonus == -2 && Enemy.DiscardPile.Single() == noDraw
            && _battle.Passives.Single().Card == noDamage && _battle.CurrentPassiveEvent == null,
            "多就是坏应阻止操纵世界的整批四张抽牌，保留 AP 结算和异议");

        await Play(curse, true);
        CheckAp(6);
        Check(foe.Hp == 100 && foe.ShieldPoints == 4 && hero.Hp == 92 && Player.DiscardPile.Contains(curse)
            && Enemy.DiscardPile.SequenceEqual([noDraw, noDamage]) && _battle.Passives.Count == 0
            && _battle.CurrentPassiveEvent == null,
            "异议只应拦截敌方英雄所受的伤害，不扣盾，反噬之咒仍应对己方造成 8 点伤害");
    }

    private async Task AttackBuffs()
    {
        var fate = Card("TA-009");
        var sword = Card("TA-010");
        var another = Card("TA-010");
        var gamble = Card("TP-013");
        await Start(fate, sword, another, gamble);
        var hero = _ally.Unit!;
        var foe = _enemy.Unit!;
        await Play(gamble);
        await Play(fate, true);
        Check(hero.Attack == 13 && Mathf.IsEqualApprox(hero.DamageTakenMultiplier, 1.2f), "同甘共苦的攻击和易伤未生效");
        var feedback = _arena.GetNode<BattleFeedback>("%Battlefield/BattleFxLayer/BattleFeedback");
        var log = _arena.GetNode<RichTextLabel>("%LogText").Text;
        Check(feedback.ActiveCount >= 2 && log.Contains("攻击 10 → 13") && log.Contains("易伤 +20%"),
            "同甘共苦结算后应同时显示增益与代价并写入日志");
        await WaitUntil(() => feedback.ActiveCount == 0, "结果提示自行收起");
        Check(hero.Attack == 13 && _ally.DisplayText == "", "提示收起不能清除增益或遗留预览");
        await Play(sword, true);
        Check(hero.Attack == 14 && hero.ExtraAttacksRemaining == 1, "村好剑应按当前攻击力计算，并增加一次攻击");
        CheckAp(2);
        for (var hit = 1; hit <= 2; hit++)
        {
            Pick(_ally);
            Pick(_enemy);
            await Frame();
            Check(foe.Hp == 100 - 14 * (hit - 1) && _enemy.DisplayText.Contains((100 - 14 * hit).ToString()),
                "攻击预览数值错误或提前扣血");
            if (hit == 2) _battle.ResetRandom(1); // 第一次判定成功。
            Pick(_enemy);
            await Settled($"第 {hit} 次普攻");
            Check(hero.HasAttackedThisTurn && hero.ExtraAttacksRemaining == 2 - hit && foe.Hp == 100 - 14 * hit
                && hero.Hp == 100 - 6 * hit, "攻击、易伤反击或额外攻击次数未按实际攻击变化");
            CheckAp(hit == 1 ? 1 : 5);
        }
        Check(Player.DiscardPile.Contains(gamble), "末次普攻归零后赌应恢复 AP 并离场");
        Pick(_ally);
        Pick(_enemy);
        Pick(_enemy);
        await Settled("耗尽攻击次数");
        Check(foe.Hp == 72 && hero.Hp == 88, "用完额外攻击后不应再打第三次");
        CheckAp(5);
        await Play(another, true);
        Check(hero.ExtraAttacksRemaining == 1 && hero.Attack == 15, "第二把村好剑没有增加可用攻击");
        await NextTurn();
        Check(hero.Attack == 10 && hero.DamageTakenMultiplier == 1 && !hero.HasAttackedThisTurn &&
            hero.ExtraAttacksRemaining == 0 && !hero.RuntimeInts.ContainsKey("sword_bonus") &&
            !hero.RuntimeInts.ContainsKey("shared_fate_bonus"), "回合结束应清除同甘共苦和村好剑的增益、易伤及未用攻击次数");
    }

    private async Task ChargedAttack()
    {
        var charge = Card("TA-018");
        await Start(charge);
        var hero = _ally.Unit!;
        var foe = _enemy.Unit!;
        hero.Star = 1;
        await Play(charge, true);
        CheckAp(4);
        Check(hero.Attack == 12 && hero.RuntimeInts["charge_stacks"] == 2 && foe.Hp == 100,
            "一星蓄势待发应立即获得两层蓄力和 20% 攻击力");
        // 第二回合用唯一一点 AP 完成正常攻击，确保回合末的自动攻击无需 AP 和剩余攻击次数。
        _battle.PlayerNextTurnActionPointsOverride = 1;
        await NextTurn();
        CheckAp(1);
        Check(hero.Attack == 12 && hero.RuntimeInts["charge_stacks"] == 1 && hero.Hp == 100 && foe.Hp == 100,
            "第一回合末只应减少一层蓄力，敌方回合末不能重复计数");
        var reserve = _arena.GetNode<Container>("%HeroList").GetChildren().OfType<HeroReserveButton>()
            .Single(button => button.Hero.State.Id == "hero_role_1").Hero;
        _arena.SelectHero(reserve);
        Pick(Slots("%AllyRow")[1]);
        await WaitUntil(() => !Resolving && Read<int>("_activePoses") == 0 && !_arena.RequiresHeroDeployment(), "第二回合部署");
        Pick(_ally);
        Pick(_enemy);
        Pick(_enemy);
        await Settled("蓄力期间普通攻击");
        CheckAp(0);
        Check(hero.HasAttackedThisTurn && hero.ExtraAttacksRemaining == 0 && hero.Hp == 95 && foe.Hp == 88,
            "蓄力期间的普攻应造成 12 点伤害并受到 5 点反击");
        await NextTurn();
        CheckAp(5);
        Check(foe.Hp == 78 && hero.Hp == 90 && hero.Attack == 10 && !hero.HasAttackedThisTurn
            && hero.ExtraAttacksRemaining == 0 && !hero.RuntimeInts.ContainsKey("charge_stacks")
            && !hero.RuntimeInts.ContainsKey("charge_bonus"),
            $"第二回合末蓄力归零应自动追加一次普通攻击并清除增益，不留额外攻击次数，实际敌方 HP {foe.Hp}、己方 HP {hero.Hp}");
    }

    private async Task HealPreview()
    {
        var heal = Card("TA-003");
        await Start(heal);
        var hero = _ally.Unit!;
        hero.Hp = 25;
        hero.MaxHp = 150;
        _ally.Refresh();
        await Play(heal, true, () => Check(hero.Hp == 25 && _ally.DisplayText.Contains("25 → 48"),
            $"妙手回春预览应将 22.5 四舍五入为 23，实际显示 {_ally.DisplayText}"));
        Check(hero.Hp == 48 && _ally.DisplayText == "", "妙手回春结算应与预览一致并收起预览");
        CheckAp(4);
    }

    private async Task CheckOptions(string code, params string[] expected)
    {
        await WaitUntil(() => !Resolving && _dialog.Visible && _choices.IsVisibleInTree(), $"{code} 弹出选择窗口");
        var keys = Enumerable.Range(0, _choices.ItemCount).Select(i => _choices.GetItemMetadata(i).AsString()).ToArray();
        Check(keys.Length == expected.Length && keys.ToHashSet().SetEquals(expected)
            && _choices.GetSelectedItems().Length == 0 && _dialog.GetOkButton().Disabled,
            $"{code} 可选项不正确，或空选择仍可确认");
    }

    private void ToggleOption(string key, bool selected = true)
    {
        var index = Enumerable.Range(0, _choices.ItemCount).Single(i => _choices.GetItemMetadata(i).AsString() == key);
        if (selected) _choices.Select(index, false);
        else _choices.Deselect(index);
        _choices.EmitSignal(ItemList.SignalName.MultiSelected, index, selected);
    }

    private void CheckSelectionCleared(string code)
    {
        Check(!_dialog.Visible && Read<CardInstance?>("_pendingCard") == null && Read<CardSelectionTransaction?>("_cardSelection") == null
            && Slots("%AllyRow").Concat(Slots("%EnemyRow")).All(s => s.DisplayText.Length == 0),
            $"{code} 选择结束后残留选牌状态或目标预览");
    }

    private async Task ChooseCards(CardInstance action, CardInstance[] offered, params CardInstance[] selected)
    {
        var code = action.Definition.design_code;
        var hand = Player.Hand.ToArray();
        var deck = Player.DrawPile.ToArray();
        var discard = Player.DiscardPile.ToArray();
        foreach (bool cancel in new[] { true, false })
        {
            await Preview(action);
            ClickCard(action);
            await CheckOptions(code, offered.Select(c => c.InstanceId).ToArray());
            foreach (var card in selected) ToggleOption(card.InstanceId);
            await Frame();
            Check(_choices.GetSelectedItems().Length == selected.Length, $"{code} 未保留多选结果");
            if (cancel) Escape(_dialog);
            else Press(_dialog.GetOkButton());
            await Settled(cancel ? $"{code} 取消" : $"{code} 确认");
            CheckSelectionCleared(code);
            if (!cancel) break;
            Check(hand.SequenceEqual(Player.Hand) && deck.SequenceEqual(Player.DrawPile) && discard.SequenceEqual(Player.DiscardPile)
                && Player.ExilePile.Count == 0, $"{code} 取消不应消耗、移动或重排牌");
            CheckAp(5);
        }
    }

    private async Task DiscardChoice()
    {
        var guide = Card("TA-007");
        var keep = Card("TA-003");
        var drops = new[] { Card("TA-003"), Card("TA-004"), Card("TA-006") };
        var draws = new[] { Card("TA-005"), Card("TA-002") };
        await Start(guide, keep, drops[0], drops[1], drops[2]);
        Player.DrawPile.AddRange(draws);
        _arena.RefreshAll();
        await ChooseCards(guide, [keep, .. drops], drops);
        Check(Player.Hand.Count == 3 && Player.Hand.Contains(keep) && draws.All(Player.Hand.Contains)
            && Player.DrawPile.Count == 0 && Player.DiscardPile.Count == 4 && drops.All(Player.DiscardPile.Contains)
            && Player.DiscardPile.Contains(guide), "迷蒙指引未按实例弃置所选三张并保留同名牌、抽两张");
        CheckAp(7);
    }

    private async Task SearchChoice()
    {
        var search = Card("TA-013");
        var draw = Card("TA-003");
        var discard = Card("TA-006");
        var leftDraw = Card("TA-001");
        var leftDiscard = Card("TA-005");
        await Start(search);
        Player.DrawPile.AddRange([leftDraw, draw]);
        Player.DiscardPlaced(leftDiscard);
        Player.DiscardPlaced(discard);
        _arena.RefreshAll();
        await ChooseCards(search, [leftDraw, draw, leftDiscard, discard], draw, discard);
        Check(Player.Hand.Count == 2 && Player.Hand.Contains(draw) && Player.Hand.Contains(discard)
            && Player.Hand.All(c => c.Zone == CardInstance.ZoneKind.Hand && c.FaceUp)
            && Player.DrawPile.Single() == leftDraw && Player.DiscardPile.SequenceEqual([leftDiscard, search]),
            "侦查应从两堆各取得指定原牌，保留未选牌并结算本牌");
        CheckAp(4);
    }

    private async Task SelectBuffs()
    {
        var graft = Card("TA-019");
        await Start(graft);
        var source = _ally.Unit!;
        source.Star = 4;
        var recipient = new HeroCardInstance(_arena.content.heroes[0]).Deploy();
        recipient.Attack = 21;
        Slots("%AllyRow")[1].SetUnit(recipient);
        var donor = _enemy.Unit!;
        donor.Attack = 22;
        donor.ShieldPoints = 4;
        donor.RuntimeInts["flame_marks"] = 2;
        donor.RuntimeInts["charge_stacks"] = 2;
        donor.RuntimeInts["charge_bonus"] = 2;
        donor.RuntimeFlags.Add("stealth");
        donor.RuntimeInts["stealth_bonus"] = 3;
        donor.RuntimeInts["breaker_rounds"] = 2;
        donor.RuntimeInts["breaker_bonus"] = 7;
        _arena.RefreshAll();
        foreach (bool cancel in new[] { true, false })
        {
            await Preview(graft);
            Pick(_enemy);
            Check(!_dialog.Visible && _enemy.DisplayText.Length == 0, "移花接木须先选己方使用者");
            Pick(_ally);
            Pick(_enemy);
            await Frame();
            Check(!_dialog.Visible && _enemy.DisplayText.Contains("2") && Player.Hand.Contains(graft),
                "选择使用者和敌方目标后应先预览可转移的状态数");
            Pick(_enemy);
            await CheckOptions("TA-019", "charge_stacks", "stealth", "breaker_bonus");
            ToggleOption("stealth");
            ToggleOption("breaker_bonus");
            ToggleOption("charge_stacks");
            Check(_dialog.GetOkButton().Disabled, "四星移花接木不能确认三个状态");
            ToggleOption("charge_stacks", false);
            Check(!_dialog.GetOkButton().Disabled && _choices.GetSelectedItems().Length == 2, "取消超选项后未恢复确认");
            if (!cancel) break;
            Escape(_dialog);
            await Settled("移花接木取消后重选");
            CheckSelectionCleared("TA-019");
            Check(Player.Hand.Single() == graft && donor.Attack == 22 && recipient.Attack == 21
                && donor.RuntimeFlags.Contains("stealth") && donor.RuntimeInts["breaker_rounds"] == 2,
                "取消选择不应移动增益或消耗移花接木");
            CheckAp(5);
        }
        Press(_dialog.GetOkButton());
        await Settled("移花接木确认");
        CheckSelectionCleared("TA-019");
        Check(source.Attack == 10 && recipient.Attack == 31 && recipient.RuntimeFlags.Contains("stealth")
            && recipient.RuntimeInts["stealth_bonus"] == 3 && recipient.RuntimeInts["breaker_bonus"] == 7
            && recipient.RuntimeInts["breaker_rounds"] == 2 && donor.Attack == 12 && donor.ShieldPoints == 4
            && !donor.RuntimeFlags.Contains("stealth") && !donor.RuntimeInts.ContainsKey("breaker_bonus")
            && donor.RuntimeInts["charge_stacks"] == 2 && donor.RuntimeInts["flame_marks"] == 2
            && Player.DiscardPile.Single() == graft, "只应将指定增益及剩余回合转给我方最高攻英雄，不得移动护盾、负面或未选状态");
        CheckAp(3);
    }

    private async Task SelectBooksAndTargets()
    {
        var burn = Card("TA-020");
        var books = new[] { Card("TA-003"), Card("TA-004"), Card("TA-005"), Card("TA-006") };
        await Start(burn);
        _ally.Unit!.Star = 3;
        var first = _enemy.Unit!;
        var other = Slots("%EnemyRow")[1];
        var second = new HeroCardInstance((HeroDefinition)first.Definition, "ai").Deploy();
        second.Hp = second.MaxHp = 100;
        other.SetUnit(second);
        foreach (var book in books) Player.DiscardPlaced(book);
        _arena.RefreshAll();
        foreach (bool cancel in new[] { true, false })
        {
            await Preview(burn);
            Pick(_ally);
            Check(!_dialog.Visible && _ally.DisplayText.Contains("8"), "三星焚书坑儒应预览每张弃牌造成 8 点伤害");
            Pick(_ally);
            await CheckOptions("TA-020", books.Select(c => c.InstanceId).ToArray());
            foreach (var book in books) ToggleOption(book.InstanceId);
            Check(_dialog.GetOkButton().Disabled, "焚书坑儒不能一次放逐四张弃牌");
            ToggleOption(books[1].InstanceId, false);
            Press(_dialog.GetOkButton());
            await Settled("焚书坑儒进入指定目标阶段");
            var selection = Read<CardSelectionTransaction?>("_cardSelection");
            Check(selection is { Phase: "TARGETS", IsComplete: false } && selection.EnemySlots.Count == 0
                && selection.SelectedCardIds.SequenceEqual([books[0].InstanceId, books[2].InstanceId, books[3].InstanceId]),
                "确认弃牌后应逐张选敌人，不能沿用上一次指定的目标");
            Pick(_enemy);
            await Frame();
            Check(selection!.EnemySlots.SequenceEqual([0]) && _enemy.DisplayText.Contains("1/3")
                && Player.Hand.Contains(burn) && Player.DiscardPile.SequenceEqual(books)
                && Player.ExilePile.Count == 0 && first.Hp == 100 && second.Hp == 100, "目标未选完时不得提前放逐或扣血");
            CheckAp(5);
            if (!cancel) break;
            Escape(_arena.GetViewport());
            await Settled("取消部分选定的目标");
            CheckSelectionCleared("TA-020");
            Check(Player.Hand.Single() == burn && Player.DiscardPile.SequenceEqual(books)
                && Player.ExilePile.Count == 0 && first.Hp == 100 && second.Hp == 100, "选目标中途取消应完整保留原牌区和生命");
            CheckAp(5);
        }
        Pick(other);
        Check(other.DisplayText.Contains("2/3") && Player.ExilePile.Count == 0, "第二个目标应只记录选择进度");
        Pick(_enemy);
        await Settled("焚书坑儒指定全部目标");
        CheckSelectionCleared("TA-020");
        Check(first.Hp == 84 && second.Hp == 92 && Player.ExilePile.SequenceEqual([books[0], books[2], books[3]])
            && Player.DiscardPile.SequenceEqual([books[1], burn]), "三张指定弃牌应分别命中第一、第二、第一名敌人");
        CheckAp(4);
    }

    private async Task SaveReadout(string name)
    {
        var folder = OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith("--p0-screens=", StringComparison.Ordinal));
        if (folder == null) return;
        await ToSignal(GetTree().CreateTimer(0.32, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
        await Frame();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = _arena.GetViewport().GetTexture().GetImage();
        Check(image.SavePng(System.IO.Path.Combine(folder["--p0-screens=".Length..], name + ".png")) == Error.Ok, "详情截图失败");
    }

    private async Task InspectRules()
    {
        var rest = Card("TA-027");
        var blocked = Card("TA-029");
        var cooling = Card("TP-012");
        cooling.CooldownRemaining = 2;
        await Start(rest, blocked, cooling);
        var detail = _arena.GetNode<RichTextLabel>("%DetailText");
        var hero = _ally.Unit!;
        hero.Star = 4;
        hero.Hp = 40;
        ClickCard(blocked);
        Check(detail.GetParsedText().Contains("存活英雄") && Read<CardInstance?>("_pendingCard") == null,
            "条件不足时仍应允许阅读，不能进入出牌流程");
        var tile = Tile(cooling);
        using var left = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true };
        tile.EmitSignal(Control.SignalName.GuiInput, left);
        Check(tile.Disabled && detail.GetParsedText().Contains("2 回合") && Read<CardInstance?>("_pendingCard") == null,
            "冷却中应只读且能看到剩余时间");
        await Preview(rest);
        Pick(_ally);
        await Frame();
        string current = detail.GetParsedText();
        Check(current.Contains("本次预计") && current.Contains("15%") && current.Contains("仍可普攻") &&
            !current.Contains("10%") && !current.Contains("不能普攻")
            && hero.Hp == 40, "休养生息的四星预览和基础规则混淆，或者预览改变了生命");
        await SaveReadout("card");
        var toggle = _arena.GetNode<Button>("%CloseDetailButton").GetParent().GetNode<Button>("ToggleCardRules");
        Press(toggle);
        await Frame();
        string full = detail.GetParsedText();
        Check(full.Contains("基础规则") && full.Contains("10%") && full.Contains("15%") && full.Contains("使用者升星"),
            "完整规则应同时保留基础文本和使用者升星说明");
        Press(toggle);
        await Frame();
        Check(!detail.GetParsedText().Contains("10%"), "收起规则后仍残留基础数值");
        Escape(_arena.GetViewport());
        await Frame();
        ClickCard(blocked);
        Check(!detail.GetParsedText().Contains("本次预计"), "切换卡牌后仍显示上一次的目标预测");
        Escape(_arena.GetViewport());
        await Frame();
        Pick(_ally);
        await Frame();
        var priest = (HeroDefinition)hero.Definition;
        var skillDetails = detail.GetParsedText().Split('\n');
        for (int i = 0; i < priest.skill_ids.Length; i++)
        {
            int cooldown = priest.CooldownAt(hero.Star, true, i);
            Check(skillDetails.Any(line => line.Contains(priest.SkillName(i)) && line.Contains($"{priest.SkillCost(i)}费")
                    && line.Contains($"共用冷却 {cooldown} 回合")),
                $"{priest.SkillName(i)}未显示升星与队长减免后的共用冷却 {cooldown} 回合");
        }
        await SaveReadout("hero");
        CheckAp(5);
        Escape(_arena.GetViewport());
        await Frame();
        await Play(rest, true);
        Check(hero.Hp == 55 && !hero.RuntimeFlags.Contains("rest_no_attack"),
            "休养生息的四星预览与实际结算不符");
        CheckAp(4);
    }

    private async Task FinalDefenseTiming()
    {
        var lastStand = Card("TP-028");
        var backlash = Card("TA-025");
        await Start(lastStand, backlash);
        var survivor = _ally.Unit!;
        var fallen = new HeroCardInstance(_arena.content.heroes[1]).Deploy();
        fallen.Hp = 1;
        Slots("%AllyRow")[1].SetUnit(fallen);
        Read<System.Collections.Generic.List<HeroCardInstance>>("_heroBag").Clear();
        _arena.RefreshAll();
        await Play(lastStand);
        await Play(backlash, true);
        Check(!fallen.Alive && survivor.Hp == survivor.MaxHp && survivor.Attack == 15 &&
            Player.ExilePile.Contains(lastStand), "己方反噬造成最后一名友军阵亡时，最终防线应立刻触发并放逐");
        foreach (int turns in new[] { 2, 1 })
        {
            await NextTurn();
            Check(survivor.RuntimeInts["final_defense_turns"] == turns && survivor.RuntimeFlags.Contains("retaliation_immune")
                && survivor.Attack == 15, "触发当回合不应占用最终防线的后续两个自身回合");
        }
        await NextTurn();
        Check(!survivor.RuntimeInts.ContainsKey("final_defense_turns") && !survivor.RuntimeFlags.Contains("retaliation_immune")
            && survivor.Attack == 10, "最终防线到期未撤销攻击加成与免疫");
    }

    private async Task DiscountDrawAndFullHand()
    {
        // 同样实付 0，只有应用连环计前已经免费的锦囊才可补抽。
        var zero = Card("TA-007");
        var first = Card("TA-003");
        var second = Card("TA-006");
        var third = Card("TA-002");
        await Start(zero);
        Player.DrawPile.AddRange([first, second, third]);
        _battle.IncreaseNextActiveCost("player", 1);
        _battle.RuntimeInts["chain:player"] = 1;
        _arena.RefreshAll();
        await Play(zero);
        Check(Player.Hand.Count == 2 && Player.DrawPile.Count == 1 && !_battle.RuntimeInts.ContainsKey("chain:player"),
            "风暴把迷蒙指引加到 1 费，连环计减到 0 费时不能再补抽");

        var heal = Card("TA-003");
        await Start(heal);
        _battle.RuntimeInts["chain:player"] = 1;
        typeof(TrainingArena).GetField("_freeCardId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(_arena, heal.Definition.id.ToString());
        var reward = Card("TA-006");
        Player.DrawPile.Add(reward);
        _arena.RefreshAll();
        await Play(heal, true);
        Check(Player.Hand.SequenceEqual([reward]) && !_battle.RuntimeInts.ContainsKey("chain:player"),
            "已经被免单的牌应在结算后补抽一次");
        CheckAp(5);

        var protect = Card("TP-011");
        var counter = Card("TP-008", "ai");
        await Start(protect);
        await Play(protect);
        for (int i = 0; i < DeckState.HandLimit; i++)
            Player.Hand.Add(new CardInstance(first.Definition) { Zone = CardInstance.ZoneKind.Hand, FaceUp = true });
        SetEnemyGate(counter);
        await NextTurn();
        Check(Player.Hand.Count == DeckState.HandLimit && _battle.Passives.Any(p => p.Card == counter),
            "满手时没有回合抽牌，不应消耗多就是坏");
    }

    private async Task DynamicCosts()
    {
        var curse = Card("TA-025");
        await Start(curse);
        _ally.Unit!.Star = 4;
        CheckCost(curse, 2);
        await Play(curse, true, () => CheckCost(curse, 3));
        CheckAp(2);
        Check(_ally.Unit!.Hp == 100 && _enemy.Unit!.Hp == 85, "四星反噬之咒多付 1 AP 后应免除己方伤害");

        var chain = Card("TA-017");
        var storm = Card("TP-006", "ai");
        var passive = Card("TP-001");
        var heal = Card("TA-003");
        var nextCurse = Card("TA-025");
        await Start(chain);
        _ally.Unit!.Star = 4;
        SetEnemyGate(storm);
        Player.DrawPile.AddRange([Card("TA-006"), heal, passive, nextCurse]);
        await Play(chain, true);
        CheckAp(4);
        Check(_battle.RuntimeInts["chain:player"] == 2 && _battle.NextActiveCostIncrease("player") == 0,
            "四星连环计应减 2，敌方风暴只能在敌方回合结束时触发");
        await NextTurn();
        CheckAp(5);
        Check(Enemy.DiscardPile.Contains(storm) && _battle.NextActiveCostIncrease("player") == 1
            && _battle.RuntimeInts["chain:player"] == 2, "跨回合保留的连环计与风暴加费应同时存在");
        CheckCost(passive, 0);
        await Play(passive);
        CheckAp(5);
        CheckCost(heal, 0);
        CheckCost(nextCurse, 1);
        for (var i = 0; i < 2; ++i)
        {
            await Preview(nextCurse);
            Pick(_ally);
            await Frame();
            CheckCost(nextCurse, 2);
            Escape(_arena.GetViewport());
            await Settled("取消反噬之咒费用预览");
            CheckSelectionCleared("TA-025");
            CheckCost(nextCurse, 1);
            Check(_battle.NextActiveCostIncrease("player") == 1 && _battle.RuntimeInts["chain:player"] == 2
                && Player.Hand.Contains(nextCurse), "盖放或反复取消预览不应消耗加费和减费");
            CheckAp(5);
        }
        await Play(nextCurse, true, () => CheckCost(nextCurse, 2));
        CheckAp(3);
        Check(_battle.NextActiveCostIncrease("player") == 0 && !_battle.RuntimeInts.ContainsKey("chain:player")
            && _ally.Unit!.Hp == 100 && _enemy.Unit!.Hp == 85, "反噬之咒应按基础 2、四星 +1、风暴 +1、连环计 −2 各计一次");
        CheckCost(heal, 1);
        await Play(heal, true);
        CheckAp(2);
    }
}
