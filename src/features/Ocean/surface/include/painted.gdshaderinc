// The painted style (WATER_PAINTED): flat colour from pale shallows to deep blue, broken by brush strokes that run with the water,
// foam in hard-edged dabs. For painted scenery; the natural style is untouched by it.

uniform sampler2D stroke_noise : filter_linear_mipmap_anisotropic, repeat_enable; // StrokeNoise: STROKE_CELLS cells a side

group_uniforms painted;
uniform vec3 paint_shallow : source_color = vec3(0.651, 0.875, 0.886);
uniform vec3 paint_middle : source_color = vec3(0.247, 0.525, 0.682);
uniform vec3 paint_deep : source_color = vec3(0.184, 0.275, 0.498);
uniform vec3 paint_foam : source_color = vec3(0.812, 0.902, 1.0);
uniform float paint_depth : hint_range(0.05, 40.0, 0.01) = FOR_KIND(7.0, 0.62); // metres to the deep colour
uniform float paint_edge : hint_range(0.0, 3.0, 0.01) = FOR_KIND(0.9, 0.04); // metres of water the foam at the edge covers
uniform float paint_scale : hint_range(0.1, 30.0, 0.1) = FOR_KIND(3.5, 1.0); // size of the strokes
uniform float paint_strokes : hint_range(0.0, 3.0, 0.01) = 1.0; // how far a stroke leaves the colour under it
uniform float paint_streaks : hint_range(0.0, 1.0, 0.01) = FOR_KIND(0.3, 0.08); // how white the foam streaks on open water are
uniform float paint_crest : hint_range(0.0, 1.0, 0.01) = 0.16; // how much a metre of wave lightens the water
uniform float paint_gloss : hint_range(0.0, 4.0, 0.01) = 0.3; // highlights
uniform float paint_mirror : hint_range(0.0, 1.0, 0.01) = 0.35; // share of a reflection seen from straight above (with reflections on)
group_uniforms;

const float STROKE_CELLS = 64.0;

float stroke(vec2 cells) {
	return texture(stroke_noise, cells / STROKE_CELLS).r * 2.0 - 1.0;
}

// x: broad strokes, y: fine ones, both -1 to 1. at: metres across and along, drift: metres it has run since.
vec2 paint_strokes_at(vec2 at, vec2 drift) {
	at /= paint_scale;
	vec2 run = at - drift / paint_scale;
	return vec2(stroke(vec2(run.x * 1.5 + 0.4 * sin(at.y * 0.5), run.y * 0.28)),
		stroke(vec2(run.x * 5.5 + 0.8 * sin(at.y * 0.4), run.y * 0.62) + 17.5)) * paint_strokes;
}

// rgb: the colour, a: how much of it is foam. churn: 0-1, foam the water carries (breaking crests, rapids).
vec4 painted_water(vec2 strokes, float depth, float crest, float churn) {
	float tone = clamp(smoothstep(0.0, paint_depth, depth) * 0.85 + strokes.x * 0.18 + strokes.y * 0.1 - crest * paint_crest, 0.0, 1.0);
	vec3 color = tone < 0.5 ? mix(paint_shallow, paint_middle, tone * 2.0) : mix(paint_middle, paint_deep, tone * 2.0 - 1.0);
	float rim = 1.0 - smoothstep(0.2, 1.0, (depth + strokes.y * 0.5 * paint_edge) / max(paint_edge, 1e-3));
	float glint = paint_streaks * smoothstep(0.38, 0.5, strokes.y * 0.8 + strokes.x * 0.3);
	float dabs = smoothstep(0.42, 0.55, churn + 0.3 * strokes.y + 0.12 * strokes.x) * step(0.02, churn);
	float foam = max(max(rim, glint), dabs * 0.9);
	return vec4(mix(color, paint_foam, foam), foam);
}
