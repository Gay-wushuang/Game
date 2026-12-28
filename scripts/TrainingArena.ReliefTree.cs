using Godot;
using System.Linq;

public partial class TrainingArena
{
    // 仅记录实际翻开并结算的伏牌。响应时保留改向与伤害信息，之后的抽牌、复活可能覆盖它们。
    private void RecordReliefPassive(CardInstance card, PassiveEventContext? response)
    {
        int slot = response?.RedirectSlot ?? -1;
        if (card.Definition.design_code=="TP-004" && response?.SubjectUnit is {Alive:true} saved)
        {
            _journey = _journey with { Rescued=true };
            Address(saved.Id, saved.Id==_journey.OrderHolder ? "到！我还在，信也在。" : "等等。先别划掉我的名字。",true);
        }
        _moment.Trigger(card, response, slot >= 0 && slot < _allies.Count ? _allies[slot].Unit : null);
    }

    private void SaveReliefPoint(string action, bool arrival=false)
    {
        if (_relief == null) return;
        var parent = _branch < 0 ? null : _points[_branch];
        var hit = Caged ? null : FirstThreat();
        var target = hit?.Victim.Name ?? "";
        var intent = _battle.IsFinished ? $"{(FinalScene ? "结局" : "战果")}　{_route}" : ReliefIntent();
        if (!arrival && parent is { ThreatName.Length: > 0 } && parent.Moment.Save.Turn == _turn &&
            target.Length > 0 && parent.ThreatName != target)
            _moment.Redirect(parent.ThreatName, target);
        var moment = _moment.Finish(_branch, CaptureSave(), parent?.Moment.Save, _deck.Hand,
            hit?.Name, target, intent, _route, _battle.Outcome, _defenses, _act, arrival)
            with { IsTest = _journey.Test };
        string label = $"第 {_turn} 轮　{action}" + (_battle.IsFinished ? $" · {_route}" : "");
        _points.Add(new(moment, label, target, _watchTarget, _lastDefender, _logs.ToArray(), _journey, _dealSeed, _changes));
        _branch = _points.Count - 1;
        _moment = new();
        _reliefAction = null;
    }

    private void ShowReliefTree()
    {
        if (_resolvingAction || _points.Count == 0 || _activePoses > 0) return;
        var recorded = _points.Select(p => p.Moment).ToArray();
        _reliefTree.OpenTree(recorded, _branch, RestoreReliefPoint, () =>
        {
            var tests = ReliefTestPoints(recorded.Length);
            return (recorded.Concat(tests.Select(p => p.Moment)).ToArray(), (int index) =>
            {
                if (index >= recorded.Length)
                {
                    // 正常图只保留实际进入的测试节点。其余示例仍留在开发者总图里。
                    var test = tests[index-recorded.Length];
                    index = _points.Count;
                    _points.Add(test with { Moment = test.Moment with { Parent = 0 } });
                }
                RestoreReliefPoint(index);
            });
        });
    }

    private void RestoreReliefPoint(int index)
    {
        if (_resolvingAction || index < 0 || index >= _points.Count || index == _branch) return;
        var node = _points[index];
        var moment = node.Moment;
        if (node.Story.Test && !_journey.Test) _reliefTestReturn = _branch;
        _moment = new();
        _branch = index;
        _journey = node.Story;
        _dealSeed = node.Seed;
        _changes = node.Changes;
        _scenario = _relief!.Scenario(_act,_journey.Ledger);
        SetReliefBackdrop();
        _rules = _scenario.Rules;
        _chapterResult.Hide();
        ResetReliefCoach();
        _arrival?.Skip();
        _speech.Clear();
        _cardNotices.Clear();
        _effectScope = null;
        _battle.ResetOutcome();
        _battle.ResetRandom(unchecked(_dealSeed + moment.Save.Turn));
        _battle.PendingSummons.Clear();
        _battle.InvalidatedPassives.Clear();
        _battle.CurrentPassiveEvent = null;
        _battle.ClearSlotUnits();
        _roundLimitReached = _forfeited = false;
        _route = moment.Route;
        _defenses = moment.Defenses;
        _watchTarget = node.WatchTarget;
        _lastDefender = node.LastDefender;
        _reliefAction = null;
        _battleStartedAt = Time.GetTicksMsec();
        EnableAllBattleControls();
        RestoreSave(moment.Save);
        if (moment.IsTest && moment.Outcome == BattleOutcome.Playing && moment.Kind == "测试")
            _watchTarget = FirstThreat()?.Target.SlotIndex ?? -1;
        _logs.Clear();
        _logs.AddRange(node.Logs);
        if (moment.Outcome != BattleOutcome.Playing)
        {
            _restoringPoint=true;
            try { _battle.EndBattle(moment.Outcome); }
            finally { _restoringPoint=false; }
        }
        AddLog($"[color=ffda95]回溯[/color] {node.Label}");
        _reliefAction = null;
        BattleHint = (moment.IsTest ? "开发测试　·　" : "回到 ") + node.Label + "　·　原分支已保留";
        RefreshAll();
    }
}
