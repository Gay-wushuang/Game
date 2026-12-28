using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class TrainingArena
{
    private ReliefArrival? _arrival;
    private Tween? _arrivalDeal;
    private readonly Dictionary<Control,bool> _arrivalVisibility = [];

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
        _arrival!.Play(_reliefArt.Scenery(_act),_reliefArt.EnemyScenery(_act),
            N<Control>("Battlefield"),_allies,_enemies,lines,
            _cardNotices.ReducedMotion, SetReliefArrivalVisible);
    }

    private void SetReliefArrivalVisible(bool active)
    {
        _stage.SetArrival(active);
        if (active)
        {
            _arrivalDeal?.Kill();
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
        _arrivalVisibility.Clear();
        if (_cardNotices.ReducedMotion) _hand.DealProgress = 1;
        else
        {
            _arrivalDeal = CreateTween();
            _arrivalDeal.TweenMethod(Callable.From<float>(progress => _hand.DealProgress = progress),0f,1f,.28);
        }
        if (DisplayServer.GetName() != "headless") AudioManager.Instance?.PlaySfx(GameSfx.Shuffle);
        RefreshSelection();
    }
}
