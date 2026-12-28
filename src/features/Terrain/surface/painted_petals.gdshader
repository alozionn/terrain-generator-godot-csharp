// Flowers of a painted land (materials named Petals_*), all in one mesh: petals catch the light as the lawn under them does,
// whichever way they face, and nod together in the wind.
shader_type spatial;
render_mode cull_disabled;

#include "res://src/features/Terrain/surface/foliage_common.gdshaderinc"

uniform float nod = 0.05; // metres in a full gust
uniform float backlight = 0.3;

varying float v_bake;

void vertex() {
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	VERTEX += foliage_wind(vec3(world.x, 0.0, world.z), 1.0, nod, TIME, 1.0);
	v_bake = terrain_shadow_at(world.xz);
}

void fragment() {
	ALBEDO = COLOR.rgb;
	NORMAL = VIEW_MATRIX[1].xyz;
	ROUGHNESS = 0.9;
	SPECULAR = 0.0;
}

void light() {
	float shadow = ATTENUATION * (LIGHT_IS_DIRECTIONAL ? v_bake : 1.0);
	float through = pow(clamp(dot(-VIEW, LIGHT), 0.0, 1.0), 3.0) * backlight;
	DIFFUSE_LIGHT += (clamp((dot(NORMAL, LIGHT) + 0.3) / 1.3, 0.0, 1.0) + through) * shadow * LIGHT_COLOR / PI;
}
