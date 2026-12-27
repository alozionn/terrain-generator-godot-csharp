// A tree far away: one card facing the camera, showing pictures of the model taken from all round and above
// (FoliageImpostor). The three taken nearest the view direction are blended, each shifted by its own depth so that they
// line up, and lit as the model is.
// REF: octahedral impostors, Brucks 2018 (shaderbits.com/blog/octahedral-impostors)
shader_type spatial;
render_mode cull_disabled;

#include "res://src/features/Terrain/surface/foliage_common.gdshaderinc"
#include "res://src/features/Terrain/surface/foliage_light.gdshaderinc"

// Both hold their values times the coverage, so that smaller mips average only what is there.
uniform sampler2D colours : filter_linear_mipmap, repeat_disable; // sRGB colour, coverage
uniform sampler2D shapes : filter_linear_mipmap, repeat_disable; // normal (foliage_pack), depth, share of leaf
uniform float frames = 8.0; // pictures along each side
uniform float frame_pixels = 160.0;
uniform vec3 centre; // of the model, and the radius the pictures take in
uniform float radius = 1.0;
uniform vec2 draw_window = vec2(0.0, 1e9);
uniform float version_top_down = 1.0;
uniform float model_height = 5.0;
uniform float sway = 0.0;
uniform float sway_speed = 1.0;
uniform float canopy_ao = 0.0;
uniform float leaf_light = 1.0; // the leaves' leaf_normals, by which they glow
uniform float mip_alpha : hint_range(0.0, 1.0) = 0.3;
uniform float roughness = 0.9;
uniform bool receive_bake = false;

varying flat vec3 v_weights;
// the three pictures: the first, the third one further both ways, the second beside or below the first
varying flat vec2 v_first;
varying flat vec2 v_second;
varying flat vec4 v_slopes;
varying flat vec2 v_slope_c;
varying vec4 v_uvs;
varying vec2 v_uv_c;
varying float v_height;
varying flat float v_in;
varying flat float v_shade;
// the tree's own axes in view space: MODEL_MATRIX in fragment() is the whole chunk's
varying flat vec3 v_axis_x;
varying flat vec3 v_axis_y;
varying flat vec3 v_axis_z;

// As FoliageImpostor.Direction: a square of pictures to the half sphere of directions, corners at the horizon.
vec3 frame_direction(vec2 frame) {
	vec2 e = frame / (frames - 1.0) * 2.0 - 1.0;
	vec2 p = vec2(e.x + e.y, e.x - e.y) * 0.5;
	return normalize(vec3(p.x, 1.0 - abs(p.x) - abs(p.y), p.y));
}

// The picture's right and up for a direction, as FoliageImpostor.Facing.
mat3 frame_basis(vec3 to) {
	vec3 right = abs(to.y) > 0.9999 ? vec3(1.0, 0.0, 0.0) : normalize(vec3(to.z, 0.0, -to.x));
	return mat3(right, cross(to, right), to);
}

// Where a point of the card falls in a picture (xy), and how far that shifts with the depth there (zw).
vec4 project(vec2 frame, vec3 at, vec3 to) {
	mat3 b = frame_basis(frame_direction(frame));
	vec3 view = to * b;
	vec3 p = at * b;
	vec2 slope = view.xy / max(view.z, 0.2);
	vec2 uv = (p.xy - slope * p.z) / radius * vec2(0.5, -0.5) + 0.5;
	// depth in radii to a share of the picture, whose rows run down
	return vec4(uv, slope * vec2(0.5, -0.5));
}

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;
	vec3 eye = CAMERA_POSITION_WORLD + eye_shift;
	float dv = foliage_view_distance(origin, eye, version_top_down);
	float keep = foliage_keep(foliage_distance(origin, eye), distance(origin, eye));
	float grow = foliage_grow(keep, origin);
	v_in = min(foliage_impostor(origin, dv), dissolve ? grow : 1.0);

	vec3 to = foliage_to_local(CAMERA_POSITION_WORLD - (MODEL_MATRIX * vec4(centre, 1.0)).xyz, MODEL_MATRIX);
	to = normalize(vec3(to.x, max(to.y, 0.001), to.z));
	mat3 facing = frame_basis(to);
	vec3 at = facing * vec3(VERTEX.xy * radius, 0.0);

	vec2 p = to.xz / (abs(to.x) + to.y + abs(to.z));
	vec2 grid = (vec2(p.x + p.y, p.x - p.y) * 0.5 + 0.5) * (frames - 1.0);
	vec2 cell = min(floor(grid), frames - 2.0);
	vec2 f = grid - cell;
	v_first = cell;
	v_second = cell + (f.x > f.y ? vec2(1.0, 0.0) : vec2(0.0, 1.0));
	v_weights = vec3(1.0 - max(f.x, f.y), abs(f.x - f.y), min(f.x, f.y));
	vec4 a = project(v_first, at, to), b = project(v_second, at, to), c = project(cell + 1.0, at, to);
	v_uvs = vec4(a.xy, b.xy);
	v_slopes = vec4(a.zw, b.zw);
	v_uv_c = c.xy;
	v_slope_c = c.zw;

	vec3 rest = centre + at;
	v_height = rest.y / model_height;
	VERTEX = rest * (dissolve ? 1.0 : grow) * foliage_spread(keep) * step(1e-4, v_in) * step(draw_window.x, dv);
	float h = clamp(v_height, 0.0, 1.5);
	VERTEX += foliage_to_local(foliage_wind(origin, h, sway, TIME, sway_speed), MODEL_MATRIX) * step(1e-4, v_in);
	NORMAL = to;
	mat4 view_model = VIEW_MATRIX * MODEL_MATRIX;
	v_axis_x = view_model[0].xyz;
	v_axis_y = view_model[1].xyz;
	v_axis_z = view_model[2].xyz;
	v_shade = receive_bake ? terrain_shadow_at(origin.xz) : 1.0;
}

void look(vec2 frame, vec2 uv, vec2 slope, float weight, inout vec4 colour, inout vec3 normal, inout float leaf) {
	// the pictures' mip, from the card's own size on screen: the shift by depth below would upset it
	vec2 dx = dFdx(uv) / frames, dy = dFdy(uv) / frames;
	vec2 edge = vec2(1.0 / frame_pixels);
	vec2 at = (frame + clamp(uv, edge, 1.0 - edge)) / frames;
	float cover = textureGrad(colours, at, dx, dy).a;
	float depth = cover > 0.1 ? textureGrad(shapes, at, dx, dy).b / cover * 2.0 - 1.0 : 0.0;
	at = (frame + clamp(uv + slope * depth, edge, 1.0 - edge)) / frames;
	vec4 c = textureGrad(colours, at, dx, dy);
	vec4 s = textureGrad(shapes, at, dx, dy);
	colour += c * weight;
	leaf += s.a * weight;
	vec3 facing = foliage_unpack(c.a > 0.01 ? s.rg / c.a : vec2(0.5));
	normal += frame_basis(frame_direction(frame)) * facing * c.a * weight;
}

void fragment() {
	vec4 colour = vec4(0.0);
	vec3 normal = vec3(0.0);
	float leaf = 0.0;
	look(v_first, v_uvs.xy, v_slopes.xy, v_weights.x, colour, normal, leaf);
	look(v_second, v_uvs.zw, v_slopes.zw, v_weights.y, colour, normal, leaf);
	look(v_first + 1.0, v_uv_c, v_slope_c, v_weights.z, colour, normal, leaf);
	// REF: Golus, "Anti-aliased Alpha Test": a cut-out loses its thin parts as it gets smaller, trunks first
	vec2 texel = vec2(length(dFdx(v_uv_c)), length(dFdy(v_uv_c))) * frame_pixels;
	float mip = max(log2(max(texel.x, texel.y)), 0.0);
	ALPHA = clamp(colour.a * (1.0 + mip * mip_alpha), 0.0, 1.0) * step(foliage_dither(FRAGCOORD.xy), v_in - 1e-4);
	ALPHA_SCISSOR_THRESHOLD = 0.5;
	float cover = max(colour.a, 0.01);
	leaf = clamp(leaf / cover, 0.0, 1.0);
	vec3 srgb = colour.rgb / cover;
	ALBEDO = mix(pow((srgb + 0.055) / 1.055, vec3(2.4)), srgb / 12.92, lessThan(srgb, vec3(0.04045))) * COLOR.rgb;
	NORMAL = normalize(mat3(v_axis_x, v_axis_y, v_axis_z) * normal);
	ROUGHNESS = roughness;
	SPECULAR = 0.2;
	AO = mix(1.0, mix(1.0 - canopy_ao, 1.0, smoothstep(0.35, 1.0, v_height)), leaf);
	AO_LIGHT_AFFECT = 0.5;
	l_bake = v_shade;
	l_leaf = leaf_light * leaf;
	l_bands = bands * leaf;
}
