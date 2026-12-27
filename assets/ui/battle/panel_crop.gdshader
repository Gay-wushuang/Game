shader_type canvas_item;

// Logical coordinates match the slanted hit area, even as the panel width changes.
uniform vec2 panel_origin;
uniform vec2 panel_size;
uniform vec2 edge_slant;
uniform vec2 center_line; // local intercept and slope
uniform bool enemy;
uniform bool placing;
uniform bool closeup;
uniform bool tethered;
varying vec2 panel_pos;

void vertex() {
    panel_pos = (MODEL_MATRIX * vec4(VERTEX, 0.0, 1.0)).xy - panel_origin;
}

void fragment() {
    float h = max(panel_size.y, 1.0);
    float t = 1.0 - 2.0 * panel_pos.y / h;
    float across = panel_pos.y - (center_line.x + panel_pos.x * center_line.y);
    // The outside portraits can extend under the floating controls. Keep all interior gutters.
    bool extend = closeup;
    bool clip_left = !extend || edge_slant.x != 0.0;
    bool clip_right = !extend || edge_slant.y != 0.0;
    // On a wide panel, tilt any exposed canvas edges below the face without touching the hair.
    float trim = (UV.y - 0.31) * 0.115;
    if ((closeup && min(UV.x, 1.0 - UV.x) < trim) ||
        (clip_left && panel_pos.x < 7.0 + t * edge_slant.x) ||
        (clip_right && panel_pos.x > panel_size.x - 7.0 + t * edge_slant.y) ||
        (enemy && (across > -10.0 || panel_pos.y < 0.0)) ||
        (!enemy && across < ((placing || tethered) ? 10.0 : -0.17 * h))) {
        discard;
    }
    if (!enemy) {
        // The painted bust has a hard lower edge. Feather it in texture space even during a lunge.
        COLOR.a *= closeup ? 1.0 - smoothstep(0.77, 1.0, UV.y)
                           : 1.0 - smoothstep(0.82 * h, 1.48 * h, panel_pos.y);
    }
}
