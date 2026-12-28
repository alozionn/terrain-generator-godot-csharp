// What shines by itself in a painted model (materials named Glow_*): lamp caps, windows, flames, fireflies. The colour is
// the vertices'; UV = (a phase of its own per piece, how strongly it shines), as tools/blender/game_level.py writes them.
shader_type spatial;
render_mode unshaded, cull_disabled, shadows_disabled;

uniform float lick = 0.0;   // flames: metres their tips swing and stretch
uniform float drift = 0.0;  // fireflies: metres they wander
uniform float blink = 0.0;  // 0..1: how far they go out in between

varying flat float v_light;

void vertex() {
	float phase = UV.x * 6.2832, t = TIME;
	float up = max(VERTEX.y - 0.1, 0.0);
	VERTEX.x += lick * up * (sin(t * 7.0 + phase + up * 3.0) + 0.5 * sin(t * 12.7 + phase * 2.0));
	VERTEX.y += lick * up * (sin(t * 9.1 + phase * 3.0) + 0.6 * sin(t * 5.3 + phase));
	VERTEX += drift * vec3(sin(t * 0.31 + phase), 0.5 * sin(t * 0.47 + phase * 2.3), cos(t * 0.27 + phase * 1.7));
	v_light = (1.0 - UV.y) * mix(1.0, smoothstep(-0.7, 0.3, sin(t * 0.9 + phase * 5.0)), blink);
}

void fragment() {
	ALBEDO = COLOR.rgb * v_light;
	if (v_light < 0.05) discard;
}
