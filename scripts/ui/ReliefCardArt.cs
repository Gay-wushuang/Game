using Godot;
using System.Collections.Generic;

/// <summary>战局树的卡面图层按牌种共享。每次绘制只从对应的历史记录取费用。</summary>
internal sealed class ReliefCardArt
{
    private const string Templates = "res://assets/art/cards/templates";
    private readonly Dictionary<string, CardInstance> _cards = new();
    private readonly Dictionary<string, Layers> _layers = new();
    private readonly Texture2D _ap = GD.Load<Texture2D>($"{Templates}/ap.png");
    private readonly Texture2D _digits = GD.Load<Texture2D>($"{Templates}/digits.png");
    private readonly Resource _names = GD.Load<Resource>($"{Templates}/title_names.tres");
    private sealed record Layers(Texture2D Art, Texture2D Frame, Texture2D Star, bool Poster, Texture2D? Title);

    internal void Load(IEnumerable<CardDefinition> cards)
    {
        _cards.Clear();
        foreach (var card in cards)
        {
            var id = card.id.ToString();
            // 仅供 CardTile.CostText 读取，不能修改实际牌区中的实例。
            _cards[id] = new CardInstance(card, instanceId: id);
        }
    }

    internal string NameOf(string id) => _cards.TryGetValue(id, out var c) ? c.Definition.display_name : id;

    internal string Hint(string id) => _cards.TryGetValue(id, out var c)
        ? $"{c.Definition.display_name}\n{CardRuleLayout.Summary(c.Definition)}" : id;

    private Layers Resolve(CardInstance card)
    {
        var key = CardVisual.ArtKey(card.Definition);
        if (_layers.TryGetValue(key, out var cached)) return cached;
        // Bind 在场景树外只解析素材，包含旧卡框的回退逻辑。画布无需常驻任何卡牌控件。
        var face = new CardVisual();
        try
        {
            face.Bind(card);
            var path = $"res://assets/art/cards/{key}/title.png";
            var title = face.UsesPosterLayers && _names.GetMeta(key, "").AsString() == card.Definition.display_name
                && ResourceLoader.Exists(path, "Texture2D") ? GD.Load<Texture2D>(path) : null;
            return _layers[key] = new(face.illustration_texture!, face.frame_texture!,
                face.star_texture!, face.UsesPosterLayers, title);
        }
        finally { face.Free(); }
    }

    internal void Draw(Control canvas, string id, Rect2 area, CardSave? state = null)
    {
        if (!_cards.TryGetValue(id, out var card) || !area.HasArea()) return;
        var layers = Resolve(card);
        var size = CardVisual.NativeSize;
        float scale = Mathf.Min(area.Size.X / size.X, area.Size.Y / size.Y);
        var origin = area.GetCenter() - size * (scale * .5f);
        Rect2 At(float x, float y, float w, float h) =>
            new(origin + new Vector2(x, y) * scale, new Vector2(w, h) * scale);
        var rect = new Rect2(origin, size * scale);
        canvas.DrawTextureRect(layers.Art, rect, false);
        canvas.DrawTextureRect(layers.Frame, rect, false);
        if (layers.Title != null) canvas.DrawTextureRect(layers.Title, rect, false);
        else canvas.DrawString(canvas.GetThemeDefaultFont(), origin + Vector2.Down * (222 * scale),
            card.Definition.display_name, HorizontalAlignment.Center, rect.Size.X, Mathf.Max(1, Mathf.RoundToInt(22 * scale)));

        // 沿用 CardVisual 的原稿像素坐标。单个数字绕 (0, 12) 放大至 1.5 倍。
        canvas.DrawTextureRect(_ap, rect, false);
        card.RuntimeCostOverride = state?.CostOverride ?? -1;
        card.RuntimeCostModifier = state?.CostModifier ?? 0;
        var cost = CardTile.CostText(card);
        for (int i = 0; i < cost.Length; i++)
        {
            int digit = "0123456789X".IndexOf(cost[i]);
            if (digit < 0) continue;
            var target = cost.Length == 1 ? At(8, 16, 24, 24) : At(8 + 11 * i, 22, 16, 16);
            canvas.DrawTextureRectRegion(_digits, target, new Rect2(digit * 16, 0, 16, 16));
        }

        int stars = Mathf.Clamp(card.Definition.rarity, 0, 6);
        int side = layers.Poster ? 5 : 8;
        float start = Mathf.Floor((size.X - stars * (side + 2) + 2) / 2);
        var source = layers.Poster ? new Rect2(93, 231, 5, 5) : new Rect2(Vector2.Zero, layers.Star.GetSize());
        for (int i = 0; i < stars; i++)
            canvas.DrawTextureRectRegion(layers.Star, At(start + i * (side + 2), layers.Poster ? 231 : 220, side, side), source);
    }
}
