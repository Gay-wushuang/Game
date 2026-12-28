using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Effect = BattleFeedback.Kind;

public partial class FeedbackProfileSmoke : Node
{
    public override async void _Ready()
    {
        var code = 0;
        var layer = new Control { Size = new(1920, 875) };
        AddChild(layer);
        var fx = BattleFeedback.Attach(layer);
        try
        {
            var cards = CardCatalog.Load().ToDictionary(card => card.design_code);
            var profile = fx.Profile;
            var sample = profile.Resolve(Effect.Damage, "hp", cards["TA-015"]);
            Check(profile.arrival_curve?.PointCount == 2 && profile.spread_curve?.PointCount == 2 &&
                BattleFeedbackProfile.Sample(profile.spread_curve, .5f, 0) > .7f, "未读取资源中的动画曲线");
            Check(sample.Burst == Effect.Cancel && sample.Priority == 30 && Mathf.IsEqualApprox(sample.Lifetime, 1.12f),
                "分类、规则与单牌的覆盖没有逐项合并");
            Check(profile.Resolve(Effect.Damage, "hp", cards["TA-005"]).Burst == Effect.Damage &&
                Mathf.IsEqualApprox(profile.Resolve(Effect.Trigger, "card_play", cards["TA-015"]).Lifetime, .47f),
                "一张牌的伤害样式污染了其他规则或中央翻牌");
            Check(profile.Resolve(Effect.Control, "status:silence").Priority >
                profile.Resolve(Effect.Shield, "status:shield").Priority, "状态标识没有读取优先级");

            var seen = new List<BattleFeedback.Cue>();
            fx.Published += seen.Add;
            var hidden = new CardInstance(cards["TP-001"], "ai") { FaceUp = false };
            fx.Publish(new(null, Effect.Trigger, "尚未公开"), hidden);
            fx.RevealResponse(hidden);
            Check(seen.Count == 0 && fx.ActiveCount == 0 && fx.GetChildCount() == 0, "未翻开前发布了伏牌信息");

            var source = new CardInstance(cards["TA-015"]) { FaceUp = true };
            fx.Publish(new(null, Effect.Damage, "-40", "hp"), source);
            fx._Process(1.06);
            Check(fx.ActiveCount == 1, "单牌持续时间被默认时长覆盖");
            fx._Process(.07);
            Check(fx.ActiveCount == 0 && !fx.IsProcessing(), "反馈结束后仍在处理");
            fx.ReducedMotion = true;
            hidden.FaceUp = true;
            fx.RevealResponse(hidden);
            fx.RevealResponse(hidden);
            Check(fx.ActiveCount == 1 && !fx.GetChild<CardTile>(0).FaceDown && seen.Count == 2,
                "简化模式未直接亮牌，或同一即时响应重复翻开");
            fx.Clear();

            var slot = GD.Load<PackedScene>("res://scenes/components/unit_slot.tscn").Instantiate<UnitSlot>();
            slot.Side = "enemy";
            slot.Size = new(540, 420);
            layer.AddChild(slot);
            var unit = new UnitState
            {
                Definition = new HeroDefinition { id = "profile_test" }, Name = "演练", Hp = 100, MaxHp = 100,
                CeasefireTurns = 2, ShieldPoints = 10, SkillTurns = 2, Cooldown = 4
            };
            unit.RuntimeInts["unknown_private_flag"] = 42;
            slot.SetUnit(unit);
            var tip = slot.GetNode<Button>("%InteractionArea").TooltipText;
            Check(tip.Contains("沉默") && tip.Contains("护盾") && !tip.Contains("技能") && !tip.Contains("42") && !tip.Contains("EXP"),
                "常驻标识缺失或暴露敌方私有信息");
            var blade = GD.Load<HeroDefinition>("res://data/heroes/night_blade.tres");
            var opponent = new HeroCardInstance(blade, "ai").Deploy();
            opponent.SkillTurns = 2;
            opponent.Cooldown = 4;
            slot.SetUnit(opponent);
            var publicTip = slot.GetNode<Button>("%InteractionArea").TooltipText;
            var publicDetails = BattleReadout.Unit(opponent, true);
            Check(publicTip.Contains("血价") && publicDetails.Contains("血价") &&
                !publicTip.Contains("冷却") && !publicDetails.Contains(blade.skill_1_text) && !publicDetails.Contains("冷却"),
                "公开持续效果应显示名称和剩余时间，同时隐藏完整技能和冷却");
            slot.SetUnit(unit);
            seen.Clear();
            NestedResult(fx, slot, seen);
            Check(unit.Hp == 70 && unit.ShieldPoints == 10 && unit.CeasefireTurns == 2, "演出层修改了真实状态");
            Check(!slot.GetNode<Control>("StatusStrip").Visible, "状态标识与短时反馈重叠");
            fx.Clear();
            Check(slot.GetNode<Control>("StatusStrip").Visible, "清理反馈后未恢复公开状态");
            fx.Published -= seen.Add;
        }
        catch (Exception e)
        {
            GD.PushError("FEEDBACK_PROFILE_SMOKE_FAILED " + e);
            code = 1;
        }
        layer.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (code == 0) GD.Print("FEEDBACK_PROFILE_SMOKE_OK");
        GetTree().Quit(code);
    }

    private static void NestedResult(BattleFeedback fx, UnitSlot slot, List<BattleFeedback.Cue> seen)
    {
        var arena = new TrainingArena();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        FieldInfo Field(string name) => typeof(TrainingArena).GetField(name, flags)!;
        object Capture() => typeof(TrainingArena).GetMethod("CaptureEffects", flags)!.Invoke(arena, null)!;
        void Report(object frame) => typeof(TrainingArena).GetMethod("DisplayEffectChanges", flags)!.Invoke(arena, [frame, "", null]);
        try
        {
            var battle = new BattleState((DeckState)Field("_deck").GetValue(arena)!, (DeckState)Field("_aiDeck").GetValue(arena)!);
            Field("_battle").SetValue(arena, battle);
            Field("_cardNotices").SetValue(arena, fx);
            ((List<UnitSlot>)Field("_enemies").GetValue(arena)!).Add(slot);
            var outer = Capture();
            slot.Unit!.Hp -= 20;
            var response = Capture();
            slot.Unit.Hp -= 10;
            battle.EnemyActionPoints--;
            Report(response);
            Report(outer);
            Check(seen.Where(c => c.Key == "hp").Select(c => c.Text).SequenceEqual(["-10", "-20"]) &&
                seen.Count(c => c.Key == "ap") == 1, "嵌套响应的伤害或 AP 被外层重复记录");
        }
        finally { arena.Free(); }
    }

    private static void Check(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
    }
}
