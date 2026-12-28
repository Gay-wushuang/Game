using Godot;

// 战斗快捷键专用。按最终尺寸生成单色图标，交给原生 Button 排版、着色与处理焦点。
internal static class BattleGlyph
{
    internal static Texture2D? Create(string key, int size)
    {
        // 在 24 单位的画布里保留约 2 单位外沿和足够宽的镂空，小图标不依赖纹理细节。
        string? path = key switch
        {
            "battle_info" => "M1 12 Q12 -4 23 12 Q12 28 1 12Z " +
                "M5 12 Q12 2 19 12 Q12 22 5 12Z M12 8.5 L15.5 12 12 15.5 8.5 12Z",
            "settings" => "M10 1 H14 L15 4 16 4.5 19 3 21 5 19.5 8 20 9 23 10 V14 " +
                "L20 15 19.5 16 21 19 19 21 16 19.5 15 20 14 23 H10 L9 20 8 19.5 5 21 3 19 " +
                "4.5 16 4 15 1 14 V10 L4 9 4.5 8 3 5 5 3 8 4.5 9 4Z " +
                "M12 7 A5 5 0 1 0 12 17 A5 5 0 1 0 12 7Z",
            "log" => "M5 2 H20 Q23 2 23 6 V9 H19 V18 Q19 22 15 22 H5 Q1 22 1 18 V15 H4 V5 Q4 3 5 2Z " +
                "M7 5 H16 V17 H7Z M8 7 H15 V9 H8Z M8 11 H13 V13 H8Z",
            "draw" => "M3 2 H16 V10 H13 V5 H6 V19 H13 V22 H3Z " +
                "M16 11 H19 V16 H23 L17.5 22 12 16 H16Z M10 6 L13 10 10 14 7 10Z",
            "discard" => "M4 2 H20 V22 H4Z M7 5 H17 V19 H7Z " +
                "M8 9 L9.5 7.5 12 10 14.5 7.5 16 9 13.5 12 16 15 14.5 16.5 12 14 9.5 16.5 8 15 10.5 12Z",
            "deck" => "M2 6 H5 V20 H2Z M7 4 H10 V21 H7Z M12 2 H23 V22 H12Z M17.5 7 L21 12 17.5 17 14 12Z",
            "attack" => "M22 2 L20 9 11 17 8 14 16 5Z M4 12 L6 10 14 18 12 20 9 17 5 22 2 19 7 15Z",
            "close" => "M4 6 L6 4 12 10 18 4 20 6 14 12 20 18 18 20 12 14 6 20 4 18 10 12Z",
            _ => null
        };
        if (path == null) return null;
        using var image = new Image();
        var svg = $"<svg xmlns='http://www.w3.org/2000/svg' width='{size}' height='{size}' viewBox='0 0 24 24'>" +
            $"<path fill='white' fill-rule='evenodd' d='{path}'/></svg>";
        return image.LoadSvgFromString(svg) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
    }
}
