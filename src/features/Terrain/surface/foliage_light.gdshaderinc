// How foliage is lit, for the models and for their impostors: leaves wrap the light softly, in bands, and glow when the
// sun is behind them; what sits in a baked shadow is shaded by it. fragment() fills the l_ varyings.

group_uniforms lighting;
uniform float wrap = 0.4;
// Leaves are lit in soft bands (lit, half, shade) mixed with the smooth gradient by this much: painterly, not mushy.
uniform float bands : hint_range(0.0, 1.0) = 0.6;
uniform float backlight = 0.25;
group_uniforms;

varying float l_bake;
varying float l_leaf;
varying float l_bands;

void light() {
	float shadow = ATTENUATION * (LIGHT_IS_DIRECTIONAL ? l_bake : 1.0);
	float w = wrap * smoothstep(0.0, 0.001, l_leaf);
	float diffuse = clamp((dot(NORMAL, LIGHT) + w) / (1.0 + w), 0.0, 1.0);
	float stepped = 0.25 + 0.4 * smoothstep(0.18, 0.26, diffuse) + 0.35 * smoothstep(0.58, 0.66, diffuse);
	diffuse = mix(diffuse, stepped, l_bands);
	float through = l_leaf * backlight * pow(clamp(dot(-VIEW, LIGHT), 0.0, 1.0), 3.0) * 2.0;
	DIFFUSE_LIGHT += (diffuse + through) * shadow * LIGHT_COLOR / PI;
	// a soft sheen, so bark and rocks are not completely matte
	vec3 half_v = normalize(LIGHT + VIEW);
	SPECULAR_LIGHT += pow(clamp(dot(NORMAL, half_v), 0.0, 1.0), 24.0) * (1.0 - ROUGHNESS) * 0.3 * shadow * LIGHT_COLOR / PI;
}
