// What a field of grass shares, wherever it is drawn: the travelling wind, and the patches that vary its colour and
// height. Included by foliage_common.gdshaderinc (grass clumps, authored foliage, the GPU grass field) and by the ground,
// whose cover colour carries the same field on past where blades stop, so near blades and the far carpet agree.
// Two small textures (FieldMaps.cs) carry the patches and gusts, so a grass vertex pays three reads, not noise maths.

// The patch map and gust noise, written by the terrain node (FieldMaps.cs).
global uniform sampler2D field_map;
global uniform vec4 field_map_rect;
global uniform sampler2D field_gust_map; // seamless: read at fract(uv)

// Wind and field settings: global, so one change reaches grass, trees and ground together (the demo's options panel,
// or a game's weather). Defaults in project.godot.
global uniform vec2 wind_direction;  // downwind, xz
global uniform float wind_speed;     // 1 = gusts travel about 3.5 m/s
global uniform float gust_scale;     // cycles per metre of the rolling gusts
global uniform float field_dry;      // 0..1: how far the dry patches turn toward straw
global uniform float field_tall;     // 0..0.6: ± height of the tall and short patches

// How hard the wind pushes, 1 in a normal wind: with its speed squared, so only a storm bends a field right over.
float field_force() {
	return min(wind_speed * wind_speed, 8.0);
}

// Exact integer hash (PCG) of a value's bits. A sin()-based hash is not: GPUs reduce large sin() arguments with little
// precision, and at a few hundred metres the values it gives drift into patterns.
uint field_pcg(uint x) {
	uint state = x * 747796405u + 2891336453u;
	uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
	return (word >> 22u) ^ word;
}

float field_cell(ivec2 c, uint stream) {
	return float(field_pcg(uint(c.x) * 1973u + field_pcg(uint(c.y) + stream * 9277u)) >> 8u) / 16777216.0;
}

// Smooth value noise, 0..1.
float field_noise(vec2 p, uint stream) {
	vec2 i = floor(p), f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	ivec2 c = ivec2(i);
	float a = field_cell(c, stream), b = field_cell(c + ivec2(1, 0), stream);
	float d = field_cell(c + ivec2(0, 1), stream), e = field_cell(c + ivec2(1, 1), stream);
	return mix(mix(a, b, u.x), mix(d, e, u.x), u.y);
}

// Gust strength at a point, 0 calm .. 1 full: a tiling noise (FieldMaps) drifting downwind, stretched across the wind
// so gusts arrive as fronts that roll over a field rather than as a sine that pulses everywhere at once. A second,
// slower read lets them swell and die. Fronts are long and straight across the wind: a field moves as one body.
float field_gust(vec2 xz, float time) {
	vec2 dir = normalize(wind_direction);
	vec2 p = vec2(dot(xz, dir), dot(xz, vec2(-dir.y, dir.x)) * 0.25);
	float swell = textureLod(field_gust_map, fract((p - vec2(time * wind_speed * 2.0, 0.0)) * gust_scale * 0.0625 + 0.37), 0.0).r;
	p.x -= time * wind_speed * 3.5;
	return smoothstep(0.3, 0.75, textureLod(field_gust_map, fract(p * gust_scale * 0.25), 0.0).r) * smoothstep(0.25, 0.6, swell);
}

// The patch map (FieldMaps): R dry, G tall; zero off it, or where no terrain set it.
vec2 field_patches(vec2 xz) {
	if (field_map_rect.z <= 0.0) return vec2(0.0, 0.5);
	vec2 uv = (xz - field_map_rect.xy) * field_map_rect.zw;
	return textureLod(field_map, uv, 0.0).rg;
}

// The dry patches, 0 green .. 1 dry.
float field_dryness(vec2 xz) {
	return field_patches(xz).r * field_dry;
}

// The tall patches, -field_tall short .. field_tall tall.
float field_height(vec2 xz) {
	return (field_patches(xz).g * 2.0 - 1.0) * field_tall;
}

// A colour turned toward straw: desaturated and warmed, keeping its brightness.
vec3 field_dried(vec3 c, float dryness) {
	float l = dot(c, vec3(0.299, 0.587, 0.114));
	vec3 straw = mix(vec3(l), c, 0.15) * vec3(1.32, 1.05, 0.5);
	return mix(c, straw, dryness);
}
