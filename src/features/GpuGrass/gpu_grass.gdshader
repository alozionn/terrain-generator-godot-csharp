// Blades of the GPU grass field (experiment): one blade per instance, placed by gpu_grass_place.glsl.
// INSTANCE_CUSTOM = (height m, width m, lean 0..1, seed 0..1). COLOR.rgb = tip colour (sRGB); COLOR.a = flower head
// colour packed as 8-bit rgb, or < 0 for a plain blade. The mesh is a unit blade: UV.y 0 root .. 1 tip, x across.
// Lit like grass.gdshader: soft wrap, light through the blades from behind, the baked decor shadow on the sun.
shader_type spatial;
render_mode cull_disabled;

#include "res://src/features/Terrain/surface/foliage_common.gdshaderinc"

uniform float root_dark : hint_range(0.0, 1.0) = 0.45; // root colour = tip colour x this
uniform float root_ao : hint_range(0.0, 1.0) = 0.35;
uniform float backlight : hint_range(0.0, 1.0) = 0.35;
uniform float wind_strength = 0.18; // metres of tip sway for a 1 m blade
uniform float lean = 0.35;          // resting forward lean of a tip, x height
uniform float up_normal : hint_range(0.0, 1.0) = 0.6;
uniform float gust_sheen : hint_range(0.0, 0.5) = 0.18;
uniform float head_size = 4.0;      // how much a flower blade widens just below its tip

varying float v_height;
varying vec3 v_tip;
varying vec3 v_head;
varying float v_is_head;
varying float l_bake;
varying float v_bake;
varying float v_gust;
varying float v_dry;

vec3 unpack_rgb(float p) {
	float r = floor(p / 65536.0);
	float g = floor((p - r * 65536.0) / 256.0);
	float b = p - r * 65536.0 - g * 256.0;
	return vec3(r, g, b) / 255.0;
}

void vertex() {
	float h = INSTANCE_CUSTOM.x;
	float w = INSTANCE_CUSTOM.y;
	v_height = UV.y;
	v_tip = COLOR.rgb;
	bool flower = COLOR.a >= 0.0;
	v_head = flower ? unpack_rgb(COLOR.a) : vec3(0.0);
	v_is_head = flower ? smoothstep(0.78, 0.86, UV.y) : 0.0;
	if (flower && UV.y > 0.8 && UV.y < 0.95) VERTEX.x *= head_size;

	vec3 origin = MODEL_MATRIX[3].xyz;
	float y = UV.y;
	h *= 1.0 + field_height(origin.xz); // the field's tall and short patches (field.gdshaderinc)
	// blades curl: the lean grows toward the tip, and the blade twists a little about its own axis on the way up
	float twist = (INSTANCE_CUSTOM.w - 0.5) * 1.2 * y;
	float x = VERTEX.x * w;
	VERTEX.x = x * cos(twist);
	VERTEX.z = x * sin(twist) + lean * (0.5 + INSTANCE_CUSTOM.z) * y * y * h;
	VERTEX.y = y * h;

	float gust;
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	VERTEX += foliage_to_local(grass_bend(world, y, wind_strength * h, INSTANCE_CUSTOM.w, TIME, gust), MODEL_MATRIX);
	v_gust = gust;
	v_dry = clamp(field_dryness(origin.xz) + (INSTANCE_CUSTOM.w - 0.5) * 0.3 * field_dry, 0.0, 1.0);

	// rounded across: the normal turns toward each edge, so a blade shades like a gutter, not a flat strip
	vec3 across = vec3(cos(twist), 0.0, sin(twist));
	NORMAL = normalize(NORMAL + across * (UV.x - 0.5) * 1.6);
	NORMAL = normalize(mix(NORMAL, vec3(0.0, 1.0, 0.0), up_normal));
	v_bake = terrain_shadow_at(origin.xz);
}

void fragment() {
	vec3 tip = field_dried(v_tip * v_tip, v_dry); // sRGB -> roughly linear, then toward straw in the dry patches
	vec3 blade = mix(tip * root_dark, tip, smoothstep(0.0, 1.0, v_height));
	blade *= 1.0 + v_gust * gust_sheen * v_height; // a passing gust shows the blades' paler backs
	ALBEDO = mix(blade, v_head * v_head, v_is_head);
	if (!FRONT_FACING) NORMAL = -NORMAL;
	AO = mix(1.0 - root_ao, 1.0, smoothstep(0.0, 0.7, v_height));
	AO_LIGHT_AFFECT = 0.4;
	ROUGHNESS = 0.85;
	SPECULAR = 0.15;
	l_bake = v_bake * mix(0.75, 1.0, v_height);
}

void light() {
	float shadow = ATTENUATION * (LIGHT_IS_DIRECTIONAL ? l_bake : 1.0);
	float wrap = clamp((dot(NORMAL, LIGHT) + 0.3) / 1.3, 0.0, 1.0);
	float through = pow(clamp(dot(-VIEW, LIGHT), 0.0, 1.0), 3.0) * backlight * 2.0;
	DIFFUSE_LIGHT += (wrap + through) * shadow * LIGHT_COLOR / PI;
}
