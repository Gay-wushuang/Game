using Godot;
using System.Collections.Generic;
using System.Linq;
using static ReliefArt;

/// <summary>同一坐标系对照行动前后。卡面、血线、首攻全部取自所选分支。</summary>
public partial class ReliefReview : Control
{
    internal ReliefArt Art { get; set; } = null!;
    private ReliefMoment? _node, _parent;
    private bool _before;
    private readonly List<(Rect2 Area, string Hint)> _tips = [];
    private static readonly Color Ink = new("101e32");

    public override void _Ready()
    {
        TextureFilter = TextureFilterEnum.Nearest;
        MouseFilter = MouseFilterEnum.Pass;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        Resized += QueueRedraw;
    }

    internal void ShowFrame(ReliefMoment node, ReliefMoment? parent, bool before)
    {
        _node = node;
        _parent = parent;
        _before = before && parent != null;
        var state = _before ? parent! : node;
        var rows = Mathf.CeilToInt(state.Save.PlayerDeck.Hand.Count/5f);
        int gates = state.Save.Passives.Count(p => p.OwnerId == "player");
        CustomMinimumSize = new(0, 414 + ResultHeight(node) + state.Lines.Length*39 + rows*100 + (gates > 0 ? 140 : 0));
        QueueRedraw();
    }

    private static float ResultHeight(ReliefMoment node) =>
        Mathf.Max(node.CardIds.Length switch { 0 => 0, 1 => 142, _ => 104 },node.Changes.Length*30+34);

    public override string _GetTooltip(Vector2 atPosition)
    {
        foreach (var (area, hint) in _tips)
            if (area.HasPoint(atPosition)) return hint;
        return "";
    }

    private void Row(Rect2 r, List<UnitSave?> slots, bool ally)
    {
        var units = slots.OfType<UnitSave>().ToArray();
        if (units.Length == 0) return;
        float width = r.Size.X/units.Length;
        Color color = ally ? Teal : Red;
        Art.Strip(this, r, units.Select(u => u.DefinitionId).ToArray(),_node!.FocusIds);
        for (int i=0; i<units.Length; i++)
        {
            var u = units[i];
            float x = r.Position.X + i*width, y = r.End.Y;
            var panel = new Rect2(x,r.Position.Y,width,r.Size.Y);
            if (u.Hp <= 0) DrawRect(panel,new Color("141b29bf"));
            var hp = $"{Mathf.Max(0,u.Hp)}/{u.MaxHp}";
            string name = u.Name.Replace("封存","");
            _tips.Add((panel,$"{u.Name}　{u.Type}　{u.Star} 星\n生命 {hp}　护盾 {u.ShieldPoints}\n攻击 {u.Attack}　技能冷却 {u.Cooldown}"));
            var bar = new Rect2(x+2,y-29,width-4,29);
            DrawRect(bar,new Color("080e1bf2"));
            var label = u.Hp > 0 ? $"{name}　{hp}" : $"{name}　倒下";
            Text(this,label,bar.Grow(-2),17,u.Hp > 0 ? Cream : Red, HorizontalAlignment.Center);
            DrawRect(new(x+2,y-4,(width-4)*Mathf.Clamp((float)u.Hp/Mathf.Max(u.MaxHp,1),0,1),4),color);
            if (u.ShieldPoints > 0)
                Tag(this,$"盾 {u.ShieldPoints}",new(x+3,y-54,55,24),new Color("94d6ff"));
        }
    }

    private float CardList(IEnumerable<CardSave> cards, float y, string title)
    {
        var list = cards.ToList();
        Text(this,$"{title}　{list.Count}",new(0,y,Size.X,28),19,Soft);
        if (list.Count == 0) return y+32;
        y+=34;
        float width = Mathf.Min(Size.X/5,78);
        for (int i=0; i<list.Count; i++)
        {
            var card = list[i];
            var box = new Rect2(i%5*width,y+i/5*100,width-5,94);
            Art.Cards.Draw(this,card.Id,box,card);
            _tips.Add((box,Art.Cards.Hint(card.Id)));
        }
        return y + 100*Mathf.CeilToInt(list.Count/5f);
    }

    public override void _Draw()
    {
        if (_node == null || Size.X < 80) return;
        _tips.Clear();
        float w=Size.X;
        var m = _node;
        var state = _before ? _parent! : m;
        var save = state.Save;
        var field = new Rect2(0,0,w,244);
        Art.Background(this,field,new Color("a4a4b9"), state.Act);
        Row(new(0,0,w,114),save.EnemySlots,false);
        Row(new(0,120,w,124),save.PlayerSlots,true);
        DrawLine(new(0,119),new(w,114),Cream,4,true);
        var situation = new Rect2(0,244,w,39);
        DrawRect(situation,Ink);
        Text(this,state.Intent,situation.Grow(-5),18,state.Outcome != BattleOutcome.Playing ? Gold : Cream,HorizontalAlignment.Center);
        var defenses = state.Defenses switch { 1=>"荆铁", 2=>"神无月", 3=>"两人", _=>"无" };
        Text(this,$"第 {save.Turn} 轮　 AP {save.ActionPoints}/{save.ActionPointsMaximum}　 已接防　{defenses}",
            new(0,289,w,28),18,Teal);
        DrawLine(new(0,325),new(w,325),new Color("384c63"),2);

        var cards = m.CardIds;
        float x = cards.Length switch { 0 => 0, 1 => 127, _ => Mathf.Min(172, w*.41f) }, y = 344;
        float step = cards.Length > 0 ? (x-12)/cards.Length : 0;
        for (int i=0; i<cards.Length; i++)
        {
            var box = new Rect2(i*step, y,step-4,(step-4)*244/192);
            var id = cards[i];
            var card = _parent?.Save.PlayerDeck.Hand.FirstOrDefault(c => c.Id==id)
                ?? _parent?.Save.Passives.FirstOrDefault(p=> p.Card.Id==id)?.Card;
            Art.Cards.Draw(this,id,box,card);
            _tips.Insert(0,(box,Art.Cards.Hint(id)));
        }
        Text(this,m.Title,new(x,y-4,w-x,32),24,Gold);
        for (int i=0; i<m.Changes.Length; i++)
        {
            var change = m.Changes[i];
            var rect = new Rect2(x,y+34+30*i,w-x,29);
            Text(this,change,rect,18,change.Contains("倒下") ? Red : Cream);
            _tips.Add((rect,change));
        }
        y += ResultHeight(m)+10;
        foreach (var line in state.Lines)
        {
            var quote = new Rect2(0,y,w,32);
            DrawRect(quote,new Color("1a3045"));
            Tag(this,line.Speaker,new(0,y,78,32),new Color("aedbdc"),18);
            Text(this,line.Text,new(86,y,w-92,32),18,Cream);
            _tips.Add((quote,$"{line.Speaker}　{line.Text}"));
            y+=39;
        }
        y+=16;
        DrawLine(new(0,y-10),new(w,y-10),new Color("384c63"),2);
        var deck = save.PlayerDeck;
        Text(this,$"抽牌堆 {deck.Draw.Count}　弃牌堆 {deck.Discard.Count}",new(98,y,w-98,28),17,Soft,HorizontalAlignment.Right);
        y=CardList(deck.Hand,y,"手牌");
        var gates = save.Passives.Where(p=>p.OwnerId == "player").Select(p=>p.Card).ToList();
        if (gates.Count>0) CardList(gates,y+6,"伏牌");
    }
}
