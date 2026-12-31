using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class TrainingArena
{
    private ReliefArrival? _arrival;
    private Tween? _arrivalDeal;
    private readonly Dictionary<Control,bool> _arrivalVisibility = [];
    private readonly Dictionary<Control,float> _arrivalOpacity = [];

    private void PlayReliefArrival(params (string Hero, string Words)[] exchange)
    {
        var lines = new List<ReliefArrival.Line>();
        foreach (var beat in exchange)
        {
            int index = LivingSlot(beat.Hero);
            if (index < 0) continue;
            var speaker = _allies[index];
            _moment.Quote(speaker.Unit!.Name, beat.Words);
            AddLog($"[color=8cebdd]{speaker.Unit.Name}[/color]　{beat.Words}");
            lines.Add(new(speaker, beat.Words));
        }
        _stage.Skip();
        var style = _act == 2 ? BattleCameraDirector.EntranceStyle.Ambush
            : BattleCameraDirector.EntranceStyle.Establishing;
        _arrival!.Play(_reliefArt.Scenery(_act),_reliefArt.EnemyScenery(_act),
            N<Control>("Battlefield"),_allies,_enemies,lines,style,
            _cardNotices.ReducedMotion, SetReliefArrivalVisible);
    }

    private void SetReliefArrivalVisible(bool active)
    {
        _stage.SetArrival(active);
        if (active)
        {
            _arrivalDeal?.Kill();
            RestoreArrivalOpacity();
            _hand.DealProgress = 0;
            foreach (var part in new Control[]
            {
                GetNode<Control>("Margin/Root/TopBar"),
                GetNode<Control>("Margin/Root/MainRow/LeftSidebar"),
                GetNode<Control>("Margin/Root/MainRow/RightSidebar"),
                N<Control>("DetailView"), _hand, GetNode<Control>("ReliefHud"),
                _orderButton, _ledgerTag, _exitTag, _orderResult
            }.Concat(_allies.Concat(_enemies).SelectMany(slot => new[]
            {
                slot.GetNode<Control>("Caption"),
                slot.GetNode<Control>("StatusStrip"),
                slot.GetNode<Control>("%ContextSkillButton")
            })))
            {
                _arrivalVisibility[part] = part.Visible;
                part.Hide();
            }
            return;
        }
        foreach (var (part, visible) in _arrivalVisibility) part.Visible = visible;
        RefreshSelection();
        if (_cardNotices.ReducedMotion) _hand.DealProgress = 1;
        else
        {
            _arrivalDeal = CreateTween().SetParallel().SetTrans(Tween.TransitionType.Sine)
                .SetEase(Tween.EaseType.Out);
            _arrivalDeal.TweenMethod(Callable.From<float>(progress => _hand.DealProgress = progress),0f,1f,.28);
            foreach (var part in _arrivalVisibility.Keys)
            {
                if (!part.Visible || part == _hand) continue;
                _arrivalOpacity[part] = part.Modulate.A;
                part.Modulate = new Color(part.Modulate,0);
                _arrivalDeal.TweenProperty(part,"modulate:a",_arrivalOpacity[part],.21);
            }
            _arrivalDeal.Finished += RestoreArrivalOpacity;
        }
        _arrivalVisibility.Clear();
        if (DisplayServer.GetName() != "headless") AudioManager.Instance?.PlaySfx(GameSfx.Shuffle);
    }

    private void RestoreArrivalOpacity()
    {
        foreach (var (part, opacity) in _arrivalOpacity)
            if (IsInstanceValid(part)) part.Modulate = new Color(part.Modulate,opacity);
        _arrivalOpacity.Clear();
    }
}
