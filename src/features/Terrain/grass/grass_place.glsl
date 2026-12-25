#[compute]
#version 450
// Places the grass field's blades. One lane is one candidate blade, and a blade IS its cell of a world grid, so placement
// is a pure function of position and moving the camera never reshuffles the field.
// There is one grid per octave of distance, each twice as coarse as the one before and reaching twice as far. Near the
// camera all of them draw; going away the finest thins out blade by blade, then the next, so the number of blades falls
// smoothly with the square of the distance (each blade has its own vanishing distance, below) while grass.gdshader widens
// those left by as much. A blade covers about the same pixels at any distance: nothing to alias, no ring where one
// density or mesh takes over from another, and every octave costs about the same to place.
// The kernel only decides which blades can be needed near this camera (SLACK metres of slop); their size at this very
// frame is worked out per vertex, so nothing steps when they are placed again.
// REF: per-cell placement, Voronoi clumps and batched atomics after Waailand (github.com/Niekvdm/godot-waailand, MIT,
// Copyright (c) 2026 Digitzone).

layout(local_size_x = 16, local_size_y = 16, local_size_z = 1) in;

layout(set = 0, binding = 0, std430) restrict readonly buffer Params { vec4 v[]; } P;
layout(set = 0, binding = 1) uniform sampler2D heights;   // R32F, one texel per height sample
layout(set = 0, binding = 2) uniform sampler2D field;     // GrassMaps.Field: thickness, tall share, tall height, lift
layout(set = 0, binding = 3) uniform sampler2D ground;    // sqrt of the ground's linear colour
layout(set = 0, binding = 4) uniform sampler2D cover;     // the ground shader's cover colour and amount
layout(set = 0, binding = 5) uniform sampler2D tall;      // sqrt of the tall blades' linear colour
layout(set = 0, binding = 6) uniform sampler2D cleared;   // 1 grows, 0 kept clear by the game
layout(set = 0, binding = 7, std430) restrict buffer Counters { uint n[4]; } C;
layout(set = 0, binding = 8, std430) restrict writeonly buffer DstNear { vec4 d[]; } dst_near;
layout(set = 0, binding = 9, std430) restrict writeonly buffer DstFar { vec4 d[]; } dst_far;

layout(push_constant, std430) uniform Push { ivec2 tile0; int level; int pad; } pc;

#define CAM           P.v[0].xyz   // in the terrain's space
#define SLACK         P.v[0].w
#define NEAR          P.v[7].x
#define SPACING0      P.v[7].y
#define TOP_DOWN      P.v[7].z
#define FAR_MESH      P.v[7].w     // effective distance past which a blade is one of the light mesh's
#define ORIGIN        P.v[8].xyz
#define SAMPLE        P.v[8].w
#define MAP_N         int(P.v[9].x)
#define CAP           uint(P.v[9].y)
#define HEIGHT        P.v[9].z
#define TALL_COLOR    P.v[9].w
#define TIP           P.v[10].xyz  // multiplies the ground's colour
#define MAX_REACH     P.v[10].w    // tallest a blade can get, for culling
#define COVER_FADE    P.v[11].xy   // as ground.gdshaderinc
#define COVER_NEAR    P.v[11].z
#define COVER_FAR     P.v[11].w
#define COMB          P.v[12].x
#define DAB           P.v[12].y

#define TAU 6.28318530718

// REF: pcg3d, Jarzynski & Olano 2020
uvec3 pcg3d(uvec3 v) {
	v = v * 1664525u + 1013904223u;
	v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
	v ^= v >> 16u;
	v.x += v.y * v.z; v.y += v.z * v.x; v.z += v.x * v.y;
	return v;
}

vec3 rnd3(ivec2 c, uint stream) {
	return vec3(pcg3d(uvec3(uint(c.x), uint(c.y), stream + uint(pc.level) * 64u)) >> 8u) * (1.0 / 16777216.0);
}

float ground_h(vec2 xz) {
	vec2 g = clamp(xz / SAMPLE, vec2(0.0), vec2(float(MAP_N) - 1.001));
	ivec2 v0 = ivec2(g);
	vec2 f = g - vec2(v0);
	float a = texelFetch(heights, v0, 0).r, b = texelFetch(heights, v0 + ivec2(1, 0), 0).r;
	float c = texelFetch(heights, v0 + ivec2(0, 1), 0).r, d = texelFetch(heights, v0 + ivec2(1, 1), 0).r;
	return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

vec2 map_uv(vec2 xz) {
	return (xz / SAMPLE + 0.5) / float(MAP_N);
}

bool in_frustum(vec3 c, float r) {
	for (int i = 0; i < 6; i++) {
		if (dot(P.v[1 + i].xyz, c) + P.v[1 + i].w < -r) return false;
	}
	return true;
}

// As foliage_common.gdshaderinc's foliage_view_distance: shorter when looking down, where the camera sees between blades.
float view_distance(vec3 p) {
	vec3 to = p - CAM;
	float d = length(to);
	return d * mix(TOP_DOWN, 1.0, length(to.xz) / max(d, 1e-3));
}

vec2 clump_centre(vec2 p, float size, out ivec2 id) {
	ivec2 c0 = ivec2(floor(p / size));
	float best = 1e9;
	vec2 centre = p;
	id = c0;
	for (int y = -1; y <= 1; y++) {
		for (int x = -1; x <= 1; x++) {
			ivec2 c = c0 + ivec2(x, y);
			vec2 q = (vec2(c) + rnd3(c, 7u).xy) * size;
			float dd = dot(q - p, q - p);
			if (dd < best) { best = dd; centre = q; id = c; }
		}
	}
	return centre;
}

// The way the lawn is combed here: a smooth random direction, the same whichever grid asks.
vec2 combed(vec2 p) {
	const float size = 7.0;
	vec2 i = floor(p / size), f = fract(p / size);
	f = f * f * (3.0 - 2.0 * f);
	vec2 corner[4];
	for (int k = 0; k < 4; k++) {
		ivec2 c = ivec2(i) + ivec2(k & 1, k >> 1);
		float a = float(pcg3d(uvec3(uint(c.x), uint(c.y), 4096u)).x >> 8u) * (TAU / 16777216.0);
		corner[k] = vec2(cos(a), sin(a));
	}
	return mix(mix(corner[0], corner[1], f.x), mix(corner[2], corner[3], f.x), f.y);
}

float pack_rgb(vec3 c) {
	vec3 b = floor(clamp(c, 0.0, 1.0) * 255.0 + 0.5);
	return b.r * 65536.0 + b.g * 256.0 + b.b;
}

shared bool s_skip;
shared uint s_n[2];
shared uint s_base[2];

void main() {
	ivec2 tile = pc.tile0 + ivec2(gl_WorkGroupID.xy);
	uint lid = gl_LocalInvocationIndex;
	float octave = float(1 << pc.level);
	float spacing = SPACING0 * octave;
	float reach = 2.0 * NEAR * octave; // this grid's last blade is gone here

	if (lid == 0u) {
		s_n[0] = 0u;
		s_n[1] = 0u;
		float size = 16.0 * spacing;
		vec2 mid = (vec2(tile) + 0.5) * size;
		vec3 c = vec3(mid.x, ground_h(mid), mid.y);
		// WHY: the ground can rise or fall across a tile, by about as much as the tile is wide where grass grows
		float r = size * 1.2 + MAX_REACH;
		s_skip = view_distance(c) - r - SLACK > reach || !in_frustum(c, r);
	}
	barrier();
	if (s_skip) return;

	ivec2 cell = tile * 16 + ivec2(gl_LocalInvocationID.xy);
	vec3 ha = rnd3(cell, 1u); // jitter, rank
	vec3 hb = rnd3(cell, 2u); // yaw, height, seed
	vec3 hc = rnd3(cell, 3u); // tall or lawn, lean, thickness
	vec2 pos = (vec2(cell) + ha.xy) * spacing;
	float clump = 5.0 * spacing;
	ivec2 cid;
	vec2 centre = clump_centre(pos, clump, cid);
	vec3 hk = rnd3(cid, 8u); // clump height, facing, light
	float from_centre = clamp(length(pos - centre) / (clump * 0.75), 0.0, 1.0);
	pos = mix(pos, centre, 0.3);

	// Blades of this grid alive at x times half its reach: 4 / 3x² - 1/3 of them, which with the coarser grids makes the
	// whole field thin exactly with the square of the distance. Solved for the distance where rank ha.z drops out.
	float vanish = reach / sqrt(3.0 * ha.z + 1.0);

	vec2 uv = map_uv(pos);
	vec4 fm = texture(field, uv);
	float open_ground = texture(cleared, pos / (float(MAP_N - 1) * SAMPLE)).r;
	float thick = fm.r * open_ground;
	vec3 root = vec3(pos.x, ground_h(pos), pos.y);
	float de = view_distance(root);
	bool on_map = all(greaterThanEqual(pos, vec2(0.0))) && all(lessThan(pos, vec2(float(MAP_N - 1) * SAMPLE)));
	bool alive = on_map && thick > 0.02 && hc.z < thick * 1.5 && de - SLACK < vanish
		&& in_frustum(root, MAX_REACH);

	uint bin = de > FAR_MESH + SLACK ? 1u : 0u;
	uint slot = 0u;
	if (alive) slot = atomicAdd(s_n[bin], 1u);
	barrier();
	if (lid == 0u) {
		s_base[0] = atomicAdd(C.n[0], s_n[0]);
		s_base[1] = atomicAdd(C.n[1], s_n[1]);
	}
	barrier();
	if (!alive) return;
	uint idx = s_base[bin] + slot;
	if (idx >= CAP) {
		atomicOr(C.n[3], 1u << bin);
		return;
	}

	bool is_tall = hc.x < fm.g;
	float h = is_tall ? fm.b * 2.0 : HEIGHT;
	h *= mix(0.7, 1.3, hk.x) * (1.0 - 0.3 * from_centre) * mix(0.8, 1.2, hb.y);
	h *= mix(0.65, 1.35, fm.a); // mounds stand proud of the creases between them
	h *= mix(0.4, 1.0, thick); // shorter toward the edge of a lawn, so it ends in tufts, not on a cut

	// what the ground shader paints here at this distance (its cover comes in with distance), so roots melt into it
	// a tuft takes its colour from a spot nearby, as a brush loaded there would: the paint's edges break into strokes
	vec2 dab = map_uv(pos + (vec2(hk.z, hk.x) * 2.0 - 1.0) * DAB);
	if (texture(field, dab).r <= 0.9) dab = uv;
	vec3 g = texture(ground, dab).rgb;
	g *= g;
	vec4 cv = texture(cover, dab);
	float c = cv.a * mix(COVER_NEAR, COVER_FAR, smoothstep(COVER_FADE.x, COVER_FADE.y, distance(root, CAM)));
	g = mix(g, cv.rgb, c);
	vec3 tip = g * TIP * mix(0.93, 1.07, hk.z);
	if (is_tall) {
		vec3 own = texture(tall, uv).rgb;
		tip = mix(tip, own * own, TALL_COLOR);
	}

	float yaw = hb.x * TAU, clump_yaw = hk.y * TAU;
	vec2 fd = mix(vec2(cos(yaw), sin(yaw)), vec2(cos(clump_yaw), sin(clump_yaw)), 0.5);
	fd = mix(fd, combed(pos), COMB);
	fd = length(fd) > 1e-3 ? normalize(fd) : vec2(1.0, 0.0);
	vec3 n = normalize(vec3(ground_h(pos - vec2(SAMPLE, 0.0)) - ground_h(pos + vec2(SAMPLE, 0.0)), 2.0 * SAMPLE,
		ground_h(pos - vec2(0.0, SAMPLE)) - ground_h(pos + vec2(0.0, SAMPLE))));
	vec3 side = normalize(cross(n, vec3(fd.x, 0.0, fd.y)));
	vec3 fwd = cross(side, n);
	vec3 at = root + ORIGIN - n * 0.02;

	vec4 row[5];
	row[0] = vec4(side.x, n.x, fwd.x, at.x);
	row[1] = vec4(side.y, n.y, fwd.y, at.y);
	row[2] = vec4(side.z, n.z, fwd.z, at.z);
	row[3] = vec4(g, pack_rgb(sqrt(tip)));
	// how far the field's dry patches turn the ground here: by its cover up close, wholly where the cover is painted
	float dries = mix(cv.a, 1.0, c);
	row[4] = vec4(h, vanish, floor(dries * 255.0 + 0.5) + hc.y * 0.99, hb.z);
	for (uint k = 0u; k < 5u; k++) {
		if (bin == 0u) dst_near.d[idx * 5u + k] = row[k];
		else dst_far.d[idx * 5u + k] = row[k];
	}
}
