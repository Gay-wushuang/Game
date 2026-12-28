using Godot;

[Tool]
public partial class CardVisual : Control
{
    public static readonly Vector2 NativeSize = new(192, 244);
    // 原稿的星标在整张透明画布上，位置与专属卡框一一对应。
    internal bool UsesPosterLayers => _starTexture?.GetSize() == NativeSize;

    internal static string ArtKey(CardDefinition definition)
    {
        var id = definition.id.ToString();
        return id.StartsWith("card_", System.StringComparison.Ordinal) ? id[5..] : id;
    }

    // 同一帧常会销毁旧手牌再重建下一手，保留纹理的托管引用，避免和 Godot 的释放回调交错。
    // 编辑器预览始终使用实时资源，运行时只保留已展示过的卡面。
    private static readonly System.Collections.Generic.Dictionary<string, Texture2D> RuntimeArt = new();
    private static Resource? _runtimeTitles;
    internal static Texture2D LoadArt(string path)
    {
        if (Engine.IsEditorHint()) return GD.Load<Texture2D>(path);
        if (!RuntimeArt.TryGetValue(path, out var texture)) RuntimeArt[path] = texture = GD.Load<Texture2D>(path);
        return texture;
    }
    private static Resource LoadTitles(string path) => Engine.IsEditorHint() ? GD.Load<Resource>(path)
        : _runtimeTitles ??= GD.Load<Resource>(path);

    private Texture2D? _illustrationTexture;
    private Texture2D? _frameTexture;
    private Texture2D? _starTexture;
    private string _previewCardName = "卡牌名称";
    private int _previewActionPointCost = 2;
    private string? _boundCostText;
    private bool _isPassive;
    private int _cooldown;
    private int _previewStars;
    private CardStateOverlay? _stateOverlay;
    private bool _stateHovered, _stateSelected, _stateDisabled;

    [ExportCategory("视觉资源")]
    [Export]
    public Texture2D? illustration_texture
    {
        get => _illustrationTexture;
        set { _illustrationTexture = value; Refresh(); }
    }

    [Export]
    public Texture2D? frame_texture
    {
        get => _frameTexture;
        set { _frameTexture = value; Refresh(); }
    }

    [Export]
    public Texture2D? star_texture
    {
        get => _starTexture;
        set { _starTexture = value; Refresh(); }
    }

    [ExportCategory("编辑器预览")]
    [Export]
    public string preview_card_name
    {
        get => _previewCardName;
        set { _previewCardName = value; Refresh(); }
    }

    [Export(PropertyHint.Range, "0,20,1")]
    public int preview_action_point_cost
    {
        get => _previewActionPointCost;
        set => SetActionPointCost(value);
    }

    [Export(PropertyHint.Range, "0,6,1")]
    public int preview_stars
    {
        get => _previewStars;
        set { _previewStars = value; Refresh(); }
    }

    public override void _Ready()
    {
        CustomMinimumSize = NativeSize;
        TextureFilter = TextureFilterEnum.Nearest;
        MouseFilter = MouseFilterEnum.Ignore;
        EnsureStateOverlay();
        Refresh();
    }

    public void Bind(CardInstance card)
    {
        var definition = card.Definition;
        _isPassive = definition.card_kind == CardDefinition.CardKind.Passive;
        const string root = "res://assets/art/cards";
        var poster = $"{root}/{ArtKey(definition)}";
        if (ResourceLoader.Exists($"{poster}/illustration.png", "Texture2D") &&
            ResourceLoader.Exists($"{poster}/frame.png", "Texture2D") &&
            ResourceLoader.Exists($"{poster}/star_unit.png", "Texture2D"))
        {
            _illustrationTexture = LoadArt($"{poster}/illustration.png");
            _frameTexture = LoadArt($"{poster}/frame.png");
            _starTexture = LoadArt($"{poster}/star_unit.png");
        }
        else
        {
            var illustrationPath = $"{root}/illustrations/{definition.id}.png";
            _illustrationTexture = ResourceLoader.Exists(illustrationPath, "Texture2D")
                ? LoadArt(illustrationPath)
                : definition.artwork ?? LoadArt("res://assets/art/ui/academy/crest.png");
            _frameTexture = LoadArt(_isPassive
                ? $"{root}/templates/frame_passive.png"
                : $"{root}/templates/frame_active.png");
            _starTexture = LoadArt($"{root}/templates/star.png");
        }
        _previewCardName = definition.display_name;
        _boundCostText = CardTile.CostText(card);
        _previewStars = Mathf.Clamp(definition.rarity, 0, 6);
        _cooldown = card.CooldownRemaining;
        Refresh();
    }

    public void SetIllustration(Texture2D? texture) { _illustrationTexture = texture; Refresh(); }
    public void SetFrame(Texture2D? texture) { _frameTexture = texture; Refresh(); }
    public void SetCardName(string name) { _previewCardName = name; Refresh(); }
    public void SetActionPointCost(int value) { _previewActionPointCost = value; _boundCostText = null; Refresh(); }
    public void SetStars(int stars) { _previewStars = Mathf.Clamp(stars, 0, 6); Refresh(); }

    // 战场费用可随目标和折扣改变。只刷新费用文字与字图，保留插画、选中态和星标。
    internal void SetBoundCost(string text)
    {
        if (_boundCostText == text) return;
        _boundCostText = text;
        if (!IsInsideTree()) return;
        var value = GetNode<Label>("APValue");
        value.Text = text;
        RefreshCostDigits(UsesPosterLayers, value);
    }

    // 未招募或暂不可出时只压暗画稿，费用保持原来的白色。
    internal void SetArtworkTint(Color color)
    {
        GetNode<TextureRect>("Illustration").SelfModulate = color;
        GetNode<TextureRect>("Frame").SelfModulate = color;
    }

    public void SetVisualState(bool hovered, bool selected, bool disabled)
    {
        _stateHovered = hovered; _stateSelected = selected; _stateDisabled = disabled;
        EnsureStateOverlay();
        _stateOverlay?.SetState(hovered, selected, disabled);
    }

    internal void SetKeyboardFocus(bool focused) => _stateOverlay?.SetKeyboardFocus(focused);

    private void EnsureStateOverlay()
    {
        if (_stateOverlay != null || !IsInsideTree()) return;
        _stateOverlay = new CardStateOverlay { Name = "StateOverlay", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_stateOverlay);
        _stateOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _stateOverlay.SetState(_stateHovered, _stateSelected, _stateDisabled);
    }
    // Only the old generic frame needs a separate battle cost badge.
    private static void FrameHandCost(Label caption, Label value, Label kind)
    {
        caption.Hide();
        value.Position = new Vector2(4, 3);
        value.Size = new Vector2(39, 39);
        value.HorizontalAlignment = HorizontalAlignment.Center;
        value.VerticalAlignment = VerticalAlignment.Center;
        value.AddThemeFontSizeOverride("font_size", 25);
        value.AddThemeColorOverride("font_color", BattleDecoration.Ink);
        value.AddThemeConstantOverride("outline_size", 0);
        var badge = BattleDecoration.Panel(BattleDecoration.Paper,0);
        badge.CornerRadiusTopLeft = 6;
        badge.CornerRadiusBottomRight = 13;
        badge.BorderColor = BattleDecoration.Ink;
        badge.SetBorderWidthAll(2);
        value.AddThemeStyleboxOverride("normal",badge);
        kind.OffsetLeft = 115;
        kind.OffsetRight = 168;
        kind.VerticalAlignment = VerticalAlignment.Center;
        kind.AddThemeConstantOverride("outline_size",0);
        kind.AddThemeColorOverride("font_color",BattleDecoration.Paper);
        kind.AddThemeStyleboxOverride("normal",BattleDecoration.Panel(new Color(BattleDecoration.Ink,.92f),0));
    }

    private const string Templates = "res://assets/art/cards/templates";
    private Resource? _titleNames;

    // The two editor prefabs and runtime cards both identify the title by their
    // frame directory. Renamed and translated cards use the live Label instead.
    private Texture2D? TitleLettering()
    {
        if (string.IsNullOrEmpty(_frameTexture?.ResourcePath)) return null;
        var directory = _frameTexture.ResourcePath.GetBaseDir();
        _titleNames ??= LoadTitles($"{Templates}/title_names.tres");
        if (_titleNames.GetMeta(directory.GetFile(), "").AsString() != _previewCardName) return null;
        var path = $"{directory}/title.png";
        return ResourceLoader.Exists(path, "Texture2D") ? LoadArt(path) : null;
    }

    private TextureRect? PlaceLettering(string nodeName, Texture2D? texture, Vector2 position = default, bool aboveState = false)
    {
        var layer = GetNodeOrNull<TextureRect>(nodeName);
        if (layer == null)
        {
            if (texture == null) return null;
            layer = new TextureRect
            {
                Name = nodeName,
                MouseFilter = MouseFilterEnum.Ignore,
                TextureFilter = TextureFilterEnum.Nearest,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize
            };
            AddChild(layer);
            if (!aboveState && _stateOverlay != null) MoveChild(layer, _stateOverlay.GetIndex());
        }
        layer.Texture = texture;
        layer.Visible = texture != null;
        layer.Position = position;
        layer.Size = texture?.GetSize() ?? Vector2.Zero;
        return layer;
    }

    private void RefreshLettering(bool poster, Label caption, Label value, Label title)
    {
        var lettering = poster ? TitleLettering() : null;
        PlaceLettering("TitleGlyphs", lettering);
        title.Visible = lettering == null;
        PlaceLettering("APGlyphs", poster ? LoadArt($"{Templates}/ap.png") : null, aboveState: true);
        caption.Visible = !poster;
        RefreshCostDigits(poster, value);
    }

    private void RefreshCostDigits(bool poster, Label value)
    {
        // Each atlas cell is 16 pixels wide, with 8–9 pixels of actual ink.
        // Keep the first digit at the source origin even for a two-digit cost.
        const string glyphs = "0123456789X";
        var text = value.Text;
        var useAtlas = poster && text.Length is 1 or 2 && glyphs.Contains(text[0]) &&
            (text.Length == 1 || glyphs.Contains(text[1]));
        value.Visible = !useAtlas;
        var digits = useAtlas ? LoadArt($"{Templates}/digits.png") : null;
        for (int i = 0; i < 2; i++)
        {
            var glyph = digits != null && i < text.Length ? new AtlasTexture
            {
                Atlas = digits,
                Region = new Rect2(glyphs.IndexOf(text[i]) * 16, 0, 16, 16)
            } : null;
            var digit = PlaceLettering($"CostDigit{i}", glyph, new Vector2(8 + 11 * i, 22), aboveState: true);
            if (digit == null) continue;
            // 单字向右上放大，墨迹落在 AP 下方的 y=19…37，
            // 避开「暴力手段」左上角的白色斜线。双字沿用原稿字距。
            digit.PivotOffset = new Vector2(0, 12);
            digit.Scale = text.Length == 1 ? Vector2.One * 1.5f : Vector2.One;
        }
    }

    private void Refresh()
    {
        if (!IsInsideTree()) return;

        GetNode<TextureRect>("Illustration").Texture = _illustrationTexture;
        GetNode<TextureRect>("Frame").Texture = _frameTexture;
        var poster = UsesPosterLayers;
        var ap = GetNode<Label>("APValue");
        ap.Text = _boundCostText ?? _previewActionPointCost.ToString();
        ap.RemoveThemeStyleboxOverride("normal");
        ap.RemoveThemeColorOverride("font_color");
        ap.RemoveThemeFontSizeOverride("font_size");
        ap.OffsetTop = 18;
        ap.OffsetBottom = 38;
        ap.OffsetLeft = poster ? 10 : 8;
        ap.OffsetRight = poster ? 32 : 34;
        var apLabel = GetNode<Label>("APLabel");
        apLabel.HorizontalAlignment = ap.HorizontalAlignment = poster ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        apLabel.AddThemeConstantOverride("outline_size", poster ? 0 : 3);
        ap.AddThemeConstantOverride("outline_size", poster ? 0 : 3);
        var kind = GetNode<Label>("CardKind");
        kind.Text = _isPassive ? "被动" : "主动";
        kind.Visible = !poster;
        var cooldown = GetNode<Label>("Cooldown");
        cooldown.Visible = _cooldown > 0;
        cooldown.Text = _cooldown > 0 ? $"冷却 {_cooldown} 回合" : "";
        if (cooldown.Visible)
        {
            var strip = BattleDecoration.Panel(AcademyStyle.Ink, 0);
            strip.BorderWidthLeft = 3;
            strip.BorderColor = AcademyStyle.Gold;
            cooldown.AddThemeStyleboxOverride("normal", strip);
            cooldown.AddThemeConstantOverride("outline_size", 0);
            cooldown.AddThemeColorOverride("font_color", AcademyStyle.Gold);
        }
        var title = GetNode<Label>("CardName");
        var font = title.GetThemeFont("font");
        title.OffsetTop = poster ? 202 : 194;
        title.OffsetBottom = poster ? 230 : 220;
        title.AddThemeConstantOverride("outline_size", poster ? 0 : 3);
        var fontSize = poster ? 24 : 22;
        while (fontSize > 14 && font.GetStringSize(_previewCardName, fontSize: fontSize).X > title.Size.X)
            fontSize--;
        title.AddThemeFontSizeOverride("font_size", fontSize);
        title.Text = _previewCardName;
        RefreshLettering(poster, apLabel, ap, title);
        if (!poster && GetParent() is CardTile tile && tile.GetParent() is HandFan { BattleHand: true })
            FrameHandCost(apLabel, ap, kind);

        var stars = GetNode<Control>("Stars");
        foreach (var child in stars.GetChildren()) child.Free();
        if (_starTexture == null || _previewStars <= 0) return;

        Texture2D displayStar = _starTexture;
        if (poster)
        {
            displayStar = new AtlasTexture
            {
                Atlas = _starTexture,
                Region = new Rect2(93, 231, 5, 5)
            };
        }

        var starSize = poster ? 5f : 8f;
        const float gap = 2f;
        var totalWidth = _previewStars * starSize + (_previewStars - 1) * gap;
        var firstStarX = Mathf.Floor((NativeSize.X - totalWidth) / 2f);
        for (var index = 0; index < _previewStars; index++)
        {
            var star = new TextureRect
            {
                Texture = displayStar,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = TextureFilterEnum.Nearest,
                MouseFilter = MouseFilterEnum.Ignore,
                Position = new Vector2(firstStarX + index * (starSize + gap), poster ? 231 : 220),
                Size = new Vector2(starSize, starSize)
            };
            stars.AddChild(star);
        }
    }
}
