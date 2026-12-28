// The ground of a painted land (PaintedLand): its colours laid over the whole map as one picture, lit as the other
// grounds are, so blades and baked shadows match.
shader_type spatial;

#include "res://src/features/Terrain/surface/terrain_shadow.gdshaderinc"

uniform sampler2D paint : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform float map_size = 96.0;

varying vec2 v_at;
varying vec2 v_world;

void vertex() {
	v_at = VERTEX.xz;
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
}

void fragment() {
	ALBEDO = texture(paint, v_at / map_size).rgb;
	ROUGHNESS = 0.95;
	SPECULAR = 0.0;
}

void light() {
	float shadow = ATTENUATION * (LIGHT_IS_DIRECTIONAL ? terrain_shadow_at(v_world) : 1.0);
	DIFFUSE_LIGHT += clamp(dot(NORMAL, LIGHT), 0.0, 1.0) * shadow * LIGHT_COLOR / PI;
}
