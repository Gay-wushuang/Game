using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class TrainingArena
{
    private ReliefResult _chapterResult = null!;

    private void ShowChapterResult()
    {
        var book = _relief!;
        string summary;
        if (FinalScene)
        {
            var ending = ReliefEnding.Resolve(_battle.Outcome,_act,Present(IronId),Present(PriestId),MessengerAlive,
                _journey.Joined,Present(FanId),_journey.Ledger,_journey.Crossed,_enemies[0].Unit?.Alive!=true,
                _journey.Rescued,_journey.OrderDelivered);
            _route = ending.Title;
            _endingSaved = !_journey.Test && (_restoringPoint ? ReliefProgress.Endings.Contains(_route) : ReliefProgress.Complete(_route));
            summary = _journey.Test || _endingSaved ? ending.Story : "结局暂时无法写入。可点下方按钮重试，或从设置离开。";
        }
        else if (_act==2)
        {
            summary = _journey.Ledger
                ? "名册到手。门卫正沿楼梯追来。下一战，幸存者回复 " + book.RestHp + " 生命。"
                : $"近路开了。书记带走名册，跟上了撤退的队伍。幸存者回复 {book.RestHp+book.ShortcutHp} 生命。";
        }
        else
        {
            summary = _journey.Crossed ? "两声敲盾。趁门卫来不及架盾，三人一起穿过北门。" :
                !MessengerAlive && Present(_journey.OrderHolder) ? $"{FindHero(_journey.OrderHolder)!.display_name}带着传令兵交来的军令穿过北门。" :
                !MessengerAlive ? "军令遗落在北门。门后传来了撕纸声。" :
                !Present(IronId) ? "没有那面盾，书库的门显得格外高。传令兵先跨了进去。" :
                !Present(PriestId) ? "荆铁把月杖绑上盾，示意传令兵照亮书库的门。" : "圣像倒下，书库门开了。有人正在涂去值班簿上的名字。";
            summary += _journey.ScoutBreak ? $"斥候抄近路，书记少 {book.ScoutAdvantage} 血。" : $"幸存者回复 {book.RestHp} 生命。";
        }
        bool story = ReliefSession.Story;
        string action = FinalScene ? _journey.Test ? "返回原战局" : !_endingSaved ? "重试保存" : story ? "返回主菜单" : "返回备战" :
            _act==1 ? "进入书库" : "登上钟楼";
        var cast = new List<string>{IronId,PriestId,ScoutId};
        if (_journey.Joined) cast.Add(FanId);
        _chapterResult.ShowResult(_reliefArt,_act,FinalScene,_battle.Outcome==BattleOutcome.PlayerVictory,ActHeading(_act),_route,summary,
            cast.Select(id=>(FindHero(id)!,Present(id))),action,AdvanceChapter);
        BattleHint = _journey.Test ? "开发测试　·　结局不写入档案" :
            FinalScene ? (_endingSaved ? "第一章已收录　·　所有模式已开放" : "结局未写入") :
            $"换防　·　{_act}/3　存活者保留站位和成长";
        if (!_restoringPoint) AddLog($"[color=ffda95]{_route}[/color]　{summary}");
    }
}
