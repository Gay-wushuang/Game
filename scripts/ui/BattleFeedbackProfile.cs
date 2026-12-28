using Godot;
using System;
using System.Collections.Generic;
using Effect = BattleFeedback.Kind;
using Map = Godot.Collections.Dictionary;

// 键只匹配表现层发布的公开事件，资源不能通过属性名访问单位、伏牌或战斗脚本。
[GlobalClass]
public partial class BattleFeedbackProfile : Resource
{
    public const string DefaultPath = "res://data/battle_feedback.tres";
    public static BattleFeedbackProfile LoadDefault() =>
        GD.Load<BattleFeedbackProfile>(DefaultPath) ?? new BattleFeedbackProfile();

    [ExportGroup("结果与轨迹")]
    [Export(PropertyHint.Range, "0.3,3,0.01")] public float lifetime { get; set; } = 1.04f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float burst_seconds { get; set; } = .48f;
    [Export(PropertyHint.Range, "0.1,1,0.01")] public float strike_seconds { get; set; } = .34f;
    [Export(PropertyHint.Range, "0.05,0.5,0.01")] public float response_flip_seconds { get; set; } = .2f;
    [Export(PropertyHint.Range, "0.25,0.6,0.01")] public float response_scale { get; set; } = .44f;
    [Export(PropertyHint.Range, "1,3,1")] public int max_notices { get; set; } = 3;
    [Export] public Curve? arrival_curve { get; set; }
    [Export] public Curve? spread_curve { get; set; }
    [Export] public Curve? strike_curve { get; set; }

    [ExportGroup("中央翻牌")]
    [Export(PropertyHint.Range, "0,0.45,0.01")] public float play_travel { get; set; } = .21f;
    [Export(PropertyHint.Range, "-0.4,0.4,0.01")] public float play_rotation { get; set; } = .17f;
    [Export] public Tween.TransitionType play_transition { get; set; } = Tween.TransitionType.Quad;
    [Export] public Tween.TransitionType open_transition { get; set; } = Tween.TransitionType.Back;

    [ExportGroup("状态")]
    [Export(PropertyHint.Range, "1,3,1")] public int max_marks { get; set; } = 3;
    [Export(PropertyHint.Range, "14,20,1")] public int mark_font_size { get; set; } = 18;
    [Export] public bool show_marks { get; set; } = true;
    [ExportGroup("样式覆盖")]
    [Export] public Map styles { get; set; } = new();

    public readonly record struct Style(
        Effect Glyph, Effect Burst, Color Accent, float Lifetime, float BurstTime, float FadeStart,
        float Arrival, float Scale, Vector2 Travel, Curve? EnterCurve, Curve? SpreadCurve,
        bool Enabled, int Priority, string Label);

    public static float Sample(Curve? curve, float time, float fallback)
    {
        if (curve == null || curve.PointCount < 2) return fallback;
        var value = curve.Sample(Mathf.Clamp(time, 0, 1));
        return float.IsFinite(value) ? Mathf.Clamp(value, 0, 1) : fallback;
    }

    private readonly Dictionary<(Effect, string, string, string), Style> _cache = [];
    public void RefreshStyles() => _cache.Clear();

    // 一次事件只解析一次。后面的配置只覆盖明确填写的字段。
    public Style Resolve(Effect kind, string key = "", CardDefinition? card = null)
    {
        var rule = card?.handler_key ?? "";
        var code = card?.design_code ?? "";
        var cacheKey = (kind, key, rule, code);
        if (_cache.TryGetValue(cacheKey, out var hit)) return hit;

        var result = new Style(kind, kind, BattleFeedback.Accent(kind),
            Limit(lifetime, .3f, 3, 1.04f), Limit(burst_seconds, 0, 1, .48f), .76f, .11f,
            1, new(-16, 8), arrival_curve, spread_curve, true, 0, "");
        if (key == "card_play") result = result with { Lifetime = .47f, Travel = Vector2.Zero };
        Apply($"kind:{kind}");
        if (key.StartsWith("status:", StringComparison.Ordinal)) Apply(key);
        else if (key.Length > 0) Apply($"event:{key}");
        if (rule.Length > 0) { Apply($"rule:{rule}"); Apply($"rule:{rule}:{kind}"); }
        if (code.Length > 0) { Apply($"card:{code}"); Apply($"card:{code}:{kind}"); }
        return _cache[cacheKey] = result with { BurstTime = Math.Min(result.Lifetime, result.BurstTime) };

        void Apply(string selector)
        {
            if (!styles.TryGetValue(selector, out Variant value) || value.VariantType != Variant.Type.Dictionary) return;
            var fields = value.AsGodotDictionary();
            float Number(string name, float min, float max, float fallback) =>
                fields.TryGetValue(name, out var n) && n.VariantType is Variant.Type.Float or Variant.Type.Int
                    ? Limit(n.AsSingle(), min, max, fallback) : fallback;
            Effect Icon(string name, Effect fallback) =>
                fields.TryGetValue(name, out var icon) && icon.VariantType == Variant.Type.String &&
                Enum.TryParse<Effect>(icon.AsString(), true, out var parsed) && Enum.IsDefined(parsed) ? parsed : fallback;
            Curve? Shape(string name, Curve? fallback) =>
                fields.TryGetValue(name, out var c) && c.VariantType == Variant.Type.Object &&
                c.AsGodotObject() is Curve curve ? curve : fallback;

            result = result with
            {
                Lifetime = Number("duration", .3f, 3, result.Lifetime),
                BurstTime = Number("burst_seconds", 0, 1, result.BurstTime),
                FadeStart = Number("fade_start", .45f, .95f, result.FadeStart),
                Arrival = Number("arrival", .03f, .4f, result.Arrival),
                Scale = Number("scale", .65f, 1.2f, result.Scale),
                Priority = (int)Number("priority", -100, 100, result.Priority),
                Glyph = Icon("glyph", result.Glyph),
                Burst = Icon("burst", result.Burst),
                EnterCurve = Shape("arrival_curve", result.EnterCurve),
                SpreadCurve = Shape("spread_curve", result.SpreadCurve)
            };
            if (fields.TryGetValue("accent", out var ac) && ac.VariantType == Variant.Type.Color)
                result = result with { Accent = ac.AsColor() };
            if (fields.TryGetValue("travel", out var xy) && xy.VariantType == Variant.Type.Vector2 && xy.AsVector2().IsFinite())
                result = result with { Travel = xy.AsVector2().LimitLength(120) };
            if (fields.TryGetValue("enabled", out var enabled) && enabled.VariantType == Variant.Type.Bool)
                result = result with { Enabled = enabled.AsBool() };
            if (fields.TryGetValue("label", out var label) && label.VariantType == Variant.Type.String)
                result = result with { Label = label.AsString().Trim() };
        }
    }

    internal static float Limit(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Mathf.Clamp(value, min, max) : fallback;
}
